using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AlwaysBeCasting.Game;

/// <summary>An action the game executed for the player.</summary>
/// <param name="Sequence">The request's sequence number, which the server's answer carries.</param>
/// <param name="GcdTotal">The GCD recast the game had running right after (seconds).</param>
/// <param name="CastTime">The cast the action started (seconds), 0 if instant.</param>
/// <param name="Buffs">The player's statuses then that can change a cast or recast (<see cref="TimingBuffs"/>).</param>
internal sealed record ActionUsedEvent(
    double Time, byte Kind, uint Id, ushort Sequence, bool GcdActive, float GcdElapsed, float GcdTotal, float CastTime,
    uint CastActionId, float CastElapsed, float CastTotal, uint[] Buffs) : GameEvent(Time);

/// <summary>The server's answer to one of the player's actions.</summary>
internal sealed record AnswerEvent(double Time, ushort Sequence, uint ActionId, byte ActionType, float AnimationLock) : GameEvent(Time);

/// <summary>A message from the LogMessage sheet that the game showed.</summary>
internal sealed record LogMessageEvent(double Time, uint MessageId) : GameEvent(Time);

internal abstract record GameEvent(double Time);

/// <summary>
/// The plugin's only hooks, and they only watch: each detour calls the game's function with the same arguments,
/// returns its result unchanged, and then copies what it needs into <see cref="Events"/>. Nothing is written to the
/// game, and nothing sent to or received from the server changes.
/// </summary>
internal sealed unsafe class ActionHooks : IDisposable
{
    /// <summary>The GCD's recast group in ActionManager (cooldown group 58 in the Action sheet).</summary>
    public const int GcdRecastGroup = 57;

    private readonly Stopwatch clock;
    private readonly Hook<ActionManager.Delegates.UseActionLocation> useActionLocationHook;
    private readonly Hook<ActionEffectHandler.Delegates.Receive> receiveHook;
    private bool loggedUseError;
    private bool loggedReceiveError;
    private bool loggedStatusError;

    public ActionHooks(Stopwatch clock)
    {
        this.clock = clock;
        useActionLocationHook = Service.GameInteropProvider.HookFromAddress<ActionManager.Delegates.UseActionLocation>(
            (nint)ActionManager.MemberFunctionPointers.UseActionLocation, UseActionLocationDetour);
        receiveHook = Service.GameInteropProvider.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
            ActionEffectHandler.Addresses.Receive.Value, ReceiveDetour);
        useActionLocationHook.Enable();
        receiveHook.Enable();
    }

    /// <summary>What the hooks saw, in order. Drained on the framework thread.</summary>
    public ConcurrentQueue<GameEvent> Events { get; } = new();

    private volatile uint localEntityId;

    /// <summary>The player's entity id, set on the framework thread; answers to anyone else are ignored.</summary>
    public uint LocalEntityId
    {
        get => localEntityId;
        set => localEntityId = value;
    }

    public void Dispose()
    {
        useActionLocationHook.Dispose();
        receiveHook.Dispose();
    }

    /// <summary>Called by the game for every action the player executes, queued ones included.</summary>
    private bool UseActionLocationDetour(
        ActionManager* manager, ActionType actionType, uint actionId, ulong targetId, Vector3* location, uint extraParam, byte a7)
    {
        var result = useActionLocationHook.Original(manager, actionType, actionId, targetId, location, extraParam, a7);
        try {
            if (result && manager != null) {
                Record(manager, actionType, actionId);
            }
        }
        catch (Exception e) {
            if (!loggedUseError) {
                Service.Log.Error(e, "Could not read an action the game executed");
                loggedUseError = true;
            }
        }

        return result;
    }

    private void Record(ActionManager* manager, ActionType actionType, uint actionId)
    {
        var time = clock.Elapsed.TotalSeconds;
        var cooldowns = manager->Cooldowns;
        var gcd = cooldowns.Length > GcdRecastGroup ? cooldowns[GcdRecastGroup] : default;

        // A cast just started for this action: its cast fields name it and have barely moved.
        var castId = manager->CastActionId;
        var castElapsed = manager->CastTimeElapsed;
        var castTotal = manager->CastTimeTotal;
        var startedCast = (castId == actionId || manager->CastSpellId == actionId) && castTotal > 0 && castElapsed < 0.1f;

        Events.Enqueue(new ActionUsedEvent(
            time, (byte)actionType, actionId, manager->LastUsedActionSequence, gcd.IsActive, gcd.Elapsed, gcd.Total,
            startedCast ? castTotal : 0, castId, castElapsed, castTotal, TimingStatuses()));
    }

    /// <summary>
    /// The player's statuses that can change a cast or recast. Read as the action goes off: the server takes a
    /// consumed one (Swiftcast) away only later.
    /// </summary>
    private uint[] TimingStatuses()
    {
        // On its own: the action is recorded even if the statuses can't be read.
        try {
            if (Service.ObjectTable.LocalPlayer is not { } player) {
                return [];
            }

            List<uint>? found = null;
            foreach (var status in player.StatusList) {
                var id = status.StatusId;
                if (id != 0 && TimingBuffs.Contains(id)) {
                    (found ??= []).Add(id);
                }
            }

            return found is null ? [] : [.. found];
        }
        catch (Exception e) {
            if (!loggedStatusError) {
                Service.Log.Error(e, "Could not read the player's statuses");
                loggedStatusError = true;
            }

            return [];
        }
    }

    /// <summary>Called by the game for every action effect it receives, anyone's.</summary>
    private void ReceiveDetour(
        uint casterEntityId, Character* casterPtr, Vector3* targetPos, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targetEntityIds)
    {
        receiveHook.Original(casterEntityId, casterPtr, targetPos, header, effects, targetEntityIds);
        try {
            var local = LocalEntityId;
            if (header != null && local != 0 && casterEntityId == local) {
                Events.Enqueue(new AnswerEvent(
                    clock.Elapsed.TotalSeconds, header->SourceSequence, header->ActionId, header->ActionType, header->AnimationLock));
            }
        }
        catch (Exception e) {
            if (!loggedReceiveError) {
                Service.Log.Error(e, "Could not read an action effect");
                loggedReceiveError = true;
            }
        }
    }
}
