using System;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Overlay;

/// <summary>
/// The late GCD the overlay shows, the last one that was the player's doing (<see cref="GapRecord.LateByPlayer"/>), and when
/// it came up, for its number's animation (<see cref="HitPop"/>).
/// </summary>
public sealed class LateGcdWatch
{
    private DateTime fight;

    /// <summary>
    /// When the GCD that ended the shown gap was used, in the fight: the gap's own time stays the same when a cancelled cast
    /// reopens it.
    /// </summary>
    private double? shownEnd;

    /// <summary>The late GCD to show, or null when the fight has none yet.</summary>
    public GapRecord? Gap { get; private set; }

    /// <summary>
    /// When it came up, on the caller's clock (seconds). Null for one that was there before: the first look at a fight that
    /// has some already, or a newer one withdrawn since (its cast was cancelled). It doesn't pop in again.
    /// </summary>
    public double? Since { get; private set; }

    /// <summary>How long it has been up (seconds); as if forever for one that was there before.</summary>
    public double Age(double now) => Since is { } since ? Math.Max(0, now - since) : double.PositiveInfinity;

    /// <summary>Looks at a fight again, told apart by when it started.</summary>
    /// <param name="now">The time, on a clock that only goes forward (seconds).</param>
    public void Update(DateTime started, IReadOnlyList<GapRecord> gaps, double margin, double now)
    {
        var sameFight = started == fight;
        fight = started;
        Gap = gaps.LastOrDefault(g => g.LateByPlayer(margin));
        double? end = Gap is null ? null : Gap.Time + Gap.Between;
        if (Same(end, shownEnd)) {
            return;
        }

        // A fight seen from its start has none at first, so its first late GCD pops in too.
        var isNew = end is not null && sameFight && (shownEnd is null || end > shownEnd);
        Since = isNew ? now : null;
        shownEnd = end;
    }

    private static bool Same(double? a, double? b) =>
        a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 1e-6;
}
