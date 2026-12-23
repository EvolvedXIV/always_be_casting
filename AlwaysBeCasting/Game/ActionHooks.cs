using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Network;

namespace AlwaysBeCasting.Game;

/// <summary>An action the game executed for the player.</summary>
/// <param name="Sequence">The request's sequence number, which the server's answer carries.</param>
/// <param name="GcdTotal">The GCD recast the game had running right after (seconds).</param>
/// <param name="CastTime">The cast the action started (seconds), 0 if instant.</param>
/// <param name="Buffs">The player's statuses then that can change a cast or recast (<see cref="TimingBuffs"/>).</param>
/// <param name="PressedAt">When the player pressed the button that used it, if seen.</param>
/// <param name="Press">How that press went.</param>
/// <param name="TargetId">What it was used on (a game object id), for the testing builds' logs.</param>
internal sealed record ActionUsedEvent(
    double Time, byte Kind, uint Id, ushort Sequence, bool GcdActive, float GcdElapsed, float GcdTotal, float CastTime,
    uint CastActionId, float CastElapsed, float CastTotal, uint[] Buffs, double? PressedAt, PressKind Press, ulong TargetId)
    : GameEvent(Time);

/// <summary>The server's answer to one of the player's actions: its result.</summary>
/// <param name="LockAfter">The game's animation lock right after it handled the answer (seconds).</param>
internal sealed record AnswerEvent(
    double Time, ushort Sequence, uint ActionId, byte ActionType, float AnimationLock, float LockAfter) : GameEvent(Time);

/// <summary>The server's message that the player's cast started: its reply to the request.</summary>
/// <param name="TargetId">What it is cast on (an entity id).</param>
internal sealed record CastConfirmedEvent(
    double Time, uint ActionId, uint SpellId, byte ActionType, float CastTime, uint TargetId) : GameEvent(Time);

/// <summary>The server refused one of the player's actions (ActorControlSelf, category 0x2BC).</summary>
/// <param name="Args">The message's numbers, for the debug window.</param>
internal sealed record RejectedEvent(double Time, uint ActionId, ushort Sequence, uint[] Args) : GameEvent(Time);

/// <summary>The server cancelled the player's cast (ActorControl, category 0x0F).</summary>
/// <param name="Args">The message's numbers, for the debug window.</param>
/// <param name="Cause">What the cast's target says about it (<see cref="CastWatch"/>), filled in as the message is read.</param>
internal sealed record CastCancelledByServerEvent(double Time, uint ActionId, uint[] Args, CancelCause Cause = CancelCause.None)
    : GameEvent(Time);

/// <summary>
/// Something in the fight forced the player: an action's effect on them knocked them back, drew them in or
/// interrupted them. A cast cancelled then wasn't the player's doing.
/// </summary>
/// <param name="ActionType">The forcing action's type and id (an enemy's, usually).</param>
/// <param name="EffectType">The effect's number, for the logs (<see cref="EffectTypes.Forcing"/>).</param>
/// <param name="Cause">What it did: a knockback, a draw-in or an interrupt.</param>
internal sealed record ForcedEvent(double Time, byte ActionType, uint ActionId, byte EffectType, CancelCause Cause)
    : GameEvent(Time);

/// <summary>
/// An enemy's action went off that the fight in progress waits for (<see cref="Fight.WatchedActions"/>): a phase starting,
/// or a mechanic resolved.
/// </summary>
internal sealed record EnemyActionEvent(double Time, uint ActionId, uint CasterId) : GameEvent(Time);

/// <summary>A player's attack landed on an enemy: it hurt it, or did nothing (<see cref="EnemyImmunity"/>).</summary>
/// <param name="Own">The attack was the player's own, not someone else's.</param>
internal sealed record HitEvent(double Time, uint EnemyId, bool Hurt, bool Own) : GameEvent(Time);

