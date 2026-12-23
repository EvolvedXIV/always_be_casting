namespace AlwaysBeCasting.Analysis;

/// <summary>Alexander (Savage): Gordias, Midas and The Creator.</summary>
public static partial class Fights
{
    private static Fight[] Alexander() =>
    [
        TheFistOfTheFather(),
        new(450, FightGroup.Alexander, "Alexander - The Cuff of the Father (Savage)"),
        TheArmOfTheFather(),
        TheBurdenOfTheFather(),
        new(529, FightGroup.Alexander, "Alexander - The Fist of the Son (Savage)"),
        TheCuffOfTheSon(),
        new(531, FightGroup.Alexander, "Alexander - The Arm of the Son (Savage)"),
        TheBurdenOfTheSon(),
        new(584, FightGroup.Alexander, "Alexander - The Eyes of the Creator (Savage)"),
        TheBreathOfTheCreator(),
        TheHeartOfTheCreator(),
        TheSoulOfTheCreator(),
    ];

    /// <summary>A Faust is fought first, on its own.</summary>
    private static Fight TheFistOfTheFather()
    {
        const uint Oppressor = 3747;
        const uint SecondOppressor = 3748;

        const uint DistressBeacon = 0xE48;

        return new Fight(449, FightGroup.Alexander, "Alexander - The Fist of the Father (Savage)")
        {
            Phases =
            [
                new(1, "Oppressor", Cue.Named(Oppressor)),
                new(2, "Oppressor and Oppressor 0.5", Cue.GoesOff(DistressBeacon), Cue.Named(SecondOppressor)),
            ],
        };
    }

    /// <summary>
    /// Each phase starts with an unnamed action of the boss. In the last one Throttle, the ultimate's debuff, lands on one
    /// player: a healer has the time to finish a GCD before cleansing it, so it isn't one to hold a GCD for.
    /// </summary>
    private static Fight TheArmOfTheFather()
    {
        const uint BecomesHands = 0xF22;
        const uint BecomesTornado = 0xF24;
        const uint BecomesLiquid = 0xF26;
        const uint Valve = 0xEFD;
        const uint Cascade = 0xEFE;

        return new Fight(451, FightGroup.Alexander, "Alexander - The Arm of the Father (Savage)")
        {
            Phases =
            [
                new(1, "Living Liquid"),
                new(2, "Hands", Cue.GoesOff(BecomesHands)),
                new(3, "Tornado", Cue.GoesOff(BecomesTornado)),
                new(4, "Living Liquid again", Cue.GoesOff(BecomesLiquid), Cue.GoesOff(Valve), Cue.CastStarts(Cascade)),
            ],
        };
    }

    /// <summary>
    /// Mortal Revolution comes as each leg breaks (and as the enrage, in the last phase). Some legs have an action no
    /// earlier one has.
    /// </summary>
    private static Fight TheBurdenOfTheFather()
    {
        const uint MortalRevolution = 0x13E7;
        const uint PerpetualRayOfThree = 0xF5D;
        const uint JudgmentNisi = 0xF64;
        const uint CarnageZero = 0xF5E;
        const uint RoyalPentacle = 0xF66;

        return new Fight(452, FightGroup.Alexander, "Alexander - The Burden of the Father (Savage)")
        {
            Phases =
            [
                new(1, "First leg"),
                new(2, "Second leg", Cue.CastStarts(MortalRevolution)),
                new(3, "Third leg", Cue.GoesOff(PerpetualRayOfThree)) { AfterPrevious = [Cue.CastStarts(MortalRevolution)] },
                new(4, "Fourth leg", Cue.CastStarts(JudgmentNisi)) { AfterPrevious = [Cue.CastStarts(MortalRevolution)] },
                new(5, "No legs left", Cue.CastStarts(CarnageZero), Cue.CastStarts(RoyalPentacle))
                {
                    AfterPrevious = [Cue.CastStarts(MortalRevolution)],
                },
            ],
        };
    }

    /// <summary>Four bosses in four rooms, each a fight of its own.</summary>
    private static Fight TheCuffOfTheSon()
    {
        const uint Blaster = 4699;
        const uint Brawler = 4703;
        const uint Swindler = 4705;
        const uint Vortexer = 4706;

        return new Fight(530, FightGroup.Alexander, "Alexander - The Cuff of the Son (Savage)")
        {
            Phases =
            [
                new(1, "Blaster", Cue.Named(Blaster)),
                new(2, "Brawler", Cue.Named(Brawler)) { OwnPull = true },
                new(3, "Swindler", Cue.Named(Swindler)) { OwnPull = true },
                new(4, "Vortexer", Cue.Named(Vortexer)) { OwnPull = true },
            ],
        };
    }

