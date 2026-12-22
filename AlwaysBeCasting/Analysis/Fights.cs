using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>The Fight Aware tab's sections, in its order.</summary>
public enum FightGroup
{
    Ultimate,
    Heavyweight,
    Cruiserweight,
    LightHeavyweight,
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
}

/// <summary>A cue to follow. Never a time: how fast the group kills a boss decides when the next phase comes.</summary>
public readonly record struct Cue(CueKind Kind, uint Id)
{
    public static Cue CastStarts(uint action) => new(CueKind.CastStarts, action);

    public static Cue GoesOff(uint action) => new(CueKind.GoesOff, action);

    public static Cue Appears(uint enemy) => new(CueKind.Appears, enemy);
}

/// <summary>A phase of a fight: the report puts "P2" before the times in it.</summary>
/// <param name="Starts">What starts it, any of them; none for the first, which the pull starts.</param>
public sealed record FightPhase(int Number, string Name, params Cue[] Starts);

/// <summary>
/// A mechanic that punishes any action as its cast ends: the time around that isn't measured, as when the player can't
/// act.
/// </summary>
/// <param name="Cast">The enemy's cast (Action row).</param>
/// <param name="Resolves">The actions that go off when it has been checked (Action rows): the player may act again.</param>
public sealed record StopMechanic(string Name, uint Cast, params uint[] Resolves)
{
    /// <summary>How long before the cast ends the player stops (seconds; the user's choice).</summary>
    public const double Before = 1.0;

    /// <summary>With no <see cref="Resolves"/> seen, it is over this long after the cast's end (seconds).</summary>
    public const double After = 1.0;
}

/// <summary>
/// A fight the Fight Aware tab lists. One the plugin knows has its phases, and what is special about its mechanics; the
/// others come later (no phases: <see cref="Supported"/>).
/// </summary>
/// <param name="TerritoryId">The place (TerritoryType row); its name is the Duty Finder's.</param>
/// <param name="Name">The English name, for when the game's isn't found.</param>
public sealed record Fight(uint TerritoryId, FightGroup Group, string Name)
{
    public IReadOnlyList<FightPhase> Phases { get; init; } = [];

    /// <summary>
    /// Enemies that can be targeted and that attacking does nothing to (BNpcBase rows): with nothing else to attack, there
    /// is no GCD to be late with.
    /// </summary>
    public IReadOnlyList<uint> Pointless { get; init; } = [];

    public IReadOnlyList<StopMechanic> Stops { get; init; } = [];

    /// <summary>What the plugin takes into account, for the tab's (?).</summary>
    public string About { get; init; } = "";

    public bool Supported => Phases.Count > 0;

    /// <summary>The enemies' actions to watch for as they go off.</summary>
    public IReadOnlySet<uint> WatchedActions { get; private init; } = new HashSet<uint>();

    /// <summary>The fight with <see cref="WatchedActions"/> filled in from its data.</summary>
    internal Fight Ready() => this with
    {
        WatchedActions = Phases.SelectMany(p => p.Starts).Where(c => c.Kind == CueKind.GoesOff).Select(c => c.Id)
            .Concat(Stops.SelectMany(s => s.Resolves)).ToHashSet(),
    };
}