/// <summary>
/// An enemy's look-away (or look-at) mechanic went off: its action's effect came (<see cref="GameData.IsLookAway"/>),
/// whoever it hit.
/// </summary>
/// <param name="CasterId">The enemy's entity id.</param>
internal sealed record LookAwayEvent(double Time, uint ActionId, uint CasterId) : GameEvent(Time);

/// <summary>
/// Any other ActorControl message for the player, while the debug window's trace is on (testing builds): what the
/// server told the client, for checking timings.
/// </summary>
internal sealed record ServerMessageEvent(double Time, uint Category, uint[] Args) : GameEvent(Time);

/// <summary>A range message from the LogMessage sheet that the game showed (<see cref="Analysis.RangeMessages"/>).</summary>
/// <param name="Counted">It is flagged in the report: about a press the game refused, or a cast cancelled for range.</param>
/// <param name="PressType">The press it came with (type and id), if any.</param>
internal sealed record LogMessageEvent(double Time, uint MessageId, bool Counted = true, byte PressType = 0, uint PressId = 0)
    : GameEvent(Time);

internal abstract record GameEvent(double Time);

/// <summary>
/// The plugin's only hooks, and they only watch: each detour calls the game's function with the same arguments,
/// returns its result unchanged, and copies what it needs into <see cref="Events"/>. They only read the game's
/// memory: nothing is written to the game, and nothing sent to or received from the server changes.
/// </summary>
/// <remarks>
/// What they follow, for each of the player's actions: the press (<c>UseAction</c>, which also puts an action in the
/// queue and uses it from there), the use, when the game sends its request to the server (<c>UseActionLocation</c>),
/// the server's message that a cast started (<c>HandleActorCastPacket</c>), its result (<c>ActionEffectHandler</c>),
/// and a refusal or a cancelled cast (<c>HandleActorControlPacket</c>).
/// </remarks>
internal sealed unsafe class ActionHooks : IDisposable
{
    /// <summary>The GCD's recast group in ActionManager (cooldown group 58 in the Action sheet).</summary>
    public const int GcdRecastGroup = 57;

    /// <summary>ActorControlSelf: the server refused an action (args: 3 the action, 6 the request's sequence).</summary>
    public const uint ActionRejected = 0x2BC;

    /// <summary>ActorControl: the server cancelled a cast (args: 3 the action).</summary>
    public const uint CancelCast = 0x0F;

    /// <summary>
    /// ActorControlSelf: a cooldown from the server (xivres; seen in game for Hyosho Ranryu as 57, 16492, 150: the
    /// recast group from 0, the action, the time in 10 ms). The client starts that recast again when it arrives.
    /// </summary>
    public const uint ServerCooldown = 0x11;

    /// <summary>An entity id's first digit says what it is: a player, or one of the game's own (enemies, pets).</summary>
    private const uint PlayerIds = 1;

    private const uint NpcIds = 4;

    /// <summary>A press kept longer than this without its action being used is forgotten.</summary>
    private const double StalePress = 5;

    /// <summary>A message shown this long after a refused press is taken to be about it.</summary>
    private const double RefusedPressMessageWindow = 0.25;

    private readonly Stopwatch clock;
    private readonly Func<uint, bool> isLookAway;
    private readonly Hook<ActionManager.Delegates.UseActionLocation> useActionLocationHook;
    private readonly Hook<ActionEffectHandler.Delegates.Receive> receiveHook;
    private readonly Hook<ActionManager.Delegates.UseAction>? useActionHook;
    private readonly Hook<PacketDispatcher.Delegates.HandleActorCastPacket>? actorCastHook;
    private readonly Hook<ActorControlDelegate>? actorControlHook;
    private bool loggedUseError;
    private bool loggedReceiveError;
    private bool loggedStatusError;
    private bool loggedPressError;
    private bool loggedServerError;

    /// <summary>The <c>UseAction</c> call in progress (a press, or the game using the queued action), if any.</summary>
    private UseCall? useCall;