    /// <summary>
    /// Brute Justice leaves twice: the first time his robots come back too, and a fast group skips it, so only what the
    /// second one has starts the next phase.
    /// </summary>
    private static Fight TheBurdenOfTheSon()
    {
        const uint Blaster = 4699;
        const uint Brawler = 4703;
        const uint MagickedMark = 0x163B;

        const uint BruteJustice = 4708;
        const uint Transform = 0x167C;

        const uint HiddenMinefield = 0x165E;
        const uint DrillDrive = 0x1641;
        const uint PowerTackle = 0x165B;
        const uint Justice = 0x166E;
        const uint LinkUp = 0x1673;

        return new Fight(532, FightGroup.Alexander, "Alexander - The Burden of the Son (Savage)")
        {
            Phases =
            [
                new(1, "Onslaughter"),
                new(2, "Blaster, Brawler, Swindler and Vortexer",
                    Cue.GoesOff(MagickedMark), Cue.Named(Blaster), Cue.Named(Brawler)),
                new(3, "Brute Justice", Cue.GoesOff(Transform), Cue.Named(BruteJustice)),
                new(4, "Hidden Minefield and Justice",
                    Cue.CastStarts(HiddenMinefield), Cue.GoesOff(DrillDrive), Cue.CastStarts(PowerTackle), Cue.CastStarts(Justice)),
                new(5, "Link-Up", Cue.CastStarts(LinkUp)),
            ],
        };
    }

    /// <summary>Gobsnick Leghops strikes back at anyone who does anything as it ends.</summary>
    private static Fight TheBreathOfTheCreator()
    {
        const uint Lamebrix = 5180;
        const uint Gobpress = 5182;

        const uint SteamRoller = 0x1A95;
        const uint IlluminatiHandCannon = 0x1AA8;
        const uint TripleCharge = 0x1A99;
        const uint GobsnickLeghops = 0x1AA4;

        return new Fight(585, FightGroup.Alexander, "Alexander - The Breath of the Creator (Savage)")
        {
            Phases =
            [
                new(1, "Lamebrix Strikebocks"),
                new(2, "Gobpress R-VI",
                    Cue.CastStarts(IlluminatiHandCannon), Cue.CastStarts(SteamRoller), Cue.Named(Gobpress)),
                new(3, "Lamebrix Strikebocks again", Cue.CastStarts(TripleCharge)) { AfterPrevious = [Cue.Named(Lamebrix)] },
            ],
            Stops = [new("Gobsnick Leghops", GobsnickLeghops, GobsnickLeghops)],
            Notes = ["The end of Gobsnick Leghops isn't measured, since you must not act."],
        };
    }

    /// <summary>Cruise Chaser flies off with the same Blastoff before the second and the third.</summary>
    private static Fight TheHeartOfTheCreator()
    {
        const uint Blastoff = 0x1A66;
        const uint EternalDarkness = 0x1A19;
        const uint PropellerWind = 0x1A75;

        return new Fight(586, FightGroup.Alexander, "Alexander - The Heart of the Creator (Savage)")
        {
            Phases =
            [
                new(1, "Cruise Chaser"),
                new(2, "Plasmaspheres and Plasma Shield", Cue.GoesOff(Blastoff), Cue.CastStarts(EternalDarkness)),
                new(3, "Everything again", Cue.CastStarts(PropellerWind)) { AfterPrevious = [Cue.GoesOff(Blastoff)] },
            ],
        };
    }

    private static Fight TheSoulOfTheCreator()
    {
        const uint TheGeneralsMight = 5195;
        const uint TheGeneralsTime = 5196;
        const uint TheGeneralsWing = 5197;

        // Alexander's, then Alexander Prime's.
        const uint DivineJudgmentStarts = 0x1A18;
        const uint DivineJudgment = 0x19F9;
        const uint Chronofoil = 0x19FA;
        const uint TemporalStasis = 0x19FB;

        const uint Timegate = 0x1A03;
        const uint JudgmentCrystal = 0x1A04;
        const uint Inception = 0x1A08;
        const uint SummonAlexander = 0x1A0A;
        const uint VoidOfRepentance = 0x1A0E;

        return new Fight(587, FightGroup.Alexander, "Alexander - The Soul of the Creator (Savage)")
        {
            Phases =
            [
                new(1, "Alexander Prime"),
                new(2, "The General's Wing, Might and Time",
                    Cue.Named(TheGeneralsWing), Cue.Named(TheGeneralsMight), Cue.Named(TheGeneralsTime)),
                new(3, "Temporal Stasis",
                    Cue.GoesOff(DivineJudgmentStarts), Cue.GoesOff(DivineJudgment), Cue.CastStarts(Chronofoil),
                    Cue.CastStarts(TemporalStasis)),
                new(4, "Timegates and Judgment Crystals", Cue.CastStarts(Timegate), Cue.CastStarts(JudgmentCrystal)),
                new(5, "Inception", Cue.CastStarts(Inception)),
                new(6, "Voids of Repentance", Cue.CastStarts(SummonAlexander), Cue.CastStarts(VoidOfRepentance)),
            ],
        };
    }
}
