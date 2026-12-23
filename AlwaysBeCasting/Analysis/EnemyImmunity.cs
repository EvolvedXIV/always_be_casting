using System;
using System.Collections.Generic;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Which enemies can't be hurt now, in any fight (the user: attacking them "is irrelevant"): with nothing else to attack,
/// the player has no GCD to be late with. Nothing hurts an enemy while it has a status that says so
/// (<see cref="StatusRules.MakesImmune"/>), while it is kept alive at 1 HP (<see cref="HasNothingToLose"/>), or while the hits
/// it takes do nothing: some fights make a boss immune with no status to show for it. And some enemies only some of the
/// players can hurt (a duel, a pack to each group): the rest's own hits do nothing.
/// </summary>
public sealed class EnemyImmunity
{
    /// <summary>
    /// Hits that do nothing count this long after the last one that did damage (seconds): hits land a little after each
    /// other, and one alone may miss its mark for its own reasons.
    /// </summary>
    public const double SettleSeconds = 1.0;

    /// <summary>
    /// How many of the player's own hits in a row must do nothing, while others hurt the enemy, before it counts as one they
    /// can't hurt.
    /// </summary>
    public const int OwnHits = 2;

    private readonly Dictionary<uint, Marks> enemies = [];

    /// <summary>A player's attack landed on an enemy, and hurt it or did nothing (<see cref="EffectTypes.Hurt"/>).</summary>
    /// <param name="own">The attack was the player's own, not someone else's.</param>
    public void Hit(double time, uint enemy, bool hurt, bool own = false)
    {
        var marks = For(enemy);
        if (hurt) {
            if (marks.OthersNothingAt > marks.HurtAt + SettleSeconds) {
                // Nobody could hurt it until now: the player's hits did nothing as everyone's did.
                marks.OwnNothing = 0;
            }

            marks.HurtAt = Math.Max(marks.HurtAt, time);
            if (own) {
                marks.OwnHurtAt = Math.Max(marks.OwnHurtAt, time);
                marks.OwnNothing = 0;
            }
        }
        else {
            marks.NothingAt = Math.Max(marks.NothingAt, time);
            if (own) {
                marks.OwnNothing++;
                marks.OwnNothingAt = Math.Max(marks.OwnNothingAt, time);
            }
            else {
                marks.OthersNothingAt = Math.Max(marks.OthersNothingAt, time);
            }
        }
    }

    /// <summary>Whether nothing can hurt the enemy, as the last scan saw it.</summary>
    /// <param name="immuneStatus">It has a status that makes it immune.</param>
    public bool IsImmune(uint enemy, bool immuneStatus)
    {
        if (immuneStatus) {
            For(enemy).HadStatus = true;
            return true;
        }

        if (!enemies.TryGetValue(enemy, out var marks)) {
            return false;
        }

        if (marks.HadStatus) {
            // The status just ended: what the hits did while it had it says nothing about now.
            marks.HadStatus = false;
            marks.NothingAt = double.NegativeInfinity;
            marks.OwnNothing = 0;
            return false;
        }

        return marks.NothingAt > marks.HurtAt + SettleSeconds;
    }

    /// <summary>
    /// The enemy is at its last HP and still there: the fight keeps it alive until its next phase (Nael deus Darnus in The
    /// Unending Coil, the first bosses of several savage raids), so no hit can take anything more from it.
    /// </summary>
    public static bool HasNothingToLose(uint hp, uint maxHp) => hp <= 1 && maxHp > 1;

    /// <summary>
    /// Whether the player can't hurt the enemy, though others may: their own last hits on it did nothing. It counts again
    /// once one of them hurts it.
    /// </summary>
    public bool IsImmuneToPlayer(uint enemy) =>
        enemies.TryGetValue(enemy, out var marks) && marks.OwnNothing >= OwnHits
        && marks.OwnNothingAt > marks.OwnHurtAt + SettleSeconds;

    /// <summary>A new fight.</summary>
    public void Clear() => enemies.Clear();

    private Marks For(uint enemy)
    {
        if (!enemies.TryGetValue(enemy, out var marks)) {
            enemies[enemy] = marks = new Marks();
        }

        return marks;
    }

    private sealed class Marks
    {
        /// <summary>The last hit that did damage.</summary>
        public double HurtAt { get; set; } = double.NegativeInfinity;

        /// <summary>The last hit that did nothing.</summary>
        public double NothingAt { get; set; } = double.NegativeInfinity;

        /// <summary>The last hit that did nothing, of anyone but the player.</summary>
        public double OthersNothingAt { get; set; } = double.NegativeInfinity;

        /// <summary>The player's last hit that did damage.</summary>
        public double OwnHurtAt { get; set; } = double.NegativeInfinity;

        /// <summary>The player's last hit that did nothing.</summary>
        public double OwnNothingAt { get; set; } = double.NegativeInfinity;

        /// <summary>The player's hits that did nothing, in a row.</summary>
        public int OwnNothing { get; set; }

        /// <summary>It had an immunity status at the last scan.</summary>
        public bool HadStatus { get; set; }
    }
}