/// <summary>
/// The fights of the Fight Aware tab: every ultimate, and the Arcadion's savage raids (the user: "lets start with
/// Ultimate Raids and the current tier Savage").
/// </summary>
/// <remarks>
/// Ids and timings are facts about the fights, gathered from public timelines and checked against the player's logs where
/// there are any (CLAUDE.md, "Fight Aware"). A fight's data says what happens, never when.
/// </remarks>
public static class Fights
{
    public static readonly IReadOnlyList<Fight> All =
    [
        new(733, FightGroup.Ultimate, "The Unending Coil of Bahamut (Ultimate)"),
        new(777, FightGroup.Ultimate, "The Weapon's Refrain (Ultimate)"),
        TheEpicOfAlexander(),
        new(968, FightGroup.Ultimate, "Dragonsong's Reprise (Ultimate)"),
        new(1122, FightGroup.Ultimate, "The Omega Protocol (Ultimate)"),
        new(1238, FightGroup.Ultimate, "Futures Rewritten (Ultimate)"),
        new(1363, FightGroup.Ultimate, "Dancing Mad (Ultimate)"),

        new(1321, FightGroup.Heavyweight, "AAC Heavyweight M1 (Savage)"),
        new(1323, FightGroup.Heavyweight, "AAC Heavyweight M2 (Savage)"),
        new(1325, FightGroup.Heavyweight, "AAC Heavyweight M3 (Savage)"),
        new(1327, FightGroup.Heavyweight, "AAC Heavyweight M4 (Savage)"),

        new(1257, FightGroup.Cruiserweight, "AAC Cruiserweight M1 (Savage)"),
        new(1259, FightGroup.Cruiserweight, "AAC Cruiserweight M2 (Savage)"),
        new(1261, FightGroup.Cruiserweight, "AAC Cruiserweight M3 (Savage)"),
        new(1263, FightGroup.Cruiserweight, "AAC Cruiserweight M4 (Savage)"),

        new(1226, FightGroup.LightHeavyweight, "AAC Light-heavyweight M1 (Savage)"),
        new(1228, FightGroup.LightHeavyweight, "AAC Light-heavyweight M2 (Savage)"),
        new(1230, FightGroup.LightHeavyweight, "AAC Light-heavyweight M3 (Savage)"),
        new(1232, FightGroup.LightHeavyweight, "AAC Light-heavyweight M4 (Savage)"),
    ];

    private static readonly Dictionary<uint, Fight> ByTerritory = All.ToDictionary(f => f.TerritoryId);

    /// <summary>The fight in a place, if the tab lists it.</summary>
    public static Fight? In(uint territoryId) => ByTerritory.GetValueOrDefault(territoryId);

    /// <summary>
    /// Alexander can't be targeted from Inception Formation until Inception is over (about 59 s), and the True Heart, which
    /// takes no damage, can for about 26 s of it (the user lost "12.6s" there). Throttle, which the healers wait to cleanse
    /// in the first phase, needs nothing here: <see cref="Cleansing"/> covers it in any fight.
    /// </summary>
    private static Fight TheEpicOfAlexander()
    {
        const uint BruteJustice = 0x2C4C;
        const uint CruiseChaser = 0x2C4E;
        const uint TrueHeart = 0x2C52;
        const uint AlexanderPrime = 0x2C53;
        const uint PerfectAlexander = 0x2C55;

        // The first of Limit Cut's Hawk Blasters, once Living Liquid is dead.
        const uint HawkBlaster = 18480;
        const uint TemporalStasis = 18522;
        const uint TheFinalWord = 18557;
        const uint OrdainedStillness = 18559;
        const uint StoodStill = 19040;
        const uint Moved = 18561;

        return new Fight(887, FightGroup.Ultimate, "The Epic of Alexander (Ultimate)")
        {
            Phases =
            [
                new(1, "Living Liquid"),
                new(2, "Brute Justice and Cruise Chaser",
                    Cue.GoesOff(HawkBlaster), Cue.Appears(BruteJustice), Cue.Appears(CruiseChaser)),
                new(3, "Alexander Prime", Cue.CastStarts(TemporalStasis), Cue.Appears(AlexanderPrime)),
                new(4, "Perfect Alexander", Cue.Appears(PerfectAlexander), Cue.CastStarts(TheFinalWord)),
            ],
            Pointless = [TrueHeart],
            Stops = [new("Ordained Stillness", OrdainedStillness, StoodStill, Moved)],
            About = "The report shows the phase of each GCD, P1 to P4.\n" +
                "The True Heart takes no damage, so it doesn't count as an enemy to attack.\n" +
                "The end of Ordained Stillness isn't measured, since you must not act.",
        }.Ready();
    }
}
