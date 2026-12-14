using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

/// <summary>Owns captured images independently of transient HUD/party-list availability.</summary>
internal sealed class PartyPortraitCache<T> : IDisposable where T : class, IDisposable
{
    internal const double DepartureGraceSeconds = 10;
    private sealed class Entry(PartyMemberInfo member)
    {
        public PartyMemberInfo Member = member;
        public T? Image;
        public Task<T>? Pending;
        public double? MissingSince;
    }
    private readonly List<Entry> entries = new();
    public int Count => entries.Count(e => e.Image != null);

    // Entity IDs can change or be reused across zones. Never bind a portrait to one.
    internal static bool SameCharacter(PartyMemberInfo a, PartyMemberInfo b) =>
        a.ContentId != 0 && b.ContentId != 0 ? a.ContentId == b.ContentId :
        a.WorldId != 0 && a.WorldId == b.WorldId && a.Name == b.Name;

    private Entry? Find(PartyMemberInfo member) => entries.FirstOrDefault(e => SameCharacter(e.Member, member));
    public T? Get(PartyMemberInfo member) => Find(member)?.Image;
    public bool IsCapturePending(PartyMemberInfo member) => Find(member)?.Pending != null;

    private static void RememberIdentity(Entry entry, PartyMemberInfo member) => entry.Member = member with
    {
        ContentId = member.ContentId != 0 ? member.ContentId : entry.Member.ContentId,
        WorldId = member.WorldId != 0 ? member.WorldId : entry.Member.WorldId,
        WorldName = member.WorldId != 0 ? member.WorldName : entry.Member.WorldName,
    };

    public void ResetAbsenceTimers()
    {
        foreach (var entry in entries) entry.MissingSince = null;
    }

    public void ObserveRoster(IReadOnlyList<PartyMemberInfo> members, bool reliable, double now)
    {
        if (!reliable) { ResetAbsenceTimers(); return; }
        foreach (var entry in entries.ToArray())
        {
            var member = members.FirstOrDefault(m => SameCharacter(entry.Member, m));
            if (member != null) { RememberIdentity(entry, member); entry.MissingSince = null; continue; }
            // Only continuously missing in normal play counts as a departure.
            entry.MissingSince ??= now;
            if (now - entry.MissingSince.Value < DepartureGraceSeconds) continue;
            entry.Image?.Dispose();
            if (entry.Pending != null) DiscardWhenComplete(entry.Pending);
            entries.Remove(entry);
        }
    }

    public void BeginCapture(PartyMemberInfo member, Task<T> copy)
    {
        var entry = Find(member);
        if (entry == null) { entry = new(member); entries.Add(entry); }
        else RememberIdentity(entry, member);
        // A new duty capture supersedes any unfinished capture from an older banner.
        if (entry.Pending != null) DiscardWhenComplete(entry.Pending);
        entry.Pending = copy;
        entry.MissingSince = null;
        // Keep Image until this copy successfully completes.
    }

    public (int Replaced, int Failed) Poll()
    {
        int replaced = 0, failed = 0;
        foreach (var entry in entries)
        {
            var task = entry.Pending;
            if (task == null || !task.IsCompleted) continue;
            entry.Pending = null;
            if (task.IsCompletedSuccessfully)
            {
                var previous = entry.Image;
                entry.Image = task.Result;
                if (!ReferenceEquals(previous, entry.Image)) previous?.Dispose();
                replaced++;
            }
            else { _ = task.Exception; failed++; }
        }
        return (replaced, failed);
    }

    private static void DiscardWhenComplete(Task<T> task)
    {
        if (task.IsCompleted)
        {
            if (task.IsCompletedSuccessfully) task.Result.Dispose(); else _ = task.Exception;
            return;
        }
        _ = task.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public void Clear()
    {
        foreach (var entry in entries)
        {
            entry.Image?.Dispose();
            if (entry.Pending != null) DiscardWhenComplete(entry.Pending);
        }
        entries.Clear();
    }
    public void Dispose() => Clear();
}
