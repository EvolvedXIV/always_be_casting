#if TESTING
using System.Collections.Generic;
using System.Globalization;

namespace AlwaysBeCasting.Game;

/// <summary>The last events the plugin saw, for the testing builds' debug window.</summary>
internal sealed class DebugLog
{
    private const int Capacity = 200;

    private readonly object gate = new();
    private readonly LinkedList<string> lines = new();
    private readonly Dictionary<ushort, double> used = [];

    /// <summary>The last action used, for the server's messages that name no sequence.</summary>
    private double lastUse;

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

    public void Add(GameEvent e)
    {
        switch (e) {
            case ActionUsedEvent u:
                used[u.Sequence] = u.Time;
                lastUse = u.Time;
                var press = u.PressedAt is { } pressedAt
                    ? string.Create(CultureInfo.InvariantCulture, $" | pressed {(u.Time - pressedAt) * 1000:0} ms before ({u.Press})")
                    : " | press not seen";
                Add(u.Time, string.Create(CultureInfo.InvariantCulture,
                    $"USE type {u.Kind} id {u.Id} seq {u.Sequence}{press} | GCD {(u.GcdActive ? "on" : "off")} {u.GcdElapsed:0.000}/{u.GcdTotal:0.000} | cast {u.CastTime:0.000} (id {u.CastActionId} {u.CastElapsed:0.000}/{u.CastTotal:0.000}){(u.Buffs.Length > 0 ? " | statuses " + string.Join(",", u.Buffs) : "")}"));
                break;
            case AnswerEvent a:
                var response = used.TryGetValue(a.Sequence, out var at) ? $"{(a.Time - at) * 1000:0} ms after use" : "use not seen";
                Add(a.Time, string.Create(CultureInfo.InvariantCulture,
                    $"ANSWER seq {a.Sequence} type {a.ActionType} id {a.ActionId} lock {a.AnimationLock:0.000}, game's lock after {a.LockAfter:0.000} | {response}"));
                break;
            case CastConfirmedEvent c:
                Add(c.Time, string.Create(CultureInfo.InvariantCulture,
                    $"CAST STARTED (server) id {c.ActionId} spell {c.SpellId} type {c.ActionType} cast {c.CastTime:0.000} | {(c.Time - lastUse) * 1000:0} ms after the last use"));
                break;
            case RejectedEvent r:
                Add(r.Time, string.Create(CultureInfo.InvariantCulture,
                    $"REFUSED (server) id {r.ActionId} seq {r.Sequence} | args {string.Join(",", r.Args)}"));
                break;
            case CastCancelledByServerEvent x:
                Add(x.Time, string.Create(CultureInfo.InvariantCulture,
                    $"CAST CANCELLED (server) id {x.ActionId} | args {string.Join(",", x.Args)}"));
                break;
            case LogMessageEvent m:
                Add(m.Time, $"LOG MESSAGE {m.MessageId}");
                break;
        }
    }
}
#endif
