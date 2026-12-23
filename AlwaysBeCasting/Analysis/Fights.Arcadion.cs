namespace AlwaysBeCasting.Analysis;

/// <summary>The Arcadion (Savage): Light-heavyweight, Cruiserweight and Heavyweight.</summary>
public static partial class Fights
{
    private static Fight[] Arcadion() =>
    [
        new(1226, FightGroup.Arcadion, "AAC Light-heavyweight M1 (Savage)"),
        new(1228, FightGroup.Arcadion, "AAC Light-heavyweight M2 (Savage)"),
        new(1230, FightGroup.Arcadion, "AAC Light-heavyweight M3 (Savage)"),
        LightHeavyweight4(),
        new(1257, FightGroup.Arcadion, "AAC Cruiserweight M1 (Savage)"),
        Cruiserweight2(),
        Cruiserweight3(),
        Cruiserweight4(),
        Heavyweight1(),
        Heavyweight2(),
        new(1325, FightGroup.Arcadion, "AAC Heavyweight M3 (Savage)"),
        Heavyweight4(),
    ];

    private static Fight LightHeavyweight4()
    {
        const uint WickedThunderTransformed = 0x43AE;
        const uint Cannonbolt = 0x98D0;
        const uint CrossTailSwitch = 0x95F2;

        return new Fight(1232, FightGroup.Arcadion, "AAC Light-heavyweight M4 (Savage)")
        {
            Phases =
            [
                new(1, "Wicked Thunder"),
                new(2, "Wicked Thunder, transformed",
                    Cue.GoesOff(Cannonbolt), Cue.Appears(WickedThunderTransformed), Cue.CastStarts(CrossTailSwitch)),
            ],
        };
    }

    /// <summary>Sugar Riot can be attacked throughout.</summary>
    private static Fight Cruiserweight2()
    {
        const uint Mu = 0x47A7;
        const uint Yan = 0x47A8;
        const uint SoulSugar = 0xA6A5;
        const uint LivePainting = 0xA6A6;
        const uint SingleStyle = 0x9A3D;
        const uint Sugarscape = 0xA663;

        return new Fight(1259, FightGroup.Arcadion, "AAC Cruiserweight M2 (Savage)")
        {
            Phases =
            [
                new(1, "Sugar Riot"),
                new(2, "Sugar Riot and her paintings",
                    Cue.CastStarts(SoulSugar), Cue.CastStarts(LivePainting), Cue.Appears(Mu), Cue.Appears(Yan)),
                new(3, "Sugar Riot again", Cue.CastStarts(SingleStyle), Cue.CastStarts(Sugarscape)),
            ],
        };
    }

    /// <summary>Two attacks throw the group into the next arena; the boss is gone for 15 s, then 17 s.</summary>
    private static Fight Cruiserweight3()
    {
        const uint NeoBombarianSpecial = 0xA57C;
        const uint GrapplingIvy = 0xA57D;
        const uint Powerslam = 0xA59E;

        return new Fight(1261, FightGroup.Arcadion, "AAC Cruiserweight M3 (Savage)")
        {
            Phases =
            [
                new(1, "First arena"),
                new(2, "Second arena", Cue.GoesOff(NeoBombarianSpecial), Cue.GoesOff(GrapplingIvy)),
                new(3, "Third arena", Cue.GoesOff(Powerslam)),
            ],
        };
    }

    /// <summary>
    /// The players call the boss's second form the second phase: the wolves of the first are part of it. A wolf that dies while
    /// a player still has to be rid of an End debuff at its font wipes the group (guides: hold under a quarter of its HP). Which
    /// wolf a player can't hurt is in their own status (<see cref="StatusRules.CantHurt"/>).
    /// </summary>
    private static Fight Cruiserweight4()
    {
        const uint HowlingBladeTransformed = 0x472E;
        const uint BreaksTheArena = 0xA82D;
        const uint QuakeIII = 0xA45A;

        const uint WolfOfWind = 0x472B;
        const uint WolfOfStone = 0x4731;
        const double LastQuarter = 0.25;
        uint[] ends = [4391, 4392]; // Earthborne End, Windborne End

        return new Fight(1263, FightGroup.Arcadion, "AAC Cruiserweight M4 (Savage)")
        {
            Phases =
            [
                new(1, "Howling Blade"),
                new(2, "Howling Blade on the platforms",
                    Cue.GoesOff(BreaksTheArena), Cue.Appears(HowlingBladeTransformed), Cue.CastStarts(QuakeIII)),
            ],
            KeepAlive = [new(WolfOfWind, LastQuarter) { While = ends }, new(WolfOfStone, LastQuarter) { While = ends }],
            Notes =
            [
                "A wolf under 25% HP doesn't count as an enemy to attack while a player still has Earthborne End or Windborne End, " +
                "since killing it then wipes the group.",
            ],
        };
    }

    private static Fight Heavyweight1()
    {
        const uint VampFatale = 0x4ADF;
        const uint Coffinmaker = 0x4AE0;
        const uint HellInACell = 0xB395;

        return new Fight(1321, FightGroup.Arcadion, "AAC Heavyweight M1 (Savage)")
        {
            Phases =
            [
                new(1, "Vamp Fatale"),
                new(2, "Coffinmaker", Cue.Appears(Coffinmaker)),
                new(3, "Vamp Fatale again", Cue.CastStarts(HellInACell)) { AfterPrevious = [Cue.Appears(VampFatale)] },
            ],
        };
    }

    private static Fight Heavyweight2()
    {
        const uint RedHot = 0x4B57;
        const uint DeepBlue = 0x4B58;
        const uint XtremeSpectacular = 0xB5D9;

        return new Fight(1323, FightGroup.Arcadion, "AAC Heavyweight M2 (Savage)")
        {
            Phases =
            [
                new(1, "Red Hot"),
                new(2, "Deep Blue", Cue.Appears(DeepBlue)),
                new(3, "Red Hot and Deep Blue", Cue.CastStarts(XtremeSpectacular)) { AfterPrevious = [Cue.Appears(RedHot)] },
            ],
        };
    }

    /// <summary>Lindwurm II is there during the first already, but not to fight.</summary>
    private static Fight Heavyweight4()
    {
        const uint LindwurmII = 0x4B02;
        const uint ArcadiaAflame = 0xB528;

        return new Fight(1327, FightGroup.Arcadion, "AAC Heavyweight M4 (Savage)")
        {
            Phases =
            [
                new(1, "Lindwurm"),
                new(2, "Lindwurm II", Cue.Appears(LindwurmII), Cue.CastStarts(ArcadiaAflame)) { OwnPull = true },
            ],
        };
    }
}