    /// <summary>The press that put the action now in the queue in it.</summary>
    private Press? queuedPress;

    /// <summary>The press that started placing an area-targeted action.</summary>
    private Press? aimPress;

    /// <summary>The last press the game didn't use, queue or start placing (<c>UseAction</c> returned false).</summary>
    private Press? refusedPress;

    private volatile bool traceServer;

    /// <summary>Every ActorControl message for the player goes to <see cref="Events"/> (the debug window's trace).</summary>
    public bool TraceServer
    {
        get => traceServer;
        set => traceServer = value;
    }

    /// <summary>The plugin sees presses: its optional <c>UseAction</c> hook is on.</summary>
    public bool HasPressHook => useActionHook is not null;

    /// <summary>
    /// The press a message the game shows now is about: the <c>UseAction</c> call in progress, or a press the game
    /// refused just before. Null when there is none: the message isn't about a press.
    /// </summary>
    public (byte Type, uint Id)? PressBehindMessage()
    {
        if (useCall is { } call) {
            return ((byte)call.Type, call.Id);
        }

        return refusedPress is { } refused && clock.Elapsed.TotalSeconds - refused.Time is >= 0 and <= RefusedPressMessageWindow
            ? ((byte)refused.Type, refused.Id)
            : null;
    }

    /// <param name="isLookAway">Whether an action is an enemy's look-away (<see cref="GameData.IsLookAway"/>).</param>
    public ActionHooks(Stopwatch clock, Func<uint, bool> isLookAway)
    {
        this.clock = clock;
        this.isLookAway = isLookAway;
        useActionLocationHook = Service.GameInteropProvider.HookFromAddress<ActionManager.Delegates.UseActionLocation>(
            (nint)ActionManager.MemberFunctionPointers.UseActionLocation, UseActionLocationDetour);
        receiveHook = Service.GameInteropProvider.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
            ActionEffectHandler.Addresses.Receive.Value, ReceiveDetour);
        useActionLocationHook.Enable();
        receiveHook.Enable();

