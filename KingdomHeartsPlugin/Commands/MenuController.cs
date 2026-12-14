using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.Commands;

internal sealed partial class MenuController : IDisposable
{
    private readonly Settings config;
    private CommandSettings Options => config.Commands;
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private readonly MenuObserver observer;
    private readonly MenuCatalog catalog;
    private readonly MenuAudio audio;
    private readonly MenuRenderer renderer;
    private readonly MenuAreas areas;
    private readonly ConcurrentQueue<MenuObservation> pending = new();
    private readonly MenuTimeline live;
    private readonly MenuTimeline demo;
    private readonly MenuItemSession sampleItems = new();
    private string autoTheme = "zz0", previewTheme = "", error = "";
    private bool observing, preview, runningDemo, disposed, suppressAudio;
    private double areaCheck, demoAt, retryAt;
    private int demoIndex;
    private uint demoSeq;
    private MenuEntry? simulatedCast;
    private uint lastSampleItem;
    private string lastObservation = "";
    private bool visibleInCombat;
    private uint previousJob, previousLevel;
    private MenuFrame? liveFrame;

    public MenuController(Settings configuration)
    {
        config = configuration;
        string folder = KingdomHeartsPlugin.TemplateLocation;
        renderer = new MenuRenderer(folder);
        audio = new MenuAudio(folder);
        areas = new MenuAreas(folder);
        catalog = new MenuCatalog(folder) { Transform = e => MenuTimeline.ApplyOverride(e, Options) };
        observer = new MenuObserver(x => pending.Enqueue(x), catalog.Duty);
        live = new MenuTimeline((cue, id) => { if (!suppressAudio) audio.Play(cue, id); }, catalog.ItemSession);
        demo = new MenuTimeline((cue, id) => audio.Play(cue, -id), sampleItems);
        SetSampleRoster();
        ConfigureAudio();
    }

    private void ConfigureAudio() => audio.Configure(Options.Muted, Options.Volume, Options.Navigation,
        Options.Confirmation, Options.ReactionVolume);

    private void Reset(bool keepPage = false)
    {
        if (observing) observer.Reset();
        observing = false;
        pending.Clear();
        catalog.Reset();
        live.Reset(keepPage);
        liveFrame = null;
        visibleInCombat = false;
        previousJob = previousLevel = 0;
        areaCheck = 0;
        lastObservation = "";
    }

    public void OnZone() => Reset(keepPage: true);

    public void OnLogout()
    {
        catalog.ItemSession.End();
        StopPreview();
        Reset();
    }

    private void Fault(Exception ex)
    {
        if (Now >= retryAt) KingdomHeartsPlugin.Pl.Warning(ex, "Command menu temporarily suspended");
        error = ex.GetType().Name + " • " + ex.Message;
        retryAt = Now + 3;
    }

