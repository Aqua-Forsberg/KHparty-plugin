using System;
using System.Collections.Generic;

namespace KingdomHeartsPlugin.Commands;

internal enum MenuActionStage { Attempt, Queued, Casting, Confirmed, Cancelled, Unavailable }

// A read-only sample for the meter. Reaching the end never confirms an action.
internal readonly record struct MenuCast(uint Sequence, float Elapsed, float Duration, string? DutyName = null)
{
    public bool Active => Sequence != 0 &&
        float.IsFinite(Duration) && Duration > 0 && float.IsFinite(Elapsed);
    public float Progress => Active ? Math.Clamp(Elapsed / Duration, 0, 1) : 0;
}

// Sequence is the local request generation, not a damage effect or target counter.
// Action, Item (with the client's HQ marker) and PetAction are separate namespaces.
internal readonly record struct MenuObservation(uint ActionId, MenuActionStage Stage,
    bool IsItem = false, uint Sequence = 0, float CastSeconds = 0, bool IsPetCommand = false,
    MenuDutySlot Duty = default);

internal readonly record struct ObservedCommand(uint Id, bool Item = false, bool Pet = false, MenuDutySlot Duty = default)
{
    // Installed Action rows 7 and 8 are melee and ranged auto-attacks. These same
    // numbers can legitimately occur in Item and PetAction, including Sic/Obey.
    public bool Valid => Id != 0 && (Item || Pet || Id is not (7 or 8));
    // GeneralAction 7 and 8 are travel buttons. Only translate these in
    // that namespace, before the ordinary Action auto-attack filter.
    public static ObservedCommand GeneralTravel(uint id) => id switch
    {
        4 => new(3), // Sprint
        7 => new(5), // Teleport
        8 => new(6), // Return
        _ => default
    };
    public bool IsTravel => !Item && !Pet && Duty.Entry == null && Id is 3 or 5 or 6 or 29057;
    public MenuObservation At(MenuActionStage stage, uint sequence = 0, float duration = 0) =>
        new(Id, stage, Item, sequence, duration, Pet, Duty);
}

// Pure reducer. Only an observed local request can be acknowledged. No target,
// DoT, pet damage, cast timer completion or cooldown transition creates a success.
internal sealed class MenuObservationTracker(Action<MenuObservation> emit)
{
    private readonly record struct Pending(ObservedCommand Command, long Deadline, bool Casting);
    private readonly Dictionary<uint, Pending> pending = new();
    private readonly List<uint> expired = new();
    private readonly Queue<uint> retired = new();
    private ObservedCommand queued, ground, lastFailure, lastPet;
    private long failureAt, petAt;
    private uint casting;
    private uint localCast = ushort.MaxValue;
    private long castMissingSince = -1;

    public MenuCast ReadCast(uint sequence, float elapsed, float duration)
    {
        if (sequence != casting || !pending.TryGetValue(sequence, out var request)) return default;
        var entry = request.Command.Duty.Entry;
        return new(sequence, elapsed, duration, entry?.Category == MenuCategory.Reaction ? entry.Name : null);
    }

    public void Reset()
    {
        pending.Clear();
        retired.Clear();
        expired.Clear();
        queued = ground = lastFailure = lastPet = default;
        failureAt = petAt = casting = 0;
        castMissingSince = -1;
    }

    public void Selection(ObservedCommand command, bool isGround)
    {
        if (!command.Valid) return;
        if (isGround)
        {
            if (ground == command) return;
            ground = command;
            queued = default;
            emit(command.At(MenuActionStage.Attempt));
        }
        else
        {
            if (queued == command) return;
            queued = command;
            emit(command.At(MenuActionStage.Queued));
        }
    }

    // Opening a destination list or confirmation dialog can succeed before
    // a request exists. Show a press without claiming completion or a cast.
    public void TravelPress(ObservedCommand command)
    {
        if (!command.IsTravel || command == queued || command == ground) return;
        foreach (var request in pending.Values)
            if (request.Command == command) return;
        emit(command.At(MenuActionStage.Attempt));
    }

    // The local travel cast bar may be present before a source sequence.
    // Prefer a matching issued request, otherwise use a display-only key
    // outside the client's 16-bit range. It cannot acknowledge an action.
    public uint CastSequence(ObservedCommand command, uint sequence, float duration)
    {
        if (sequence != 0 || !command.IsTravel || command.Id is not (5 or 6) ||
            !float.IsFinite(duration) || duration <= 0) return sequence;
        if (pending.TryGetValue(casting, out var current) && current.Command == command) return casting;
        foreach (var pair in pending)
            if (pair.Value.Command == command) return pair.Key;
        return ++localCast;
    }

