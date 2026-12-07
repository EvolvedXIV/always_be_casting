using System;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Which duty run a fight is part of, so the report list can group a duty's fights (the user: a dungeon or an alliance
/// raid made so many reports that they pushed the others out, and were hard to follow). A run is every fight from
/// entering a duty to leaving it (wipes included); outside duties, the fights at training dummies until the player
/// goes elsewhere or into a duty.
/// </summary>
public sealed class DutyRuns
{
    private string? current;
    private bool dummies;
    private uint territory;

    /// <summary>The run going on, if any.</summary>
    public string? Current => current;

    /// <summary>
    /// Each framework update: where the player is. Leaving the duty ends its run; leaving the place of the dummies, or
    /// entering a duty, ends theirs. Nothing is decided while between areas (a duty's floors, a loading screen).
    /// </summary>
    public void Frame(bool inDuty, bool betweenAreas, uint territoryId)
    {
        if (current is null || betweenAreas) {
            return;
        }

        if (dummies ? inDuty || territoryId != territory : !inDuty) {
            current = null;
        }
    }

    /// <summary>A fight starts: the run it belongs to, a new one when none is going on or it is of another kind.</summary>
    public string FightStarted(DateTime startedUtc, bool dummy, uint territoryId)
    {
        if (current is null || dummy != dummies || (dummy && territoryId != territory)) {
            current = FightReport.NewId(startedUtc);
            dummies = dummy;
            territory = territoryId;
        }

        return current;
    }
}