    public void Update(bool settingsVisible, bool inParty)
    {
        if (disposed || Now < retryAt) return;
        try
        {
            if (!settingsVisible) StopPreview();
            live.SetParty(inParty);
            demo.SetParty(inParty);
            var actor = KingdomHeartsPlugin.Ot.LocalPlayer;
            bool loggedIn = KingdomHeartsPlugin.Cs.IsLoggedIn && actor != null &&
                !KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas] &&
                !KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas51];
            bool enabled = config.Enabled && Options.Enabled && loggedIn;
            if (!enabled && observing) Reset(keepPage: true);
            if (!loggedIn || (!enabled && !settingsVisible)) return;
            double now = Now;
            if (areaCheck <= now)
            {
                autoTheme = areas.Resolve();
                areaCheck = now + .45;
            }
            if (previousJob != actor!.ClassJob.RowId || previousLevel != actor.Level)
            {
                if (previousJob != 0) Reset(keepPage: true);
                previousJob = actor.ClassJob.RowId;
                previousLevel = actor.Level;
            }
            int previousRole = catalog.RoleplayId;
            catalog.Update();
            if (!enabled) return;
            var conditions = KingdomHeartsPlugin.Conditions;
            visibleInCombat = conditions[ConditionFlag.InCombat];
            suppressAudio = preview || (Options.CombatOnly && !visibleInCombat) || KingdomHeartsPlugin.Gui.GameUiHidden;
            observing = true;
            observer.Update(catalog.RoleplayLimit);
            if (catalog.WaitingForRole && !pending.IsEmpty)
            {
                foreach (var sample in pending)
                {
                    if (!sample.IsItem && !sample.IsPetCommand) catalog.IdentifyRole(sample.ActionId);
                    if (!catalog.WaitingForRole) break;
                }
            }
            if (previousRole != catalog.RoleplayId) live.Reset(keepPage: true);
            live.SetStartingPage(Options.AlternateIdlePage, now);
            live.SetRoster(catalog.Entries);
            live.RefreshItemStock(catalog.ItemSession.Visible);
            while (pending.TryDequeue(out var e))
            {
                if (catalog.RoleplayId != 0 && (e.IsItem || e.IsPetCommand)) continue;
                if (e.ActionId == 0 || (e.Duty.Entry == null && !e.IsPetCommand && !e.IsItem && !catalog.CanObserve(e.ActionId))) continue;
                var entry = e.Duty.Entry ?? (e.IsPetCommand ? catalog.ResolvePet(e.ActionId) : catalog.Resolve(e.ActionId, e.IsItem));
                if (entry.Id == 0 || string.IsNullOrWhiteSpace(entry.Name)) continue;
                catalog.Duty.Observe(e);
                if (e.IsItem) catalog.ItemSession.Observe(entry, e.Stage);
                live.Observe(entry, e.Stage, e.Sequence, e.CastSeconds, now, Options);
                lastObservation = $"{e.Stage} • ID {e.ActionId} • sequence {e.Sequence} • {e.CastSeconds:0.00}s";
            }
            // Time-sensitive job procs and dance steps take precedence over a
            // passive duty button. The current press overrides both in Frame.
            uint reaction = catalog.ReadyReactionId;
            var ready = reaction != 0 ? catalog.Resolve(reaction) : catalog.Duty.Ready;
            live.SetReaction(Options.Reactions && Options.ReadyStrip ? ready : null, now);
            liveFrame = live.Frame(now, CurrentTheme, Options, observer.Cast) with
            {
                Mode = Options.ShowMode ? catalog.Mode : "",
                InCombat = visibleInCombat,
                // Match the party HUD's duty flags. Ordinary quest mobs in the open world
                // stay on the field palette, while a solo duty needs no party members.
                InDuty = conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BoundByDuty56] ||
                    conditions[ConditionFlag.BoundByDuty95],
                Empowered = Options.PowerColors && catalog.Empowered
            };
            error = "";
        }
        catch (Exception ex) { Fault(ex); }
    }

    private string CurrentTheme => !Options.AutomaticThemes && areas.Themes.Contains(Options.Theme) ? Options.Theme : autoTheme;

    public void Draw(bool hudVisible, bool settingsVisible)
    {
        if (disposed || Now < retryAt || KingdomHeartsPlugin.Gui.GameUiHidden) return;
        try
        {
            if (!settingsVisible) StopPreview();
            bool demoMode = preview && settingsVisible;
            if (!demoMode && (!hudVisible || !Options.Enabled || liveFrame == null ||
                (Options.CombatOnly && !visibleInCombat))) return;
            if (demoMode) StepPreview(Now);
            var frame = demoMode ? demo.Frame(Now, string.IsNullOrEmpty(previewTheme) ? CurrentTheme : previewTheme, Options)
                with { InCombat = previewBattle || demo.Active, InDuty = previewDuty,
                    Empowered = Options.PowerColors && previewPower } : liveFrame!;
            if (renderer.Draw(frame, Options, demoMode)) config.Save();
        }
        catch (Exception ex) { Fault(ex); }
    }

    private void StopPreview()
    {
        if (!preview) return;
        preview = runningDemo = previewBattle = previewDuty = previewPower = false;
        demoIndex = 0;
        simulatedCast = null;
        previewTheme = "";
        demo.Reset();
        sampleItems.End();
        lastSampleItem = 0;
        SetSampleRoster();
    }

    private void SetSampleRoster() => demo.SetRoster(Samples.Where(e => !e.IsItem)
        .Concat(sampleItems.Visible.Select(id => Samples.First(e => e.IsItem && e.Id == id))).ToArray());

    private static readonly MenuEntry[] Samples =
    {
        new(1, "Attack", MenuCategory.Attack), new(119, "Stone", MenuCategory.Magic),
        new(120, "Cure", MenuCategory.Magic), new(135, "Cura", MenuCategory.Magic),
        new(131, "Curaga", MenuCategory.Magic, false), new(139, "Holy", MenuCategory.Magic),
        new(16532, "Dia", MenuCategory.Magic), new(25859, "Glarega", MenuCategory.Magic),
        new(2, "Potion", MenuCategory.Items, Quantity: 8, IsItem: true),
        new(3, "Ether", MenuCategory.Items, Quantity: 3, IsItem: true),
        new(4, "Inner Release", MenuCategory.Drive), new(5, "Presence of Mind", MenuCategory.Drive, false),
        new(6, "Summon Carbuncle", MenuCategory.Summon), new(7, "Summon Ifrit", MenuCategory.Summon, false),
        new(8, "Afflatus Misery", MenuCategory.Limit), new(9, "Final Heaven", MenuCategory.Limit, IsLimitBreak: true),
        new(10, "Jugular Rip", MenuCategory.Reaction),
        new(20730, "Lost Arise", MenuCategory.Reaction, Relation: "Duty"),
        new(10229, "Mega Potion", MenuCategory.Reaction, Relation: "Duty"),
    };

    private static readonly (int Index, MenuActionStage Stage, float Wait)[] Story =
    {
        (0, MenuActionStage.Confirmed, .85f), (3, MenuActionStage.Casting, 1.1f),
        (3, MenuActionStage.Confirmed, .65f), (7, MenuActionStage.Confirmed, .9f),
        (1, MenuActionStage.Casting, .55f), (1, MenuActionStage.Cancelled, .75f),
        (4, MenuActionStage.Unavailable, .7f), (8, MenuActionStage.Confirmed, 1), (9, MenuActionStage.Confirmed, 1),
        (10, MenuActionStage.Confirmed, 1), (12, MenuActionStage.Confirmed, 1),
        (14, MenuActionStage.Confirmed, 1), (16, MenuActionStage.Attempt, .6f),
        (16, MenuActionStage.Confirmed, .85f), (18, MenuActionStage.Confirmed, 1f),
        (17, MenuActionStage.Casting, 3f), (17, MenuActionStage.Confirmed, .85f),
        (15, MenuActionStage.Confirmed, 2.2f),
    };

    private void StepPreview(double now)
    {
        if (now < demoAt) return;
        if (!runningDemo)
        {
            if (simulatedCast is { Relation: "Duty" } manual)
                Simulate(manual, MenuActionStage.Confirmed, now);
            return;
        }
        var (index, stage, wait) = Story[demoIndex];
        if (index == 16 && stage == MenuActionStage.Attempt)
            demo.SetReaction(Options.Reactions && Options.ReadyStrip ? Samples[index] : null, now);
        else
        {
            demo.SetReaction(null, now);
            float duration = Samples[index].Relation == "Duty" ? wait : 1.1f;
            Simulate(Samples[index], stage, now, stage == MenuActionStage.Casting ? duration : 0);
        }
        demoAt = now + wait;
        demoIndex = (demoIndex + 1) % Story.Length;
    }

    private void Simulate(MenuEntry entry, MenuActionStage stage, double now, float cast = 0, bool useSamples = true)
    {
        if (!preview) StartPreview();
        if (useSamples)
        {
            sampleItems.Observe(entry, stage);
            if (entry.IsItem && stage == MenuActionStage.Confirmed) lastSampleItem = entry.Id;
            SetSampleRoster();
        }
        if (entry.Category == MenuCategory.Reaction && !Options.Reactions)
            entry = entry with { Category = MenuCategory.Attack };
        bool finishing = simulatedCast?.Key == entry.Key && stage is MenuActionStage.Cancelled or MenuActionStage.Confirmed;
        if (!finishing) ++demoSeq;
        simulatedCast = stage == MenuActionStage.Casting ? entry : null;
        if (!runningDemo && simulatedCast != null) demoAt = now + cast;
        demo.Observe(entry, stage, demoSeq, cast, now, Options);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { observer.Dispose(); }
        finally
        {
            audio.Dispose();
            renderer.Dispose();
            pending.Clear();
        }
    }
}
