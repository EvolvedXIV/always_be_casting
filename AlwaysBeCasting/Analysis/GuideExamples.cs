namespace AlwaysBeCasting.Analysis;

/// <summary>
/// The guide's two example rows (a Paladin, at a 50 ms margin): one late only because of lag, one late because a weave
/// came too late to fit. The guide's words quote their numbers, and the tests check them against the rules, so a change
/// to the rules that makes the guide wrong fails a test.
/// </summary>
public static class GuideExamples
{
    /// <summary>The margin the examples are read at.</summary>
    public const double Margin = 0.05;

    private const byte KindAction = 1;

    /// <summary>
    /// Late only because of lag: Riot Blade, then Fight or Flight and Requiescat each right away, but Fight or Flight's
    /// answer took 370 ms and Requiescat's 220 ms, so the lock ran 50 ms past the GCD ready. Royal Authority came 70 ms
    /// late, 50 ms of it lag.
    /// </summary>
    public static GapRecord LagOnly() => new()
    {
        Time = 30.10,
        Between = 2.57,
        Expected = 2.5,
        Delay = 0.07,
        Clipping = 0.05,
        LagFrom = 31.83,
        Actions =
        [
            Use(15, gcd: true, time: 30.10, answer: 0.12),
            Use(20, gcd: false, time: 30.84, answer: 0.37),
            Use(7383, gcd: false, time: 31.83, answer: 0.22),
            Use(3539, gcd: true, time: 32.67, answer: 0.11),
        ],
    };

    /// <summary>
    /// The player's: Fast Blade, Circle of Scorn right away, then Spirits Within 520 ms after Circle of Scorn let them
    /// act, too late for its lock and the usual lag to end before the GCD ready. Riot Blade came 190 ms late, 120 ms of
    /// it lag (Spirits Within's answer).
    /// </summary>
    public static GapRecord Slow() => new()
    {
        Time = 65.30,
        Between = 2.69,
        Expected = 2.5,
        Delay = 0.19,
        Clipping = 0.17,
        LagFrom = 67.25,
        Actions =
        [
            Use(9, gcd: true, time: 65.30, answer: 0.10),
            Use(23, gcd: false, time: 66.02, answer: 0.11),
            Use(29, gcd: false, time: 67.25, answer: 0.12),
            Use(15, gcd: true, time: 67.99, answer: 0.10),
        ],
    };

    /// <summary>An instant action used at <paramref name="time"/>, answered <paramref name="answer"/> later with the usual lock.</summary>
    private static ActionRecord Use(uint id, bool gcd, double time, double answer) => new()
    {
        Kind = KindAction,
        Id = id,
        Gcd = gcd,
        Time = time,
        Recast = gcd ? 2.5 : null,
        Lock = ActionRecord.DefaultLock,
        Response = answer,
        AnsweredAt = time + answer,
        LockedUntil = time + answer + ActionRecord.DefaultLock,
    };
}
