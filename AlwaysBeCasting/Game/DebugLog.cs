#if TESTING
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Windows;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AlwaysBeCasting.Game;

/// <summary>
/// Readable text for what the hooks saw, for the testing builds' logs: action and status names, what the actions were used
/// on, and how long after its use each of the server's messages came.
/// </summary>
internal sealed class EventText(GameData data)
{
    /// <summary>The game object id that stands for no target.</summary>
    private const ulong NoTarget = 0xE0000000;

    private readonly Dictionary<ushort, (double Time, string Name)> bySequence = [];
    private (double Time, string Name)? lastUse;

    public string? Describe(GameEvent e)
    {
        var c = CultureInfo.InvariantCulture;
        switch (e) {
            case ActionUsedEvent u:
                var info = data.Action(u.Kind, u.Id);
                bySequence[u.Sequence] = (u.Time, info.Name);
                lastUse = (u.Time, info.Name);
                var press = u.PressedAt is { } pressedAt
                    ? string.Create(c, $"pressed {Ms(u.Time - pressedAt)} before ({u.Press})")
                    : "press not seen";
                var statuses = u.Buffs.Length > 0 ? " | statuses " + string.Join(", ", u.Buffs.Select(id => data.Status(id).Name)) : "";
                return string.Create(c,
                    $"USE {info.Name} ({(info.Gcd ? "GCD" : "oGCD")}, type {u.Kind} id {u.Id}) seq {u.Sequence} | {press} | cast {u.CastTime:0.000}s | GCD recast {(u.GcdActive ? $"{u.GcdElapsed:0.000}/{u.GcdTotal:0.000}" : "off")} | on {Target(u.TargetId)} | MP {Service.ObjectTable.LocalPlayer?.CurrentMp}{statuses}");
            case AnswerEvent a:
                return string.Create(c,
                    $"ANSWER {Name(a.ActionType, a.ActionId)} seq {a.Sequence} | {SinceUse(a.Sequence, a.Time)} | lock {a.AnimationLock:0.000}s, the game's lock after it {a.LockAfter:0.000}s");
            case CastConfirmedEvent cast:
                return string.Create(c,
                    $"CAST STARTED (server) {Name(cast.ActionType, cast.ActionId)}, cast {cast.CastTime:0.000}s | {SinceLastUse(cast.Time)} | on {Target(cast.TargetId)}");
            case RejectedEvent r:
                return string.Create(c,
                    $"REFUSED (server) {Name(GameData.KindAction, r.ActionId)} seq {r.Sequence} | {SinceUse(r.Sequence, r.Time)} | args {string.Join(",", r.Args)}");
            case CastCancelledByServerEvent x:
                var why = x.Cause switch
                {
                    CancelCause.TargetDied => " | its target is dead",
                    CancelCause.TargetLeft => " | its target is gone or can't be targeted",
                    _ => "",
                };
                return string.Create(c,
                    $"CAST CANCELLED (server) {Name(GameData.KindAction, x.ActionId)} | {SinceLastUse(x.Time)} | args {string.Join(",", x.Args)}{why}");
            case ForcedEvent f:
                var what = f.Cause switch
                {
                    CancelCause.Knockback => "KNOCKED BACK",
                    CancelCause.DrawIn => "DRAWN IN",
                    _ => "INTERRUPTED",
                };
                return string.Create(c, $"{what} by {Name(f.ActionType, f.ActionId)} (effect type {f.EffectType})");
            case LookAwayEvent l:
                var caster = Service.ObjectTable.SearchByEntityId(l.CasterId)?.Name.TextValue ?? "not seen";
                return string.Create(c,
                    $"LOOK AWAY went off: {Name(GameData.KindAction, l.ActionId)} (id {l.ActionId}, cast effect {GameData.CastEffect(l.ActionId)}) | {caster} ({l.CasterId:X})");
            case EnemyActionEvent x:
                return $"ENEMY ACTION {Name(GameData.KindAction, x.ActionId)} (id {x.ActionId}) | {x.CasterId:X}";
            case ServerMessageEvent m when m.Category == ActionHooks.ServerCooldown:
                return string.Create(c,
                    $"SERVER COOLDOWN (ActorControl 0x11) group {m.Args[0]}, {Name(GameData.KindAction, m.Args[1])}, {m.Args[2] / 100.0:0.00}s | {SinceLastUse(m.Time)} | args {string.Join(",", m.Args)}");
            case ServerMessageEvent m:
                return string.Create(c, $"SERVER ActorControl 0x{m.Category:X} | {SinceLastUse(m.Time)} | args {string.Join(",", m.Args)}");
            case LogMessageEvent m:
                var about = m.PressId != 0 ? $" | the press of {Name(m.PressType, m.PressId)}" : "";
                var verdict = !RangeMessages.All.Contains(m.MessageId) ? ""
                    : m.Counted ? " | flagged"
                    : " | no refused press with it: not flagged";
                return $"MESSAGE {m.MessageId}: {data.Message(m.MessageId)}{about}{verdict}";
            default:
                return null;
        }
    }

