using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>An enemy's cast in progress, as a scan of the enemies saw it (times on the plugin's clock).</summary>
public readonly record struct SeenCast(uint Caster, uint Action, double Start, double End);

/// <summary>A phase starting.</summary>
/// <param name="Time">When (on the plugin's clock).</param>
/// <param name="WithPull">The pull started in it: there was no earlier phase.</param>
public readonly record struct PhaseStart(double Time, FightPhase Phase, bool WithPull);

/// <summary>
/// Where a known fight is (<see cref="Fight"/>), followed from what its enemies do: its phase, and the mechanics during
/// which the player can't act. A phase gives way to a later one, so one that is skipped, or cut short because the boss
/// died sooner, changes nothing; only a fight that sends the group back returns to one (<see cref="FightPhase.Again"/>).
/// </summary>
/// <param name="start">When the fight started (on the plugin's clock).</param>
public sealed class FightState(Fight fight, double start)
{
    /// <summary>
    /// A later phase seen this soon after the pull is where the pull started (seconds): Dragonsong's Reprise has a checkpoint
    /// after its first phase.
    /// </summary>
    public const double PullSeconds = 5.0;

    /// <summary>A cast gone from the scans this long before its end stopped: it won't go off (seconds).</summary>
    private const double StoppedSlack = 0.3;

    private readonly HashSet<uint> pointless = [.. fight.Pointless];

    /// <summary>The stop mechanic whose cast was seen, and when it ends.</summary>
    private (StopMechanic Mechanic, SeenCast Cast)? stop;

    /// <summary>When the stop mechanic went off, once it has.</summary>
    private double? stopOver;

    public Fight Fight { get; } = fight;

    public FightPhase Phase { get; private set; } = fight.Phases[0];

    /// <summary>There is no point in attacking this enemy (BNpcBase row).</summary>
    public bool IsPointless(uint enemy) => pointless.Contains(enemy);

    /// <summary>This debuff kills quickly unless it is cleansed (Status row).</summary>
    public bool MustCleanse(uint status) => Fight.MustCleanse.Contains(status);

    /// <summary>A scan of the enemies: their casts in progress, and the ones there to fight (BNpcBase rows).</summary>
    /// <returns>The phase it starts; null when it starts none.</returns>
    public PhaseStart? Scanned(double time, IReadOnlyList<SeenCast> casts, IReadOnlyCollection<uint> enemies)
    {
        PhaseStart? started = null;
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
    /// <returns>The phase it starts; null when it starts none.</returns>
    public PhaseStart? WentOff(double time, uint action)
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

    private PhaseStart? Follow(Cue cue, double time)
    {
        var next = Fight.Phases.LastOrDefault(p => p.Number > Phase.Number && Array.IndexOf(p.Starts, cue) >= 0)
            ?? Fight.Phases.FirstOrDefault(p => p.Number < Phase.Number && p.Again.Contains(cue));
        if (next is null) {
            return null;
        }

        var withPull = Phase == Fight.Phases[0] && time < start + PullSeconds;
        Phase = next;
        return new PhaseStart(withPull ? start : time, next, withPull);
    }

    private bool SameAsStop(SeenCast cast) =>
        stop is { } current && cast.Caster == current.Cast.Caster && cast.Action == current.Cast.Action
        && Math.Abs(cast.Start - current.Cast.Start) < StoppedSlack;
}
