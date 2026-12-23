using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>The Fight Aware tab's sections, in its order (the user's).</summary>
public enum FightGroup
{
    Ultimate,
    SecondCoil,
    Alexander,
    Omega,
    Eden,
    Pandaemonium,
    Arcadion,
}

/// <summary>Something an enemy does that tells the plugin where the fight is.</summary>
public enum CueKind
{
    /// <summary>It starts casting an action (Action row).</summary>
    CastStarts,

    /// <summary>Its action goes off (Action row).</summary>
    GoesOff,

    /// <summary>It is there to fight: targetable and in combat (BNpcBase row).</summary>
    Appears,

    /// <summary>
    /// One of this name is there to fight (BNpcName row): for the older raids, where which enemy it is (BNpcBase) isn't public.
    /// </summary>
    Named,
}

/// <summary>A cue to follow. Never a time: how fast the group kills a boss decides when the next phase comes.</summary>
public readonly record struct Cue(CueKind Kind, uint Id)
{
    public static Cue CastStarts(uint action) => new(CueKind.CastStarts, action);

    public static Cue GoesOff(uint action) => new(CueKind.GoesOff, action);

    public static Cue Appears(uint enemy) => new(CueKind.Appears, enemy);

    public static Cue Named(uint name) => new(CueKind.Named, name);

    /// <summary>It tells who is there, not what they do.</summary>
    public bool IsPresence => Kind is CueKind.Appears or CueKind.Named;
}

/// <summary>A phase of a fight: the report puts "P2" before the times in it.</summary>
/// <param name="Name">Who it is against, or what the players call it.</param>
/// <param name="Starts">
/// What starts it, any of them. None for a first phase the pull starts; with some, the fight has no phase until one is seen
/// (other enemies come before the boss).
/// </param>
public sealed record FightPhase(int Number, string Name, params Cue[] Starts)
{
    /// <summary>
    /// What starts it only from the phase right before it, as an earlier one has it too: an action, or a boss who left and
    /// comes back (gone at some point since that phase started).
    /// </summary>
    public IReadOnlyList<Cue> AfterPrevious { get; init; } = [];

    /// <summary>
    /// What brings the fight back to it from a later phase: failing Dragonsong's Reprise's fourth sends the group back to
    /// the second. Something that only happens as it starts: what ends the phases after it must not be able to.
    /// </summary>
    public IReadOnlyList<Cue> Again { get; init; } = [];

    /// <summary>
    /// It is a fight of its own, with its own pull, behind a checkpoint: seen once, however late, the whole report is in it.
    /// </summary>
    public bool OwnPull { get; init; }
}

/// <summary>
/// A mechanic that punishes any action as its cast ends (or, <see cref="Moving"/>, standing still): the time around that isn't
/// measured, as when the player can't act.
/// </summary>
/// <param name="Cast">The enemy's cast (Action row).</param>
/// <param name="Resolves">The actions that go off when it has been checked (Action rows): the player may act again.</param>
public sealed record StopMechanic(string Name, uint Cast, params uint[] Resolves)
{
    /// <summary>How long before the cast ends the player stops (seconds; the user's choice).</summary>
    public const double Before = 1.0;

    /// <summary>With no <see cref="Resolves"/> seen, it is over this long after the cast's end (seconds).</summary>
    public const double After = 1.0;

    /// <summary>
    /// It punishes standing still instead: the player must be moving then. Only for the roles that cast
    /// (<see cref="Categories.Casts"/>): the others act as they move. In the user's logs a healer lost 2.6 s or more to
    /// Ordained Motion in each of the six pulls that had one.
    /// </summary>
    public bool Moving { get; init; }
}

/// <summary>
/// An enemy the group must not kill yet, so that it holds its attacks when little of the enemy is left: a primal that hasn't
/// awakened, a wolf while the players still need its font.
/// </summary>
/// <param name="Enemy">BNpcBase row.</param>
/// <param name="Below">The share of its HP below which not attacking it is right.</param>
public sealed record KeepAlive(uint Enemy, double Below)
{
    /// <summary>It may die once it has this status (Status row).</summary>
    public uint? Until { get; init; }

