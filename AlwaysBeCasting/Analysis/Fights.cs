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
/// <param name="Name">Who it is against, or what the players call it.</param>
/// <param name="Starts">What starts it, any of them; none for the first, which the pull starts.</param>
public sealed record FightPhase(int Number, string Name, params Cue[] Starts)
{
    /// <summary>
    /// What brings the fight back to it from a later phase: failing Dragonsong's Reprise's fourth sends the group back to
    /// the second. Something that only happens as it starts: what ends the phases after it must not be able to.
    /// </summary>
    public IReadOnlyList<Cue> Again { get; init; } = [];
}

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
    /// Enemies that can be targeted but shouldn't be attacked, or that attacking does nothing to (BNpcBase rows): with
    /// nothing else to attack, there is no GCD to be late with.
    /// </summary>
    public IReadOnlyList<uint> Pointless { get; init; } = [];

    public IReadOnlyList<StopMechanic> Stops { get; init; } = [];

    /// <summary>
    /// Debuffs that kill quickly unless they are cleansed (Status rows): a healer may hold a GCD for them
    /// (<see cref="Cleansing"/>). Any other can wait, so a GCD held for it is time lost (the user's rule).
    /// </summary>
    public IReadOnlyList<uint> MustCleanse { get; init; } = [];

    /// <summary>What the plugin takes into account, for the tab's (?).</summary>
    public string About { get; init; } = "";

    public bool Supported => Phases.Count > 0;

    /// <summary>The enemies' actions to watch for as they go off.</summary>
    public IReadOnlySet<uint> WatchedActions { get; private init; } = new HashSet<uint>();

    /// <summary>The fight with <see cref="WatchedActions"/> filled in from its data.</summary>
    internal Fight Ready() => this with
    {
        WatchedActions = Phases.SelectMany(p => p.Starts.Concat(p.Again)).Where(c => c.Kind == CueKind.GoesOff).Select(c => c.Id)
            .Concat(Stops.SelectMany(s => s.Resolves)).ToHashSet(),
    };
}

