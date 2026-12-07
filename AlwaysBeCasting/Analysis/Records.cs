using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace AlwaysBeCasting.Analysis;

/// <summary>How many oGCDs were used between two GCDs. Saved by number: add new values at the end.</summary>
public enum WeaveCategory : byte
{
    Pure = 0,
    Single = 1,
    Double = 2,
    Triple = 3,
    /// <summary>Four or more.</summary>
    Quad = 4,
}

/// <summary>A choice of weave categories (the overlay's counters, the report's filter). Saved by number.</summary>
[Flags]
public enum CategorySet
{
    None = 0,
    Pure = 1 << WeaveCategory.Pure,
    Single = 1 << WeaveCategory.Single,
    Double = 1 << WeaveCategory.Double,
    Triple = 1 << WeaveCategory.Triple,
    Quad = 1 << WeaveCategory.Quad,
    All = Pure | Single | Double | Triple | Quad,
}

/// <summary>The player's role, which picks the margin a late GCD must exceed to count. Saved by number.</summary>
public enum Role : byte
{
    Unknown = 0,
    Tank = 1,
    Melee = 2,
    PhysicalRanged = 3,
    MagicalRanged = 4,
    Healer = 5,
}

public static class Categories
{
    public static readonly WeaveCategory[] All =
        [WeaveCategory.Pure, WeaveCategory.Single, WeaveCategory.Double, WeaveCategory.Triple, WeaveCategory.Quad];

    public static WeaveCategory FromWeaves(int weaves) => (WeaveCategory)Math.Clamp(weaves, 0, 4);

    public static bool Contains(this CategorySet set, WeaveCategory category) => (set & ToSet(category)) != 0;

    public static CategorySet ToSet(WeaveCategory category) => (CategorySet)(1 << (int)category);

    public static string Name(WeaveCategory category) => category switch
    {
        WeaveCategory.Pure => "Pure",
        WeaveCategory.Single => "Single weave",
        WeaveCategory.Double => "Double weave",
        WeaveCategory.Triple => "Triple weave",
        _ => "Quad weave",
    };

    public static string ShortName(WeaveCategory category) => category switch
    {
        WeaveCategory.Pure => "Pure",
        WeaveCategory.Single => "Single",
        WeaveCategory.Double => "Double",
        WeaveCategory.Triple => "Triple",
        _ => "Quad",
    };

    /// <summary>
    /// The role for a ClassJob row: <c>Role</c> 1 tank, 2 melee, 3 ranged, 4 healer; ranged jobs are magical when
    /// their <c>PrimaryStat</c> is intelligence (4), physical otherwise (2, dexterity). Checked against the game data.
    /// </summary>
    public static Role RoleFor(byte classJobRole, byte primaryStat) => classJobRole switch
    {
        1 => Role.Tank,
        2 => Role.Melee,
        3 => primaryStat == 4 ? Role.MagicalRanged : Role.PhysicalRanged,
        4 => Role.Healer,
        _ => Role.Unknown,
    };

    public static string Name(Role role) => role switch
    {
        Role.Tank => "Tank",
        Role.Melee => "Melee",
        Role.PhysicalRanged => "Physical ranged",
        Role.MagicalRanged => "Magical ranged",
        Role.Healer => "Healer",
        _ => "Other",
    };
}

/// <summary>One action the player used, as kept in a gap.</summary>
public sealed class ActionRecord
{
    /// <summary>The game's action type (1 action, 2 item, 5 general action).</summary>
    public byte Kind { get; set; }

    public uint Id { get; set; }

    public bool Gcd { get; set; }

    /// <summary>A cast that was cancelled (the game gave the GCD back). Shown, but not a GCD of the chain.</summary>
    public bool Cancelled { get; set; }

    /// <summary>Seconds from the fight's start; negative before the pull.</summary>
    public double Time { get; set; }

    /// <summary>Cast time in seconds, 0 for an instant action.</summary>
    public double CastTime { get; set; }

    /// <summary>How long the server took to answer (seconds), once it has.</summary>
    public double? Response { get; set; }

    /// <summary>When the action started waiting on the server: its use, or the end of its cast.</summary>
    [JsonIgnore]
    public double WaitStart => Time + CastTime;

    public ActionRecord Clone() => (ActionRecord)MemberwiseClone();
}

/// <summary>A message the game showed when it refused an action for range or line of sight.</summary>
public sealed class RangeFlag
{
    /// <summary>Seconds from the fight's start.</summary>
    public double Time { get; set; }

    /// <summary>The LogMessage row.</summary>
    public uint MessageId { get; set; }
}

/// <summary>
/// The time between two GCDs. <see cref="Delay"/> is XIVAnalysis's "GCD Delay": the time between them, less the
/// leading GCD's recast (or cast and caster tax) and less time the player couldn't act.
/// </summary>
public sealed class GapRecord
{
    /// <summary>The leading GCD's time, in seconds from the fight's start.</summary>
    public double Time { get; set; }