    /// <summary>It may not while any player has one of these (Status rows).</summary>
    public IReadOnlyList<uint> While { get; init; } = [];
}

/// <summary>A fight the Fight Aware tab lists: its phases, and what is special about its mechanics.</summary>
/// <param name="TerritoryId">The place (TerritoryType row); its name is the Duty Finder's.</param>
/// <param name="Name">The English name, for when the game's isn't found.</param>
public sealed record Fight(uint TerritoryId, FightGroup Group, string Name)
{
    /// <summary>In order. None when the whole fight is one: the report shows none then.</summary>
    public IReadOnlyList<FightPhase> Phases { get; init; } = [];

    /// <summary>
    /// Enemies that can be targeted but shouldn't be attacked, or that attacking does nothing to (BNpcBase rows): with
    /// nothing else to attack, there is no GCD to be late with.
    /// </summary>
    public IReadOnlyList<uint> Pointless { get; init; } = [];

    /// <summary>Enemies that count as ones to attack only until little of them is left, as they must not die yet.</summary>
    public IReadOnlyList<KeepAlive> KeepAlive { get; init; } = [];

    public IReadOnlyList<StopMechanic> Stops { get; init; } = [];

    /// <summary>
    /// Debuffs that kill quickly unless they are cleansed (Status rows): a healer may hold a GCD for them
    /// (<see cref="Cleansing"/>). Any other can wait, so a GCD held for it is time lost (the user's rule).
    /// </summary>
    public IReadOnlyList<uint> MustCleanse { get; init; } = [];

    /// <summary>What the plugin takes into account besides the phases, for the tab's (?): a line each.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>The tab's (?).</summary>
    public string About => string.Join('\n', Notes.Prepend(
        Phases.Count > 0 ? $"The report shows the phase of each GCD, P1 {(Phases.Count > 2 ? "to" : "and")} P{Phases.Count}."
        : Notes.Count > 0 ? "This fight has a single phase, so the report shows none."
        : "This fight has a single phase and no mechanic that needs a rule of its own."));

    /// <summary>The enemies' actions to watch for as they go off.</summary>
    public IReadOnlySet<uint> WatchedActions { get; private init; } = new HashSet<uint>();

    /// <summary>The fight with <see cref="WatchedActions"/> filled in from its data.</summary>
    internal Fight Ready() => this with
    {
        WatchedActions = Phases.SelectMany(p => p.Starts.Concat(p.AfterPrevious).Concat(p.Again))
            .Where(c => c.Kind == CueKind.GoesOff).Select(c => c.Id)
            .Concat(Stops.SelectMany(s => s.Resolves)).ToHashSet(),
    };
}

/// <summary>
/// The fights of the Fight Aware tab: every ultimate and every savage raid (the user: "implement the Fight Aware system to all
/// the missing fights").
/// </summary>
/// <remarks>
/// Ids and timings are facts about the fights, gathered from public timelines and checked against the player's logs where
/// there are any (CLAUDE.md, "Fight Aware"). A fight's data says what happens, never when. What repeats from fight to fight
/// isn't here: enemies that take no damage, debuffs that punish acting, stuns and look-aways are read from the game in any
/// fight.
/// </remarks>
public static partial class Fights
{
    /// <summary>In the tab's order: its sections, and in each the fights from the oldest to the newest.</summary>
    public static readonly IReadOnlyList<Fight> All =
    [
        .. Ultimates().Concat(SecondCoil()).Concat(Alexander()).Concat(Omega()).Concat(Eden()).Concat(Pandaemonium()).Concat(Arcadion())
            .Select(f => f.Ready()),
    ];

    private static readonly Dictionary<uint, Fight> ByTerritory = All.ToDictionary(f => f.TerritoryId);

    /// <summary>The fight in a place, if the tab lists it.</summary>
    public static Fight? In(uint territoryId) => ByTerritory.GetValueOrDefault(territoryId);
}