    public void Reject(ObservedCommand command, long now)
    {
        if (!command.Valid || queued == command || ground == command) return;
        foreach (var request in pending.Values)
            if (request.Command == command) return;
        if (lastFailure == command && now - failureAt < 300) return;
        lastFailure = command;
        failureAt = now;
        emit(command.At(MenuActionStage.Unavailable));
    }

    public void Issued(ObservedCommand command, uint sequence, long now)
    {
        if (!command.Valid || sequence == 0 || pending.ContainsKey(sequence) || retired.Contains(sequence)) return;
        bool selected = queued == command || ground == command;
        queued = ground = default;
        pending[sequence] = new(command, now + 8000, false);
        if (!selected) emit(command.At(MenuActionStage.Attempt, sequence));
    }

    // Basic pet orders can complete entirely on the local client without consuming
    // an action sequence. Only a successful explicit PetAction callback gets here.
    public void PetOrder(ObservedCommand command, long now)
    {
        if (!command.Valid || !command.Pet || (lastPet == command && now - petAt < 80)) return;
        lastPet = command;
        petAt = now;
        queued = ground = default;
        emit(command.At(MenuActionStage.Confirmed));
    }

    public void Casting(ObservedCommand command, uint sequence, float duration, long now)
    {
        if (sequence == 0 || retired.Contains(sequence)) return;
        // Some item casts expose the underlying spell rather than the bag row.
        // Keep the initiating row and quality until that request is retired.
        if (pending.TryGetValue(sequence, out var request) &&
            (request.Command.Item || request.Command.Pet || request.Command.Duty.Entry != null))
            command = request.Command;
        if (!command.Valid) return;
        if (casting == sequence) { castMissingSince = -1; return; }
        if (casting > ushort.MaxValue && pending[casting].Command == command)
        {
            // A real sequence has arrived for this same local travel cast.
            pending.Remove(casting);
            Retire(casting);
        }
        else if (casting != 0) Cancel(casting);
        if (queued == command) queued = default;
        if (ground == command) ground = default;
        casting = sequence;
        castMissingSince = -1;
        var castTime = float.IsFinite(duration) ? Math.Clamp(duration, 0, 120) : 0;
        pending[sequence] = new(command, now + (long)(castTime * 1000) + 8000, true);
        emit(command.At(MenuActionStage.Casting, sequence, castTime));
    }

    public void Response(uint sequence, ObservedCommand resolved = default)
    {
        if (sequence == 0 || !pending.Remove(sequence, out var request)) return;
        Retire(sequence);
        // For a consumable, keep the exact HQ item ID even if the client returns
        // its corresponding spell ID. Pet orders also keep their own row space.
        var command = resolved.Valid && !request.Command.Item && !request.Command.Pet && request.Command.Duty.Entry == null &&
            !resolved.Item && !resolved.Pet ? resolved : request.Command;
        emit(command.At(MenuActionStage.Confirmed, sequence));
    }

    public void Acknowledged(uint sequence)
    {
        // Instant actions need not leave CastInfo response data. For an actual
        // cast, wait for the local cast response instead of trusting its clock.
        if (pending.TryGetValue(sequence, out var request) && !request.Casting) Response(sequence);
    }

    public void Cancel(uint sequence)
    {
        if (sequence == 0 || casting > ushort.MaxValue) sequence = casting;
        if (!pending.Remove(sequence, out var request)) return;
        Retire(sequence);
        emit(request.Command.At(MenuActionStage.Cancelled, sequence));
    }

    private void Retire(uint sequence)
    {
        // A second callback for a completed cast must not rekindle its cast bar.
        // Keep only recent sequences so a wrapped 16-bit counter works normally.
        retired.Enqueue(sequence);
        if (retired.Count > 64) retired.Dequeue();
        if (sequence == casting) { casting = 0; castMissingSince = -1; }
    }

    public void Tick(long now, bool isCasting, bool isQueued, bool isTargeting)
    {
        if (casting != 0 && !isCasting)
        {
            if (castMissingSince < 0) castMissingSince = now;
            else if (now - castMissingSince >= 350) Cancel(casting);
        }
        if (!isQueued && queued.Valid)
        {
            var old = queued;
            queued = default;
            emit(old.At(MenuActionStage.Cancelled));
        }
        if (!isTargeting && ground.Valid)
        {
            var old = ground;
            ground = default;
            emit(old.At(MenuActionStage.Cancelled));
        }
        expired.Clear();
        foreach (var pair in pending)
            if (now >= pair.Value.Deadline) expired.Add(pair.Key);
        foreach (var sequence in expired)
        {
            // A missing acknowledgement is not proof of failure either.
            pending.Remove(sequence);
            Retire(sequence);
        }
    }
}