    /// <summary>Seconds between the two GCDs.</summary>
    public double Between { get; set; }

    /// <summary>The least time the leading GCD needed: its recast, or its cast time plus caster tax.</summary>
    public double Expected { get; set; }

    /// <summary>Time the player couldn't act after the GCD was ready, left out of the delay.</summary>
    public double Downtime { get; set; }

    /// <summary>How late the trailing GCD was.</summary>
    public double Delay { get; set; }

    /// <summary>The part of the delay spent in an animation lock.</summary>
    public double Clipping { get; set; }

    /// <summary>
    /// Seconds from the fight's start: the last moment before the GCD was ready that the player was free to act.
    /// Actions that started waiting on the server from then on could have caused the clipping.
    /// </summary>
    public double LagFrom { get; set; }

    /// <summary>The leading GCD, what came between (oGCDs, cancelled casts), and the trailing GCD.</summary>
    public List<ActionRecord> Actions { get; set; } = [];

    public List<RangeFlag> RangeFlags { get; set; } = [];

    [JsonIgnore]
    public int Weaves => Actions.Count < 2 ? 0 : Actions.Skip(1).Take(Actions.Count - 2).Count(a => !a.Gcd);

    [JsonIgnore]
    public WeaveCategory Category => Categories.FromWeaves(Weaves);

    [JsonIgnore]
    public bool HasCancelledCast => Actions.Any(a => a.Cancelled);

    /// <summary>The part of the clipping that the server's answers explain.</summary>
    [JsonIgnore]
    public double Lag
    {
        get {
            if (Clipping <= 0 || Actions.Count < 2) {
                return 0;
            }

            var waited = 0.0;
            for (var i = 0; i < Actions.Count - 1; i++) {
                var action = Actions[i];
                if (!action.Cancelled && action.Response is { } response && action.WaitStart >= LagFrom - 1e-9) {
                    waited += response;
                }
            }

            return Math.Min(Clipping, waited);
        }
    }

    /// <summary>The time lost: the delay without the lag.</summary>
    [JsonIgnore]
    public double Lost => Math.Max(0, Delay - Lag);

    public bool IsMiss(double margin) => Lost > margin + 1e-9;

    /// <summary>Whether the report lists this gap: a miss, or one with an out-of-range flag.</summary>
    public bool IsListed(double margin) => IsMiss(margin) || RangeFlags.Count > 0;

    public GapRecord Clone()
    {
        var copy = (GapRecord)MemberwiseClone();
        copy.Actions = Actions.Select(a => a.Clone()).ToList();
        copy.RangeFlags = RangeFlags.Select(f => new RangeFlag { Time = f.Time, MessageId = f.MessageId }).ToList();
        return copy;
    }
}

/// <summary>Misses per weave category: how many, and the time they lost.</summary>
public sealed class CategoryTotals
{
    private readonly int[] counts = new int[5];
    private readonly double[] times = new double[5];

    public int Count(WeaveCategory category) => counts[(int)category];

    public double Time(WeaveCategory category) => times[(int)category];

    public int TotalCount => counts.Sum();

    public double TotalTime => times.Sum();

    public static CategoryTotals Of(IEnumerable<GapRecord> gaps, double margin)
    {
        var totals = new CategoryTotals();
        foreach (var gap in gaps) {
            if (!gap.IsMiss(margin)) {
                continue;
            }

            var index = (int)gap.Category;
            totals.counts[index]++;
            totals.times[index] += gap.Lost;
        }

        return totals;
    }
}

/// <summary>One fight's results, as saved on disk.</summary>
public sealed class FightReport
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;

    /// <summary>Also the file name.</summary>
    public string Id { get; set; } = "";

    public DateTime StartedUtc { get; set; }

    /// <summary>Seconds.</summary>
    public double Duration { get; set; }

    public string Duty { get; set; } = "";

    public uint TerritoryId { get; set; }

    public uint JobId { get; set; }

    public string Job { get; set; } = "";

    public Role Role { get; set; }

    public int GcdCount { get; set; }

    /// <summary>Every gap between two GCDs of the fight.</summary>
    public List<GapRecord> Gaps { get; set; } = [];

    [JsonIgnore]
    public double Clipping => Gaps.Sum(g => g.Clipping);

    [JsonIgnore]
    public double Lag => Gaps.Sum(g => g.Lag);

    [JsonIgnore]
    public double Downtime => Gaps.Sum(g => g.Downtime);

    [JsonIgnore]
    public int RangeFlagCount => Gaps.Sum(g => g.RangeFlags.Count);

    public static string NewId(DateTime startedUtc) =>
        $"{startedUtc:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
}
