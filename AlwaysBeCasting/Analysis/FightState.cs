using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>An enemy's cast in progress, as a scan of the enemies saw it (times on the plugin's clock).</summary>
public readonly record struct SeenCast(uint Caster, uint Action, double Start, double End);

/// <summary>
/// Where a known fight is (<see cref="Fight"/>), followed from what its enemies do: its phase, and the mechanics during
/// which the player can't act. A phase only ever gives way to a later one, so one that is skipped, or cut short because
/// the boss died sooner, changes nothing.
/// </summary>
public sealed class FightState(Fight fight)
{
    /// <summary>A cast gone from the scans this long before its end stopped: it won't go off (seconds).</summary>
    private const double StoppedSlack = 0.3;

    private readonly HashSet<uint> pointless = [.. fight.Pointless];

    /// <summary>The stop mechanic whose cast was seen, and when it ends.</summary>
    private (StopMechanic Mechanic, SeenCast Cast)? stop;

    /// <summary>When the stop mechanic went off, once it has.</summary>
    private double? stopOver;

    public Fight Fight { get; } = fight;

    public FightPhase Phase { get; private set; } = fight.Phases[0];

    /// <summary>Attacking this enemy does nothing (BNpcBase row).</summary>
    public bool IsPointless(uint enemy) => pointless.Contains(enemy);

    /// <summary>A scan of the enemies: their casts in progress, and the ones there to fight (BNpcBase rows).</summary>
    /// <returns>The phase it starts, with when; null when it starts none.</returns>
    public (double Time, FightPhase Phase)? Scanned(double time, IReadOnlyList<SeenCast> casts, IReadOnlyCollection<uint> enemies)
    {
        (double, FightPhase)? started = null;
        foreach (var cast in casts) {
            started = Follow(Cue.CastStarts(cast.Action), cast.Start) ?? started;
            if (Fight.Stops.FirstOrDefault(s => s.Cast == cast.Action) is { } mechanic && !SameAsStop(cast)) {
                stop = (mechanic, cast);
                stopOver = null;
            }
        }

        // The boss gave the cast up, or is gone: there is nothing to stop for.
        if (stop is { } current && time < current.Cast.End - StoppedSlack && !casts.Any(SameAsStop)) {
            stop = null;
        }

        foreach (var enemy in enemies) {
            started = Follow(Cue.Appears(enemy), time) ?? started;
        }

        return started;
    }

    /// <summary>An enemy's action went off (one of the fight's <see cref="Fight.WatchedActions"/>).</summary>
    /// <returns>The phase it starts, with when; null when it starts none.</returns>
    public (double Time, FightPhase Phase)? WentOff(double time, uint action)
    {
        if (stop is { } current && time >= current.Cast.End - StoppedSlack && Array.IndexOf(current.Mechanic.Resolves, action) >= 0) {
            stopOver ??= time;
        }

        return Follow(Cue.GoesOff(action), time);
    }

    /// <summary>The mechanic for which the player must not act now, if there is one.</summary>
    public StopMechanic? MustStop(double time) =>
        stop is { } current && time >= current.Cast.End - StopMechanic.Before
        && time < (stopOver ?? current.Cast.End + StopMechanic.After)
            ? current.Mechanic
            : null;

    private (double Time, FightPhase Phase)? Follow(Cue cue, double time)
    {
        if (Fight.Phases.LastOrDefault(p => p.Number > Phase.Number && Array.IndexOf(p.Starts, cue) >= 0) is not { } next) {
            return null;
        }

        Phase = next;
        return (time, next);
    }

    private bool SameAsStop(SeenCast cast) =>
        stop is { } current && cast.Caster == current.Cast.Caster && cast.Action == current.Cast.Action
        && Math.Abs(cast.Start - current.Cast.Start) < StoppedSlack;
}
