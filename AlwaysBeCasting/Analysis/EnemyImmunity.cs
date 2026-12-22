using System;
using System.Collections.Generic;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Which enemies nothing can hurt now, in any fight (the user: attacking them "is irrelevant"): with nothing else to
/// attack, the player has no GCD to be late with. An enemy is immune while it has a status that says so
/// (<see cref="StatusRules.MakesImmune"/>), or while the hits it takes do nothing: some fights make a boss immune with no
/// status to show for it.
/// </summary>
public sealed class EnemyImmunity
{
    /// <summary>
    /// Hits that do nothing count this long after the last one that did damage (seconds): hits land a little after each
    /// other, and one alone may miss its mark for its own reasons.
    /// </summary>
    public const double SettleSeconds = 1.0;

    private readonly Dictionary<uint, Marks> enemies = [];

    /// <summary>A player's attack landed on an enemy, and hurt it or did nothing (<see cref="EffectTypes.Hurt"/>).</summary>
    public void Hit(double time, uint enemy, bool hurt)
    {
        var marks = For(enemy);
        if (hurt) {
            marks.HurtAt = Math.Max(marks.HurtAt, time);
        }
        else {
            marks.NothingAt = Math.Max(marks.NothingAt, time);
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
            return false;
        }

        return marks.NothingAt > marks.HurtAt + SettleSeconds;
    }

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

        /// <summary>It had an immunity status at the last scan.</summary>
        public bool HadStatus { get; set; }
    }
}