        // These add detail (the press, the cast's start, refusals); the plugin works without any of them.
        useActionHook = TryHook<ActionManager.Delegates.UseAction>(
            "UseAction", (nint)ActionManager.MemberFunctionPointers.UseAction, UseActionDetour);
        actorCastHook = TryHook<PacketDispatcher.Delegates.HandleActorCastPacket>(
            "HandleActorCastPacket", PacketDispatcher.Addresses.HandleActorCastPacket.Value, ActorCastDetour);
        actorControlHook = TryHook<ActorControlDelegate>(
            "HandleActorControlPacket", PacketDispatcher.Addresses.HandleActorControlPacket.Value, ActorControlDetour);
    }

    /// <summary>
    /// <c>PacketDispatcher.HandleActorControlPacket</c>, declared here with its last argument (a bool) as a byte, so it
    /// goes back to the game exactly as it came, whatever the marshalling rules (ClientStructs' delegate has a plain
    /// bool there).
    /// </summary>
    private delegate void ActorControlDelegate(
        uint entityId, uint category, uint arg1, uint arg2, uint arg3, uint arg4, uint arg5, uint arg6, uint arg7,
        uint arg8, ulong targetId, byte isRecorded);

    /// <summary>What the hooks saw, in order. Drained on the framework thread.</summary>
    public ConcurrentQueue<GameEvent> Events { get; } = new();

    private volatile uint localEntityId;
    private volatile IReadOnlySet<uint> watchedActions = new HashSet<uint>();

    /// <summary>The enemies' actions that make an <see cref="EnemyActionEvent"/>: the fight in progress's.</summary>
    public IReadOnlySet<uint> WatchedActions
    {
        get => watchedActions;
        set => watchedActions = value;
    }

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
        useActionHook?.Dispose();
        actorCastHook?.Dispose();
        actorControlHook?.Dispose();
    }

    /// <summary>
    /// Each framework update: forgets a press whose action left the queue, or stopped being placed, without being used.
    /// </summary>
    public void Frame()
    {
        try {
            var manager = ActionManager.Instance();
            if (manager == null) {
                return;
            }

            if (queuedPress is not null && !manager->ActionQueued) {
                queuedPress = null;
            }

            if (aimPress is not null && manager->AreaTargetingActionId == 0) {
                aimPress = null;
            }
        }
        catch (Exception e) {
            LogOnce(ref loggedPressError, e, "Could not read the action queue");
        }
    }

    private static Hook<T>? TryHook<T>(string name, nint address, T detour)
        where T : Delegate
    {
        try {
            var hook = Service.GameInteropProvider.HookFromAddress(address, detour);
            hook.Enable();
            return hook;
        }
        catch (Exception e) {
            Service.Log.Error(e, $"Could not hook {name}: that part of the tracking is off");
            return null;
        }
    }

    private static void LogOnce(ref bool logged, Exception e, string message)
    {
        if (!logged) {
            Service.Log.Error(e, message);
            logged = true;
        }
    }

    /// <summary>
    /// Called by the game when the player presses an action (or a macro uses one), and when it uses the queued action.
    /// It uses the action at once, puts it in the queue, or starts placing it.
    /// </summary>
    private bool UseActionDetour(
        ActionManager* manager, ActionType actionType, uint actionId, ulong targetId, uint extraParam,
        ActionManager.UseActionMode mode, uint comboRouteId, bool* outOptAreaTargeted)
    {
        var call = new UseCall(clock.Elapsed.TotalSeconds, actionType, actionId, mode);
        var aimingBefore = 0u;
        try {
            if (manager != null) {
                aimingBefore = manager->AreaTargetingActionId;
            }
        }
        catch (Exception e) {
            LogOnce(ref loggedPressError, e, "Could not read the action queue");
        }

        var outer = useCall;
        useCall = call;
        bool result;
        try {
            result = useActionHook!.Original(manager, actionType, actionId, targetId, extraParam, mode, comboRouteId, outOptAreaTargeted);
        }
        finally {
            useCall = outer;
        }

        try {
            if (manager != null && mode != ActionManager.UseActionMode.Queue) {
                NotePress(manager, call.Time, aimingBefore);
            }

            // Not used, queued or being placed: refused (out of range, not ready...).
            if (!result && manager != null && !manager->ActionQueued && manager->AreaTargetingActionId == 0) {
                refusedPress = new Press(clock.Elapsed.TotalSeconds, actionType, actionId);
            }
        }
        catch (Exception e) {
            LogOnce(ref loggedPressError, e, "Could not read the action queue");
        }

        return result;
    }

    /// <summary>After a press: did it put an action in the queue, or start placing one? Kept until it is used.</summary>
    private void NotePress(ActionManager* manager, double time, uint aimingBefore)
    {
        if (manager->ActionQueued) {
            var type = manager->QueuedActionType;
            var id = manager->QueuedActionId;

            // Pressed again while it waits: the first press counts.
            if (queuedPress is not { } held || held.Type != type || held.Id != id || time - held.Time > StalePress) {
                queuedPress = new Press(time, type, id);
            }
        }

        var aiming = manager->AreaTargetingActionId;
        if (aiming != 0 && aiming != aimingBefore) {
            aimPress = new Press(time, manager->AreaTargetingActionType, aiming);
        }
    }

    /// <summary>The press that led to this use: the call it came from, the queue, or placing it.</summary>
    private (double? At, PressKind Kind) PressFor(ActionType type, uint id, double now)
    {
        if (aimPress is { } aim && aim.Type == type && aim.Id == id) {
            aimPress = null;
            if (now - aim.Time <= StalePress * 6) {
                return (aim.Time, PressKind.Placed);
            }
        }

        if (useCall is not { } call) {
            return (null, PressKind.None);
        }

        if (call.Mode != ActionManager.UseActionMode.Queue) {
            return (call.Time, PressKind.Direct);
        }

        // The queue holds one action, so the press that put it there is this one's, by whatever id: the queue may have the
        // button's own (Malefic) and the game use what it stands for (Malefic IV). In the user's logs from 0.1.5.0, which
        // compared the ids, no queued press of such an action was found.
        var queued = queuedPress;
        queuedPress = null;
        return queued is { } held && now - held.Time <= StalePress
            ? (held.Time, PressKind.Queued)
            : (null, PressKind.None);
    }

    /// <summary>The server's message that a cast started, anyone's.</summary>
    private void ActorCastDetour(uint entityId, ActorCastPacket* packet)
    {
        actorCastHook!.Original(entityId, packet);
        try {
            var local = LocalEntityId;
            if (packet != null && local != 0 && entityId == local) {
                Events.Enqueue(new CastConfirmedEvent(
                    clock.Elapsed.TotalSeconds, packet->ActionId, packet->SpellId, packet->ActionType, packet->CastTime,
                    packet->TargetEntityId));
            }
        }
        catch (Exception e) {
            LogOnce(ref loggedServerError, e, "Could not read a cast from the server");
        }
    }

    /// <summary>The server's ActorControl messages (many kinds, anyone's): only refusals and cancelled casts are read.</summary>
    private void ActorControlDetour(
        uint entityId, uint category, uint arg1, uint arg2, uint arg3, uint arg4, uint arg5, uint arg6, uint arg7,
        uint arg8, ulong targetId, byte isRecorded)
    {
        actorControlHook!.Original(entityId, category, arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8, targetId, isRecorded);
        var refusalOrCancel = category is ActionRejected or CancelCast;
        if (!refusalOrCancel && !traceServer) {
            return;
        }

        try {
            var local = LocalEntityId;
            if (local == 0 || entityId != local) {
                return;
            }

            var time = clock.Elapsed.TotalSeconds;
            uint[] args = [arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8];
            Events.Enqueue(category switch
            {
                ActionRejected => new RejectedEvent(time, arg3, (ushort)arg6, args),
                CancelCast => new CastCancelledByServerEvent(time, arg3, args),
                _ => new ServerMessageEvent(time, category, args),
            });
        }
        catch (Exception e) {
            LogOnce(ref loggedServerError, e, "Could not read a message from the server");
        }
    }

    /// <summary>A <c>UseAction</c> call: when it began, what it asked for, and why.</summary>
    private readonly record struct UseCall(double Time, ActionType Type, uint Id, ActionManager.UseActionMode Mode);

    /// <summary>A press whose action is used later (from the queue, or placed).</summary>
    private readonly record struct Press(double Time, ActionType Type, uint Id);

    /// <summary>Called by the game for every action the player executes, queued ones included.</summary>
    private bool UseActionLocationDetour(
        ActionManager* manager, ActionType actionType, uint actionId, ulong targetId, Vector3* location, uint extraParam, byte a7)
    {
        var result = useActionLocationHook.Original(manager, actionType, actionId, targetId, location, extraParam, a7);
        try {
            if (result && manager != null) {
                Record(manager, actionType, actionId, targetId);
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

    private void Record(ActionManager* manager, ActionType actionType, uint actionId, ulong targetId)
    {
        var time = clock.Elapsed.TotalSeconds;
        var (pressedAt, press) = PressFor(actionType, actionId, time);
        var cooldowns = manager->Cooldowns;
        var gcd = cooldowns.Length > GcdRecastGroup ? cooldowns[GcdRecastGroup] : default;

        // A cast just started for this action: its cast fields name it and have barely moved.
        var castId = manager->CastActionId;
        var castElapsed = manager->CastTimeElapsed;
        var castTotal = manager->CastTimeTotal;
        var startedCast = (castId == actionId || manager->CastSpellId == actionId) && castTotal > 0 && castElapsed < 0.1f;

        Events.Enqueue(new ActionUsedEvent(
            time, (byte)actionType, actionId, manager->LastUsedActionSequence, gcd.IsActive, gcd.Elapsed, gcd.Total,
            startedCast ? castTotal : 0, castId, castElapsed, castTotal, TimingStatuses(), pressedAt, press, targetId));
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

    /// <summary>
    /// Called by the game for every action effect it receives, anyone's: the player's own are answers to their
    /// requests, and anyone else's may knock the player back, draw them in or interrupt them, be an enemy's look-away
    /// going off, or an action the fight waits for. Every player's attacks show whether the enemies take damage.
    /// </summary>
    private void ReceiveDetour(
        uint casterEntityId, Character* casterPtr, Vector3* targetPos, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targetEntityIds)
    {
        receiveHook.Original(casterEntityId, casterPtr, targetPos, header, effects, targetEntityIds);
        try {
            var local = LocalEntityId;
            if (header == null || local == 0) {
                return;
            }

            var time = clock.Elapsed.TotalSeconds;
            var targeted = effects != null && targetEntityIds != null;
            if (targeted && casterEntityId >> 28 == PlayerIds) {
                NoteHits(time, header->NumTargets, effects, targetEntityIds, casterEntityId == local);
            }

            if (casterEntityId == local) {
                var manager = ActionManager.Instance();
                Events.Enqueue(new AnswerEvent(
                    time, header->SourceSequence, header->ActionId, header->ActionType,
                    header->AnimationLock, manager != null ? manager->AnimationLock : -1));
            }
            else {
                if (targeted && Forcing(header->NumTargets, effects, targetEntityIds, local) is { } forced) {
                    Events.Enqueue(new ForcedEvent(time, header->ActionType, header->ActionId, forced.Type, forced.Cause));
                }

                if (header->ActionType == GameData.KindAction && isLookAway(header->ActionId)) {
                    Events.Enqueue(new LookAwayEvent(time, header->ActionId, casterEntityId));
                }

                if (header->ActionType == GameData.KindAction && watchedActions.Contains(header->ActionId)) {
                    Events.Enqueue(new EnemyActionEvent(time, header->ActionId, casterEntityId));
                }
            }
        }
        catch (Exception e) {
            if (!loggedReceiveError) {
                Service.Log.Error(e, "Could not read an action effect");
                loggedReceiveError = true;
            }
        }
    }

    /// <summary>For each enemy among the action's targets: whether it took damage, where the action is an attack.</summary>
    private void NoteHits(
        double time, byte targets, ActionEffectHandler.TargetEffects* effects, GameObjectId* targetEntityIds, bool own)
    {
        for (var i = 0; i < targets; i++) {
            var target = targetEntityIds[i].ObjectId;
            if (target >> 28 != NpcIds) {
                continue;
            }

            bool? hurt = null;
            foreach (var effect in effects[i].Effects) {
                if (EffectTypes.Hurt(effect.Type, effect.Value, effect.Param3, effect.Param4) is { } did) {
                    hurt = did || hurt == true;
                }
            }

            if (hurt is { } known) {
                Events.Enqueue(new HitEvent(time, target, known, own));
            }
        }
    }

    /// <summary>A knockback, draw-in or interrupt among the effects on the player, if there is one.</summary>
    private static (byte Type, CancelCause Cause)? Forcing(
        byte targets, ActionEffectHandler.TargetEffects* effects, GameObjectId* targetEntityIds, uint player)
    {
        for (var i = 0; i < targets; i++) {
            if (targetEntityIds[i].ObjectId != player) {
                continue;
            }

            foreach (var effect in effects[i].Effects) {
                if (EffectTypes.Forcing(effect.Type) is { } cause) {
                    return (effect.Type, cause);
                }
            }
        }

        return null;
    }
}