    private string Name(byte type, uint id) => data.Action(type, id).Name;

    /// <summary>What an action was used on: an enemy by its name and entity id, a player never by name.</summary>
    /// <param name="id">A game object id: an entity id, for all that has one.</param>
    private static string Target(ulong id)
    {
        if (id is 0 or NoTarget) {
            return "nothing";
        }

        var target = Service.ObjectTable.SearchById(id);
        return target switch
        {
            null => $"something not there ({id:X})",
            IPlayerCharacter player when player.EntityId == Service.ObjectTable.LocalPlayer?.EntityId => "self",
            IPlayerCharacter player => (player.StatusFlags & StatusFlags.PartyMember) != 0 ? "a party member" : "a player",
            IBattleNpc { BattleNpcKind: BattleNpcSubKind.Pet or BattleNpcSubKind.Buddy } => "a pet or companion",
            _ => $"{target.Name.TextValue} ({id:X})",
        };
    }

    private string SinceUse(ushort sequence, double time) =>
        sequence != 0 && bySequence.TryGetValue(sequence, out var use) ? $"{Ms(time - use.Time)} after its use" : "its use not seen";

    private string SinceLastUse(double time) =>
        lastUse is { } use ? $"{Ms(time - use.Time)} after the last use ({use.Name})" : "no use seen";

    private static string Ms(double seconds) => (seconds * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms";
}

/// <summary>The last events the plugin saw, newest first, for the testing builds' debug window.</summary>
internal sealed class DebugLog
{
    private const int Capacity = 300;

    private readonly object gate = new();
    private readonly LinkedList<string> lines = new();

    public string[] Lines
    {
        get {
            lock (gate) {
                var copy = new string[lines.Count];
                lines.CopyTo(copy, 0);
                return copy;
            }
        }
    }

    public void Add(double time, string text)
    {
        lock (gate) {
            lines.AddFirst(string.Create(CultureInfo.InvariantCulture, $"{time,9:0.000}  {text}"));
            while (lines.Count > Capacity) {
                lines.RemoveLast();
            }
        }
    }
}

/// <summary>One fight's events in order, at their time in the fight, saved with its report (testing builds).</summary>
internal sealed class FightLog(double origin)
{
    private readonly object gate = new();
    private readonly List<string> lines = [];
    private List<string>? copy;

    /// <summary>The lines so far, a copy made again only when lines were added since the last.</summary>
    public List<string> Lines
    {
        get {
            lock (gate) {
                return copy is { } done && done.Count == lines.Count ? done : copy = [.. lines];
            }
        }
    }

    public void Add(double time, string text)
    {
        lock (gate) {
            lines.Add($"{Widgets.ClockMs(time - origin)}  {text}");
        }
    }
}
#endif
