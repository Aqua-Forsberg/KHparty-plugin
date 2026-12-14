using System;
using System.Collections.Concurrent;
using System.Numerics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using UseDelegate = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Delegates.UseAction;
using LocationDelegate = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Delegates.UseActionLocation;
using CancelDelegate = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Delegates.OnCastCancelled;

namespace KingdomHeartsPlugin.Commands;

// Watch the local action manager only. These callbacks pass every argument and the
// return value through unchanged. No input generation, target changes, combat log
// parsing or network callbacks. All presentation runs on the framework update.
internal sealed unsafe class MenuObserver : IDisposable
{
    private enum Change { Issued, Reject, Pet, Cancel, TravelPress }
    private readonly record struct Sample(Change Kind, ActionType Type, uint Id, uint Sequence);
    private readonly ConcurrentQueue<Sample> samples = new();
    private readonly MenuObservationTracker tracker;
    private readonly MenuDutyActions duty;
    public MenuCast Cast { get; private set; }
    private Hook<UseDelegate>? use;
    private Hook<LocationDelegate>? location;
    private Hook<CancelDelegate>? cancel;
    private volatile bool running;
    private bool disposed;
    private ushort handled;
    private uint roleplayLimit;
    private uint response;
    [ThreadStatic] private static int locationCount;
    public string Status { get; private set; } = "Observation paused";

    public MenuObserver(Action<MenuObservation> emit, MenuDutyActions duty)
    {
        tracker = new(emit);
        this.duty = duty;
    }

