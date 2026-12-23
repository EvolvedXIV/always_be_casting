namespace AlwaysBeCasting.Analysis;

/// <summary>The ultimates.</summary>
public static partial class Fights
{
    private static Fight[] Ultimates() =>
    [
        TheUnendingCoilOfBahamut(),
        TheWeaponsRefrain(),
        TheEpicOfAlexander(),
        DragonsongsReprise(),
        TheOmegaProtocol(),
        FuturesRewritten(),
        DancingMad(),
    ];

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
        };
    }

    /// <summary>
    /// The fourth phase is everything after Titan: Lahabrea and his Magitek Bits, then the Ultima Weapon (guides number them
    /// four and five, or both four). Each primal must awaken before it dies, or the group has no limit break for the Ultima
    /// Weapon's attacks: a strong group has to stop at Garuda's last HP until her Mesohigh, near the end of the phase.
    /// </summary>
    private static Fight TheWeaponsRefrain()
    {
        const uint Garuda = 0x2212;
        const uint Ifrit = 0x221A;
        const uint Titan = 0x2217;
        const uint Lahabrea = 0x221C;
        const uint MagitekBit = 0x221D;
        const uint UltimaWeapon = 0x221E;

        const uint CrimsonCyclone = 11103;
        const uint Geocrush = 11517;
        const uint Freefire = 11509;

        const uint Woken = 1529;
        const double LastHp = 0.05;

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
            KeepAlive =
            [
                new(Garuda, LastHp) { Until = Woken }, new(Ifrit, LastHp) { Until = Woken }, new(Titan, LastHp) { Until = Woken },
            ],
            Notes =
            [
                "P4 is everything after Titan: Lahabrea and the Ultima Weapon.",
                "A primal under 5% HP that hasn't awakened doesn't count as an enemy to attack, since it must awaken before it dies.",
            ],
        };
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
        const uint DidNotStandStill = 18561;
        const uint OrdainedMotion = 18558;
        const uint Moved = 19039;
        const uint DidNotMove = 18560;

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
            Stops =
            [
                new("Ordained Stillness", OrdainedStillness, StoodStill, DidNotStandStill),
                new("Ordained Motion", OrdainedMotion, Moved, DidNotMove) { Moving = true },
            ],
            MustCleanse = [Throttle],
            Notes =
            [
                "Healers: a GCD held to cleanse Throttle isn't counted as lost, if no other GCD would have fit before it and " +
                "you cleanse within a second.",
                "The True Heart takes no damage, so it doesn't count as an enemy to attack.",
                "The end of Ordained Stillness isn't measured, since you must not act.",
                "Healers and casters: the end of Ordained Motion isn't measured, since you must be moving.",
            ],
        };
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
        };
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
        };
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
            Notes = ["The Fragment of Fate must be kept alive, so it doesn't count as an enemy to attack."],
        };
    }

    /// <summary>
    /// Kefka is a different enemy in each of his phases. In the third the party is split into duels, each with an enemy only
    /// its own players can hurt: <see cref="StatusRules.HurtOnlyBy"/> covers them in any fight. Near its end Exdeath's Blizzard
    /// III freezes whoever isn't moving. The fourth's Acceleration Bombs may be a lie, for which the player must be moving
    /// instead: their last second isn't measured either way.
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
        const uint BlizzardIII = 47889;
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
            Stops = [new("Blizzard III", BlizzardIII, BlizzardIII) { Moving = true }],
            Notes =
            [
                "Healers and casters: the end of the Blizzard III that freezes you if you stand still isn't measured, since you " +
                "must be moving.",
            ],
        };
    }
}
