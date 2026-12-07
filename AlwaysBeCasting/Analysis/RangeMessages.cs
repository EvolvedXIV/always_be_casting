using System.Collections.Generic;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Which of the game's range messages (LogMessage rows) mean the game refused the player's action or cancelled their
/// cast, so the report flags it. A message about a press counts only when it came from a press the game refused: the
/// user found "Target out of range." (598) twice in a Red Mage's fight at a dummy they were in range of, with no press
/// refused and no GCD late (likely the auto-attack's message: not yet seen which).
/// </summary>
public static class RangeMessages
{
    /// <summary>"Target not in line of sight." (562), "Target is not in range." (565, 566): the errors for a press.</summary>
    public static readonly HashSet<uint> PressErrors = [562, 565, 566];

    /// <summary>"Target out of range." (597, 598): seen with no press at all.</summary>
    public static readonly HashSet<uint> OutOfRange = [597, 598];

    /// <summary>"Target out of range. Your ... was canceled." (543, 544, 545): a cast cancelled for range.</summary>
    public static readonly HashSet<uint> CastCancels = [543, 544, 545];

    /// <summary>Every range message the plugin listens to.</summary>
    public static readonly HashSet<uint> All = [.. PressErrors, .. OutOfRange, .. CastCancels];

    /// <summary>Whether a range message is flagged in the report.</summary>
    /// <param name="pressHook">The plugin sees presses (its optional <c>UseAction</c> hook is on).</param>
    /// <param name="fromRefusedPress">
    /// The message came during a press, or just after one the game didn't use (refused).
    /// </param>
    public static bool Counts(uint messageId, bool pressHook, bool fromRefusedPress) =>
        CastCancels.Contains(messageId)
        || (pressHook ? fromRefusedPress && (PressErrors.Contains(messageId) || OutOfRange.Contains(messageId))
            : PressErrors.Contains(messageId));
}