    // Keep lookups and all presentation work out of native callbacks. The location
    // callback already contains the adjusted ID. A queued or refused *base* input
    // can still need level-sync and conditional adjustment.
    private ObservedCommand Command(ActionType type, uint id, ActionManager* adjust = null, bool issued = false)
    {
        if (id == 0) return default;
        switch (type)
        {
            case ActionType.Action:
                if (id is 7 or 8) return default;
                var equipped = duty.Action(id, issued);
                if (equipped.Valid) return equipped;
                if (adjust != null && KingdomHeartsPlugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out _))
                {
                    var adjusted = adjust->GetAdjustedActionId(id);
                    if (adjusted != 0) id = adjusted;
                    equipped = duty.Action(id);
                    if (equipped.Valid) return equipped;
                }
                return new(id);
            case ActionType.Item: return new(id, Item: true);
            case ActionType.PetAction: return new(id, Pet: true);
            case ActionType.PvPAction:
                return KingdomHeartsPlugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.PvPAction>().TryGetRow(id, out var pvp)
                    ? new(pvp.Action.RowId) : default;
            case ActionType.GeneralAction when id is 26 or 27: return duty.General(id, issued);
            case ActionType.GeneralAction when id == 3: // Party Limit Break
                if (roleplayLimit != 0) return new(roleplayLimit);
                var lb = LimitBreakController.Instance();
                var player = KingdomHeartsPlugin.Ot.LocalPlayer;
                if (lb == null || lb->IsPvP || player == null || !player.ClassJob.IsValid) return default;
                var job = player.ClassJob.Value;
                int bars = lb->BarUnits == 0 ? 0 : lb->CurrentUnits / lb->BarUnits;
                // With no bars the UI can report the attempted first tier as
                // unavailable. Successful LBs arrive with the concrete Action ID.
                return new(bars switch { >= 3 => job.LimitBreak3.RowId, 2 => job.LimitBreak2.RowId, _ => job.LimitBreak1.RowId });
            case ActionType.GeneralAction: return ObservedCommand.GeneralTravel(id);
            default: return default;
        }
    }

    private void Start(ActionManager* manager, CastInfo* cast)
    {
        handled = manager->LastHandledActionSequence;
        response = cast->ResponseGlobalSequence;
        running = true;
        try
        {
            var api = KingdomHeartsPlugin.Interop;
            use ??= api.HookFromAddress<UseDelegate>((nint)ActionManager.MemberFunctionPointers.UseAction, ObserveUse);
            location ??= api.HookFromAddress<LocationDelegate>((nint)ActionManager.MemberFunctionPointers.UseActionLocation, ObserveLocation);
            cancel ??= api.HookFromAddress<CancelDelegate>((nint)ActionManager.MemberFunctionPointers.OnCastCancelled, ObserveCancel);
            location.Enable();
            use.Enable();
            cancel.Enable();
            Status = "Watching local actions, queues, casts and acknowledgements";
        }
        catch (Exception ex)
        {
            DisableCallbacks();
            Status = "Limited observation (cast / queue state only). See /xllog.";
            KingdomHeartsPlugin.Pl.Warning(ex, "KH command menu could not attach local action observers. Using passive cast and queue state.");
        }
    }

    private void ObserveLocalPress(ActionType type, uint id)
    {
        if (type == ActionType.PetAction) samples.Enqueue(new(Change.Pet, type, id, 0));
        else if ((type == ActionType.GeneralAction && ObservedCommand.GeneralTravel(id).Valid) ||
                 (type == ActionType.Action && new ObservedCommand(id).IsTravel) || type == ActionType.PvPAction)
            samples.Enqueue(new(Change.TravelPress, type, id, 0));
    }

    private bool ObserveUse(ActionManager* manager, ActionType type, uint id, ulong target, uint extra,
        ActionManager.UseActionMode mode, uint combo, bool* targeted)
    {
        var before = manager->LastUsedActionSequence;
        var nested = locationCount;
        bool result = use!.Original(manager, type, id, target, extra, mode, combo, targeted);
        // UseActionLocation handles adjusted IDs, ground placements and queue
        // execution. Do not replay the outer base action as another request.
        if (nested == locationCount && running)
        {
            var sequence = manager->LastUsedActionSequence;
            if (before != sequence)
                samples.Enqueue(new(Change.Issued, type, id, sequence));
            else if (!result && mode != ActionManager.UseActionMode.Queue)
                samples.Enqueue(new(Change.Reject, type, id, 0));
            else if (result && !manager->ActionQueued && manager->AreaTargetingActionId == 0)
                ObserveLocalPress(type, id);
        }
        return result;
    }

    private bool ObserveLocation(ActionManager* manager, ActionType type, uint id, ulong target,
        Vector3* position, uint extra, byte flags)
    {
        var before = manager->LastUsedActionSequence;
        bool result = location!.Original(manager, type, id, target, position, extra, flags);
        unchecked { locationCount++; }
        if (running)
        {
            var sequence = manager->LastUsedActionSequence;
            if (sequence != before) samples.Enqueue(new(Change.Issued, type, id, sequence));
            else if (!result) samples.Enqueue(new(Change.Reject, type, id, 0));
            else ObserveLocalPress(type, id);
        }
        return result;
    }

    private void ObserveCancel(ActionManager* manager)
    {
        var sequence = manager->LastUsedActionSequence;
        cancel!.Original(manager);
        if (running) samples.Enqueue(new(Change.Cancel, default, 0, sequence));
    }

    public void Update(uint roleplayLimit)
    {
        if (disposed) return;
        this.roleplayLimit = roleplayLimit;
        var player = KingdomHeartsPlugin.Ot.LocalPlayer;
        var manager = ActionManager.Instance();
        if (player == null || player.Address == 0 || manager == null) { Reset(); return; }
        var cast = &((BattleChara*)player.Address)->CastInfo;
        if (!running) Start(manager, cast);
        long now = Environment.TickCount64;
        bool targeting = manager->AreaTargetingActionId != 0 && manager->AreaTargetingActionType != ActionType.None;
        var targetCommand = targeting ? Command(manager->AreaTargetingActionType, manager->AreaTargetingActionId) : default;
        var queuedCommand = manager->ActionQueued ? Command(manager->QueuedActionType, manager->QueuedActionId, manager) : default;
        while (samples.TryDequeue(out var sample))
        {
            var command = Command(sample.Type, sample.Id, sample.Kind == Change.Reject ? manager : null,
                issued: sample.Kind == Change.Issued);
            switch (sample.Kind)
            {
                case Change.Issued: tracker.Issued(command, sample.Sequence, now); break;
                case Change.Reject:
                    if (command != queuedCommand && command != targetCommand) tracker.Reject(command, now);
                    break;
                case Change.Pet: tracker.PetOrder(command, now); break;
                case Change.TravelPress:
                    if (command != queuedCommand && command != targetCommand) tracker.TravelPress(command);
                    break;
                case Change.Cancel: tracker.Cancel(sample.Sequence); break;
            }
        }

        uint castSequence = cast->SourceSequence;
        if (cast->IsCasting)
        {
            var command = Command((ActionType)cast->ActionType, cast->ActionId);
            castSequence = tracker.CastSequence(command, castSequence, cast->TotalCastTime);
            tracker.Casting(command, castSequence, cast->TotalCastTime, now);
        }
        if (cast->ResponseGlobalSequence != response)
        {
            response = cast->ResponseGlobalSequence;
            if (response != 0 && cast->ResponseSourceSequence != 0)
                tracker.Response(cast->ResponseSourceSequence, Command(cast->ResponseActionType, cast->ResponseActionId));
        }
        if (manager->LastHandledActionSequence != handled)
        {
            handled = manager->LastHandledActionSequence;
            tracker.Acknowledged(handled);
        }
        if (targeting) tracker.Selection(targetCommand, true);
        else if (manager->ActionQueued) tracker.Selection(queuedCommand, false);
        tracker.Tick(now, cast->IsCasting, manager->ActionQueued, targeting);
        Cast = cast->IsCasting ? tracker.ReadCast(castSequence, cast->CurrentCastTime, cast->TotalCastTime) : default;
    }

    private void DisableCallbacks()
    {
        if (cancel?.IsEnabled == true) cancel.Disable();
        if (use?.IsEnabled == true) use.Disable();
        if (location?.IsEnabled == true) location.Disable();
    }

    public void Reset()
    {
        Cast = default;
        if (!running) return;
        running = false;
        DisableCallbacks();
        samples.Clear();
        tracker.Reset();
        Status = "Observation paused";
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Reset();
        cancel?.Dispose();
        use?.Dispose();
        location?.Dispose();
    }
}
