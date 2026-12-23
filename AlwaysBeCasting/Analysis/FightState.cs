using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>An enemy's cast in progress, as a scan of the enemies saw it (times on the plugin's clock).</summary>
public readonly record struct SeenCast(uint Caster, uint Action, double Start, double End);

/// <summary>An enemy there to fight, as a scan saw it.</summary>
/// <param name="Base">Which enemy it is (BNpcBase row).</param>
/// <param name="Name">What it is called (BNpcName row).</param>
public readonly record struct SeenEnemy(uint Base, uint Name)
{
    /// <summary>It is the one the cue looks for.</summary>
    public bool Shows(Cue cue) => cue.Kind switch
    {
        CueKind.Appears => cue.Id == Base,
        CueKind.Named => cue.Id == Name,
        _ => false,
    };
}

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
/// <param name="casts">The player's role casts (<see cref="Categories.Casts"/>): it can't act when it must be moving.</param>
public sealed class FightState(Fight fight, double start, bool casts)
{
    /// <summary>
    /// A later phase seen this soon after the pull is where the pull started (seconds): Dragonsong's Reprise has a checkpoint
    /// after its first phase.
    /// </summary>
    public const double PullSeconds = 5.0;

    /// <summary>A cast gone from the scans this long before its end stopped: it won't go off (seconds).</summary>
    private const double StoppedSlack = 0.3;

    /// <summary>
    /// The same action starts the next phase (<see cref="FightPhase.AfterPrevious"/>) only this long after the last one
    /// started (seconds): until then it may be the one that started that.
    /// </summary>
    private const double RepeatSeconds = 5.0;

    private readonly HashSet<uint> pointless = [.. fight.Pointless];

    private readonly StopMechanic[] stops = [.. fight.Stops.Where(s => casts || !s.Moving)];

    /// <summary>When the last phase was seen to start: none was yet.</summary>
    private double phaseAt = double.NegativeInfinity;

    /// <summary>The enemies whose return starts the next phase (<see cref="FightPhase.AfterPrevious"/>) and who have left.</summary>
    private readonly HashSet<Cue> gone = [];

    /// <summary>The stop mechanic whose cast was seen, and when it ends.</summary>
    private (StopMechanic Mechanic, SeenCast Cast)? stop;

    /// <summary>When the stop mechanic went off, once it has.</summary>
    private double? stopOver;

    public Fight Fight { get; } = fight;

    /// <summary>
    /// Null in a fight with no phases, or before the first one's boss is there (<see cref="FightPhase.Starts"/>).
    /// </summary>
    public FightPhase? Phase { get; private set; } = fight.Phases is [{ Starts.Length: 0 } first, ..] ? first : null;

    /// <summary>There is no point in attacking this enemy (BNpcBase row).</summary>
    public bool IsPointless(uint enemy) => pointless.Contains(enemy);

    /// <summary>The group must not kill this enemy yet, and little of it is left (<see cref="Fight.KeepAlive"/>).</summary>
    /// <param name="enemy">BNpcBase row.</param>
    /// <param name="hpShare">The share of its HP it has left.</param>
    /// <param name="hasStatus">Whether the enemy has a status.</param>
    /// <param name="playersHave">Whether any player has a status.</param>
    public bool MustLive(uint enemy, double hpShare, Func<uint, bool> hasStatus, Func<uint, bool> playersHave) =>
        Fight.KeepAlive.Any(k => k.Enemy == enemy && hpShare < k.Below
            && (k.Until is { } until ? !hasStatus(until) : k.While.Any(playersHave)));

    /// <summary>This debuff kills quickly unless it is cleansed (Status row).</summary>
    public bool MustCleanse(uint status) => Fight.MustCleanse.Contains(status);

    /// <summary>A scan of the enemies: their casts in progress, and the ones there to fight.</summary>
    /// <returns>The phase it starts; null when it starts none.</returns>
    public PhaseStart? Scanned(double time, IReadOnlyList<SeenCast> casts, IReadOnlyCollection<SeenEnemy> enemies)
    {
        PhaseStart? started = null;
        foreach (var cast in casts) {
            started = Follow(Cue.CastStarts(cast.Action), cast.Start) ?? started;
            if (Array.Find(stops, s => s.Cast == cast.Action) is { } mechanic && !SameAsStop(cast)) {
                stop = (mechanic, cast);
                stopOver = null;
            }
        }

        // The boss gave the cast up, or is gone: there is nothing to stop for.
        if (stop is { } current && time < current.Cast.End - StoppedSlack && !casts.Any(SameAsStop)) {
            stop = null;
        }

        foreach (var enemy in enemies) {
            started = Follow(Cue.Appears(enemy.Base), time) ?? Follow(Cue.Named(enemy.Name), time) ?? started;
        }

        return ComesBack(time, enemies) ?? started;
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

    /// <summary>The mechanic for which the player must not act now, or can't as they must be moving, if there is one.</summary>
    public StopMechanic? MustStop(double time) =>
        stop is { } current && time >= current.Cast.End - StopMechanic.Before
        && time < (stopOver ?? current.Cast.End + StopMechanic.After)
            ? current.Mechanic
            : null;

    private PhaseStart? Follow(Cue cue, double time)
    {
        var reached = Phase?.Number ?? 0;
        var next = Fight.Phases.LastOrDefault(p => p.Number > reached && Array.IndexOf(p.Starts, cue) >= 0);
        if (next is null && !cue.IsPresence && time > phaseAt + RepeatSeconds && Next is { } following && following.AfterPrevious.Contains(cue)) {
            next = following;
        }

        next ??= Fight.Phases.FirstOrDefault(p => p.Number < reached && p.Again.Contains(cue));
        return next is null ? null : Start(next, time);
    }

    /// <summary>The boss who left when this phase started, or during it, is back: the next one starts.</summary>
    private PhaseStart? ComesBack(double time, IReadOnlyCollection<SeenEnemy> enemies)
    {
        if (Next is not { } next) {
            return null;
        }

        foreach (var cue in next.AfterPrevious.Where(c => c.IsPresence)) {
            if (!enemies.Any(e => e.Shows(cue))) {
                gone.Add(cue);
            }
            else if (gone.Contains(cue)) {
                return Start(next, time);
            }
        }

        return null;
    }

    /// <summary>The phase after this one.</summary>
    private FightPhase? Next => Phase is { } phase ? Fight.Phases.FirstOrDefault(p => p.Number == phase.Number + 1) : null;

    private PhaseStart Start(FightPhase next, double time)
    {
        var withPull = next.OwnPull || ((Phase is null || Phase == Fight.Phases[0]) && time < start + PullSeconds);
        Phase = next;
        phaseAt = time;
        gone.Clear();
        return new PhaseStart(withPull ? start : time, next, withPull);
    }

    private bool SameAsStop(SeenCast cast) =>
        stop is { } current && cast.Caster == current.Cast.Caster && cast.Action == current.Cast.Action
        && Math.Abs(cast.Start - current.Cast.Start) < StoppedSlack;
}