/// <summary>
/// The fights of the Fight Aware tab: every ultimate, and the Arcadion's savage raids (the user: "lets start with
/// Ultimate Raids and the current tier Savage").
/// </summary>
/// <remarks>
/// Ids and timings are facts about the fights, gathered from public timelines and checked against the player's logs where
/// there are any (CLAUDE.md, "Fight Aware"). A fight's data says what happens, never when. What repeats from fight to fight
/// isn't here: enemies that take no damage, debuffs that punish acting, stuns and look-aways are read from the game in any
/// fight.
/// </remarks>
public static class Fights
{
    public static readonly IReadOnlyList<Fight> All =
    [
        TheUnendingCoilOfBahamut(),
        TheWeaponsRefrain(),
        TheEpicOfAlexander(),
        DragonsongsReprise(),
        TheOmegaProtocol(),
        FuturesRewritten(),
        DancingMad(),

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
    /// Twintania and Nael deus Darnus, the first two phases' bosses, come back together for the fourth: only Bahamut's Favor,
    /// which goes off as they do, tells it.
    /// </summary>
    private static Fight TheUnendingCoilOfBahamut()
    {
        const uint NaelDeusDarnus = 0x1FE1;
        const uint BahamutPrime = 0x1FE8;

        const uint Heavensfall = 9912;
        const uint SeventhUmbralEra = 9937;
        const uint BahamutsFavor = 9960;

        // Bahamut Prime turns golden: Teraflare, Phoenix's Flames of Rebirth, then his own change.
        const uint Teraflare = 9961;
        const uint FlamesOfRebirth = 9970;
        const uint BecomesGolden = 9991;
        const uint MornAfah = 9964;
        const uint AkhMorn = 9962;
        const uint Exaflare = 9967;

        return new Fight(733, FightGroup.Ultimate, "The Unending Coil of Bahamut (Ultimate)")
        {
            Phases =
            [
                new(1, "Twintania"),
                new(2, "Nael deus Darnus", Cue.GoesOff(Heavensfall), Cue.Appears(NaelDeusDarnus)),
                new(3, "Bahamut Prime", Cue.GoesOff(SeventhUmbralEra), Cue.Appears(BahamutPrime)),
                new(4, "Twintania and Nael deus Darnus", Cue.GoesOff(BahamutsFavor)),
                new(5, "Golden Bahamut",
                    Cue.GoesOff(Teraflare), Cue.GoesOff(FlamesOfRebirth), Cue.GoesOff(BecomesGolden),
                    Cue.CastStarts(MornAfah), Cue.CastStarts(AkhMorn), Cue.CastStarts(Exaflare)),
            ],
            About = "The report shows the phase of each GCD, P1 to P5.",
        }.Ready();
    }

    /// <summary>
    /// The fourth phase is everything after Titan: Lahabrea and his Magitek Bits, then the Ultima Weapon (guides number them
    /// four and five, or both four).
    /// </summary>
    private static Fight TheWeaponsRefrain()
    {
        const uint Ifrit = 0x221A;
        const uint Titan = 0x2217;
        const uint Lahabrea = 0x221C;
        const uint MagitekBit = 0x221D;
        const uint UltimaWeapon = 0x221E;

        const uint CrimsonCyclone = 11103;
        const uint Geocrush = 11517;
        const uint Freefire = 11509;

        return new Fight(777, FightGroup.Ultimate, "The Weapon's Refrain (Ultimate)")
        {
            Phases =
            [
                new(1, "Garuda"),
                new(2, "Ifrit", Cue.CastStarts(CrimsonCyclone), Cue.Appears(Ifrit)),
                new(3, "Titan", Cue.CastStarts(Geocrush), Cue.Appears(Titan)),
                new(4, "Lahabrea and the Ultima Weapon",
                    Cue.GoesOff(Freefire), Cue.Appears(MagitekBit), Cue.Appears(Lahabrea), Cue.Appears(UltimaWeapon)),
            ],
            About = "The report shows the phase of each GCD, P1 to P4.\n" +
                "P4 is everything after Titan: Lahabrea and the Ultima Weapon.",
        }.Ready();
    }

    /// <summary>
    /// Throttle lands on six players at once in the first phase, three for each healer to cleanse before it kills them.
    /// Alexander can't be targeted from Inception Formation until Inception is over (about 59 s), and the True Heart, which
    /// takes no damage, can for about 26 s of it (the user lost "12.6s" there).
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

        const uint Throttle = 700;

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
            MustCleanse = [Throttle],
            About = "The report shows the phase of each GCD, P1 to P4.\n" +
                "Healers: a GCD held to cleanse Throttle isn't counted as lost, if no other GCD would have fit before it and " +
                "you cleanse within a second.\n" +
                "The True Heart takes no damage, so it doesn't count as an enemy to attack.\n" +
                "The end of Ordained Stillness isn't measured, since you must not act.",
        }.Ready();
    }

    /// <summary>
    /// After the first phase a wipe restarts the fight from the second. Ser Adelphel, Ser Grinnaux and Ser Charibert are
    /// there again later, so they tell nothing. The fourth phase holds the rescue of Haurchefant too; failing it sends the
    /// group back to King Thordan.
    /// </summary>
    private static Fight DragonsongsReprise()
    {
        const uint KingThordan = 0x313C;
        const uint Nidhogg = 0x313D;
        const uint LeftEye = 0x3141;
        const uint RightEye = 0x3142;
        const uint KingThordanAgain = 0x3143;
        const uint NidhoggAgain = 0x3144;
        const uint Hraesvelgr = 0x3145;
        const uint DragonKingThordan = 0x3148;

        const uint AscalonsMercyConcealed = 25544;
        const uint FinalChorus = 26376;

        // Haurchefant is saved from the spear: the fight goes on.
        const uint SpearHeldOff = 25367;
        const uint Incarnation = 27526;

        // King Thordan gives up, at 3% of his health.
        const uint Surrender = 26215;
        const uint Shockwave = 29156;
        const uint AlternativeEnd = 29752;
        const uint ExaflaresEdge = 28059;

        return new Fight(968, FightGroup.Ultimate, "Dragonsong's Reprise (Ultimate)")
        {
            Phases =
            [
                new(1, "Ser Adelphel, Ser Grinnaux and Ser Charibert"),
                new(2, "King Thordan", Cue.Appears(KingThordan), Cue.CastStarts(AscalonsMercyConcealed))
                {
                    Again = [Cue.CastStarts(AscalonsMercyConcealed)],
                },
                new(3, "Nidhogg", Cue.Appears(Nidhogg), Cue.GoesOff(FinalChorus)),
                new(4, "The Eyes", Cue.Appears(LeftEye), Cue.Appears(RightEye)),
                new(5, "King Thordan", Cue.GoesOff(SpearHeldOff), Cue.Appears(KingThordanAgain), Cue.CastStarts(Incarnation)),
                new(6, "Nidhogg and Hraesvelgr",
                    Cue.GoesOff(Surrender), Cue.Appears(NidhoggAgain), Cue.Appears(Hraesvelgr)),
                new(7, "Dragon-king Thordan",
                    Cue.GoesOff(Shockwave), Cue.GoesOff(AlternativeEnd), Cue.Appears(DragonKingThordan),
                    Cue.CastStarts(ExaflaresEdge)),
            ],
            About = "The report shows the phase of each GCD, P1 to P7.",
        }.Ready();
    }

    /// <summary>
    /// The fourth phase has the third's boss, so only what it does tells it.
    /// </summary>
    private static Fight TheOmegaProtocol()
    {
        const uint OmegaM = 0x3D60;
        const uint OmegaF = 0x3D61;
        const uint OmegaReconfigured = 0x3D65;
        const uint DynamisOmegaM = 0x3D68;
        const uint AlphaOmega = 0x3D6D;

        // Omega-M and Omega-F each filter out the damage of half the party.
        const uint FirewallM = 31552;
        const uint FirewallF = 31553;

        // They fall, then merge.
        const uint Falls = 31507;
        const uint Merges = 31563;
        const uint HelloWorld = 31573;

        const uint BlueScreenNears = 31559;
        const uint BlueScreenBegins = 31610;
        const uint WaveCannon = 31617;

        const uint BlueScreen = 31612;
        const uint BlindFaith = 32626;
        const uint CosmoMemory = 31649;

        return new Fight(1122, FightGroup.Ultimate, "The Omega Protocol (Ultimate)")
        {
            Phases =
            [
                new(1, "Omega"),
                new(2, "Omega-M and Omega-F",
                    Cue.Appears(OmegaM), Cue.Appears(OmegaF), Cue.CastStarts(FirewallM), Cue.CastStarts(FirewallF)),
                new(3, "Omega Reconfigured",
                    Cue.GoesOff(Falls), Cue.GoesOff(Merges), Cue.Appears(OmegaReconfigured), Cue.CastStarts(HelloWorld)),
                new(4, "Blue Screen", Cue.GoesOff(BlueScreenNears), Cue.GoesOff(BlueScreenBegins), Cue.CastStarts(WaveCannon)),
                new(5, "Run: Dynamis", Cue.GoesOff(BlueScreen), Cue.Appears(DynamisOmegaM)),
                new(6, "Alpha Omega", Cue.GoesOff(BlindFaith), Cue.Appears(AlphaOmega), Cue.CastStarts(CosmoMemory)),
            ],
            About = "The report shows the phase of each GCD, P1 to P6.",
        }.Ready();
    }

    /// <summary>
    /// In the fourth phase both bosses are gone for Crystallize Time (about 40 s), while the Fragment of Fate, which the group
    /// must keep alive, stays.
    /// </summary>
    private static Fight FuturesRewritten()
    {
        const uint UsurperOfFrost = 0x459F;
        const uint OracleOfDarkness = 0x45A7;
        const uint UsurperOfFrostAgain = 0x45A9;
        const uint OracleOfDarknessAgain = 0x45AB;
        const uint Pandora = 0x45AF;
        const uint FragmentOfFate = 0x45B1;

        const uint QuadrupleSlap = 40191;
        const uint Junction = 40226;
        const uint HellsJudgment = 40265;
        const uint Materialization = 40246;

        // The bosses take the party to where Pandora waits.
        const uint LeavesForPandora = 40231;
        const uint MovedToPandora = 40232;
        const uint FulgentBlade = 40306;

        return new Fight(1238, FightGroup.Ultimate, "Futures Rewritten (Ultimate)")
        {
            Phases =
            [
                new(1, "Fatebreaker"),
                new(2, "Usurper of Frost", Cue.Appears(UsurperOfFrost), Cue.CastStarts(QuadrupleSlap)),
                new(3, "Oracle of Darkness",
                    Cue.GoesOff(Junction), Cue.Appears(OracleOfDarkness), Cue.CastStarts(HellsJudgment)),
                new(4, "Usurper of Frost and Oracle of Darkness",
                    Cue.Appears(UsurperOfFrostAgain), Cue.Appears(OracleOfDarknessAgain), Cue.CastStarts(Materialization)),
                new(5, "Pandora",
                    Cue.GoesOff(LeavesForPandora), Cue.GoesOff(MovedToPandora), Cue.Appears(Pandora), Cue.CastStarts(FulgentBlade)),
            ],
            Pointless = [FragmentOfFate],
            About = "The report shows the phase of each GCD, P1 to P5.\n" +
                "The Fragment of Fate must be kept alive, so it doesn't count as an enemy to attack.",
        }.Ready();
    }

    /// <summary>
    /// Kefka is a different enemy in each of his phases. In the third the party is split into duels, each with an enemy only
    /// its own players can hurt: <see cref="StatusRules.HurtOnlyBy"/> covers them in any fight.
    /// </summary>
    private static Fight DancingMad()
    {
        const uint GodKefka = 0x4C32;
        const uint Chaos = 0x4C34;
        const uint Exdeath = 0x4C35;
        const uint KefkaAgain = 0x482B;
        const uint ChaosAgain = 0x4C33;
        const uint NeoExdeath = 0x4C36;
        const uint UltimaKefka = 0x4C37;

        const uint UltimateEmbrace = 49740;
        const uint Forsaken = 47804;

        // Kefka calls the third phase's bosses in, then drives them mad.
        const uint AeroAssault = 50167;
        const uint DefinitionOfInsanity = 47842;
        const uint KefkaSays = 49884;
        const uint UltimaRepeater = 47936;

        return new Fight(1363, FightGroup.Ultimate, "Dancing Mad (Ultimate)")
        {
            Phases =
            [
                new(1, "Kefka"),
                new(2, "God Kefka", Cue.Appears(GodKefka), Cue.CastStarts(UltimateEmbrace), Cue.CastStarts(Forsaken)),
                new(3, "Chaos and Exdeath",
                    Cue.CastStarts(AeroAssault), Cue.CastStarts(DefinitionOfInsanity), Cue.Appears(Chaos), Cue.Appears(Exdeath)),
                new(4, "Kefka, Chaos and Neo Exdeath",
                    Cue.CastStarts(KefkaSays), Cue.Appears(KefkaAgain), Cue.Appears(ChaosAgain), Cue.Appears(NeoExdeath)),
                new(5, "Ultima Kefka", Cue.Appears(UltimaKefka), Cue.CastStarts(UltimaRepeater)),
            ],
            About = "The report shows the phase of each GCD, P1 to P5.",
        }.Ready();
    }
}
