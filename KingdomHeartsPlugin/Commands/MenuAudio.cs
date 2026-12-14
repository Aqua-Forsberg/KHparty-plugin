using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace KingdomHeartsPlugin.Commands;

/// <summary>Event-driven UI sound. No system or game volume changes.</summary>
internal sealed class MenuAudio : IDisposable
{
    private readonly object sync = new();
    private readonly Dictionary<MenuCue, short[]> clips = new();
    private readonly Gate gate = new();
    private readonly List<Voice> voices = new(8);
    private readonly string loaded;
    private Thread? worker;
    private volatile string status;
    private bool disposed;
    private float master, navigation, confirmation, reaction;

    public string Status => status;

    public MenuAudio(string pluginDirectory)
    {
        try
        {
            string root = Path.Combine(pluginDirectory, "CommandAssets", "Audio");
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "manifest.json")));
            int count = 0;
            foreach (var clip in manifest.RootElement.GetProperty("clips").EnumerateArray())
            {
                string name = $"cue-{clip.GetProperty("cue").GetUInt16():000}.wav";
                if (!TryLoad(Path.Combine(root, name), out var samples)) continue;
                foreach (var value in clip.GetProperty("events").EnumerateArray())
                    if (Enum.TryParse<MenuCue>(value.GetString(), out var cue) && Enum.IsDefined(cue))
                        clips[cue] = samples;
                ++count;
            }
            loaded = $"{count} KH2 sounds • {clips.Count}/{Enum.GetValues<MenuCue>().Length} menu events. " +
                "Command types share the accept sound. Reaction ready uses a KH2 gauge chime.";
        }
        catch (Exception ex)
        {
            loaded = "Could not load the KH2 sound bank. " + ex.Message;
        }
        status = loaded;
    }

    // The converter emits canonical stereo PCM with a 44-byte WAV header.
    private static bool TryLoad(string path, out short[] samples)
    {
        samples = Array.Empty<short>();
        if (new FileInfo(path) is not { Exists: true, Length: > 44 and <= 768044 }) return false;
        using var r = new BinaryReader(File.OpenRead(path));
        var n = (int)r.BaseStream.Length;
        if (r.ReadUInt32() != 0x46464952 || r.ReadUInt32() != n - 8 ||
            r.ReadUInt32() != 0x45564157 || r.ReadUInt32() != 0x20746d66 || r.ReadUInt32() != 16 ||
            r.ReadUInt16() != 1 || r.ReadUInt16() != 2 || r.ReadUInt32() != 48000 || r.ReadUInt32() != 192000 ||
            r.ReadUInt16() != 4 || r.ReadUInt16() != 16 || r.ReadUInt32() != 0x61746164 ||
            r.ReadUInt32() != n - 44 || n % 4 != 0) return false;
        samples = new short[(n - 44) / sizeof(short)];
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
        return true;
    }

    public void Configure(bool muted, float master, float navigation, float confirmation, float reaction)
    {
        static float Unit(float value) => float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        lock (sync)
        {
            this.master = muted ? 0 : Unit(master);
            this.navigation = Unit(navigation);
            this.confirmation = Unit(confirmation);
            this.reaction = Unit(reaction);
            voices.RemoveAll(v => Gain(v.Cue) == 0);
        }
    }

    private float Gain(MenuCue cue) => master * (cue switch
    {
        MenuCue.ReactionReady or MenuCue.ReactionConfirm => reaction,
        MenuCue.Move or MenuCue.Cancel or MenuCue.Open or MenuCue.Page or MenuCue.Unavailable => navigation,
        _ => confirmation,
    });

    internal sealed class Gate
    {
        // Negative IDs belong to the demo. ID 0 is an isolated UI gesture.
        private readonly (long Id, MenuCue Cue)[] recent = new (long, MenuCue)[64];
        private readonly Dictionary<MenuCue, long> last = new();
        private int index;

        internal bool Accept(MenuCue cue, long id, long now)
        {
            int interval = cue switch
            {
                MenuCue.Move => 90,
                MenuCue.Open or MenuCue.Cancel or MenuCue.Page => 60,
                MenuCue.Unavailable => 220,
                MenuCue.ReactionReady => 350,
                // Accept each distinct execution, including back-to-back weaves.
                _ => 0,
            };
            var key = interval == 0 ? MenuCue.Confirm : cue;
            if (id != 0)
            {
                if (Array.IndexOf(recent, (id, key)) >= 0) return false;
                recent[index] = (id, key);
                index = (index + 1) % recent.Length;
            }
            if (interval == 0) return true;
            if (last.TryGetValue(key, out long prev) && now - prev < interval) return false;
            last[key] = now;
            return true;
        }
    }

    public void Play(MenuCue cue, long eventId = 0, bool audition = false)
    {
        lock (sync)
        {
            if (disposed || !clips.TryGetValue(cue, out var samples)) return;
            if (!audition && !gate.Accept(cue, eventId, Environment.TickCount64)) return;
            if (Gain(cue) == 0) return;
            // Keep overlapping tails, but cap the number of simultaneous voices.
            if (voices.Count == 8) voices.RemoveAt(0);
            voices.Add(new Voice(cue, samples));
            if (worker == null)
            {
                worker = new Thread(Pump) { IsBackground = true, Name = "KH party menu sound" };
                worker.Start();
            }
            Monitor.Pulse(sync);
        }
    }

    private sealed class Voice(MenuCue cue, short[] samples)
    {
        public readonly MenuCue Cue = cue;
        public readonly short[] Samples = samples;
        public int Offset;
    }

    private void Mix(float[] mix, short[] buffer)
    {
        Array.Clear(mix);
        for (int i = voices.Count - 1; i >= 0; i--)
        {
            var v = voices[i];
            float gain = Gain(v.Cue);
            int length = Math.Min(mix.Length, v.Samples.Length - v.Offset);
            for (int j = 0; j < length; j++) mix[j] += v.Samples[v.Offset++] * gain;
            if (v.Offset >= v.Samples.Length) voices.RemoveAt(i);
        }
        for (int j = 0; j < mix.Length; j++)
            buffer[j] = (short)Math.Clamp(mix[j], short.MinValue, short.MaxValue);
    }

    // Device operations always run off the game thread. Monitor waits sleep
    // indefinitely when idle, with no silent audio stream running in the game.
    private void Pump()
    {
        var mix = new float[Output.SampleCount];
        var pcm = new short[Output.SampleCount];
        while (true)
        {
            lock (sync)
            {
                while (!disposed && voices.Count == 0) Monitor.Wait(sync);
                if (disposed) return;
            }

            try
            {
                using var output = new Output();
                status = loaded;
                while (true)
                {
                    lock (sync)
                    {
                        if (disposed) return;
                        if (voices.Count == 0)
                        {
                            if (!Monitor.Wait(sync, 2000)) break;
                            continue;
                        }
                        if (!output.Ready)
                        {
                            Monitor.Wait(sync, 3);
                            continue;
                        }
                        Mix(mix, pcm);
                    }
                    output.Write(pcm);
                }
            }
            catch (Exception ex)
            {
                status = $"Menu audio unavailable. {ex.Message} Retry with an audition button.";
                lock (sync) voices.Clear();
            }
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            voices.Clear();
            Monitor.Pulse(sync);
        }
        worker?.Join();
    }

    // WinMM owns each prepared buffer until WHDR_DONE or waveOutReset.
    // Pinning the headers is unnecessary because the three blocks are unmanaged.
    internal sealed class Output : IDisposable
    {
        public const int SampleCount = 960; // 10 ms at 48 kHz stereo
        private static readonly int HeaderSize = Marshal.SizeOf<Header>();
        private readonly nint[] blocks = new nint[3];
        private nint device;
        private int next;

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Format
        {
            public ushort Tag, Channels;
            public uint Rate, BytesPerSecond;
            public ushort Align, Bits, Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public nint Data;
            public uint Length, Recorded;
            public nuint User;
            public uint Flags, Loops;
            public nint Next;
            public nuint Reserved;
        }

        [DllImport("winmm.dll")] private static extern uint waveOutOpen(out nint device, uint id, ref Format format, nint cb, nint arg, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(nint device, nint header, int size);
        [DllImport("winmm.dll")] private static extern uint waveOutWrite(nint device, nint header, int size);
        [DllImport("winmm.dll")] private static extern uint waveOutReset(nint device);
        [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(nint device, nint header, int size);
        [DllImport("winmm.dll")] private static extern uint waveOutClose(nint device);

        private static void Check(uint code)
        {
            if (code != 0) throw new InvalidOperationException($"Windows audio error {code}.");
        }

        public Output()
        {
            var fmt = new Format { Tag = 1, Channels = 2, Rate = 48000, BytesPerSecond = 192000, Align = 4, Bits = 16 };
            Check(waveOutOpen(out device, uint.MaxValue, ref fmt, 0, 0, 0));
            try
            {
                for (int i = 0; i < blocks.Length; i++)
                {
                    var p = blocks[i] = Marshal.AllocHGlobal(HeaderSize + SampleCount * 2);
                    var header = new Header { Data = p + HeaderSize, Length = SampleCount * 2 };
                    Marshal.StructureToPtr(header, p, false);
                    Check(waveOutPrepareHeader(device, p, HeaderSize));
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public bool Ready => (Marshal.PtrToStructure<Header>(blocks[next]).Flags & 0x10) == 0; // WHDR_INQUEUE

        public void Write(short[] samples)
        {
            var p = blocks[next];
            Marshal.Copy(samples, 0, p + HeaderSize, SampleCount);
            Check(waveOutWrite(device, p, HeaderSize));
            next = (next + 1) % blocks.Length;
        }

        public void Dispose()
        {
            if (device == 0) return;
            waveOutReset(device);
            foreach (var p in blocks)
                if (p != 0 && waveOutUnprepareHeader(device, p, HeaderSize) == 0)
                    Marshal.FreeHGlobal(p);
            waveOutClose(device);
            device = 0;
        }
    }
}
