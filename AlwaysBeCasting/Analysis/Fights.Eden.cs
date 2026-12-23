namespace AlwaysBeCasting.Analysis;

/// <summary>Eden (Savage): Eden's Gate, Eden's Verse and Eden's Promise.</summary>
public static partial class Fights
{
    private static Fight[] Eden() =>
    [
        Resurrection(),
        new(854, FightGroup.Eden, "Eden's Gate: Descent (Savage)"),
        new(855, FightGroup.Eden, "Eden's Gate: Inundation (Savage)"),
        Sepulture(),
        new(906, FightGroup.Eden, "Eden's Verse: Fulmination (Savage)"),
        Furor(),
        Iconoclasm(),
        Refulgence(),
        new(946, FightGroup.Eden, "Eden's Promise: Umbra (Savage)"),
        new(947, FightGroup.Eden, "Eden's Promise: Litany (Savage)"),
        new(948, FightGroup.Eden, "Eden's Promise: Anamorphosis (Savage)"),
        Eternity(),
    ];

    private static Fight Resurrection()
    {
        const uint GuardianOfParadise = 8344;
        const uint ParadisalDive = 0x3D91;
        const uint EternalBreath = 0x3D8C;
        const uint ParadiseRegained = 0x44FC;

        return new Fight(853, FightGroup.Eden, "Eden's Gate: Resurrection (Savage)")
        {
            Phases =
            [
                new(1, "Eden Prime"),
                new(2, "Guardians of Paradise", Cue.Named(GuardianOfParadise), Cue.CastStarts(ParadisalDive)),
                new(3, "Eden Prime again", Cue.GoesOff(EternalBreath), Cue.CastStarts(ParadiseRegained)),
            ],
        };
    }

    private static Fight Sepulture()
    {
        const uint TitanMaximum = 8349;
        const uint Orogenesis = 0x4371;

        return new Fight(856, FightGroup.Eden, "Eden's Gate: Sepulture (Savage)")
        {
            Phases =
            [
                new(1, "Titan"),
                new(2, "Titan Maximum", Cue.GoesOff(Orogenesis), Cue.Named(TitanMaximum)),
            ],
        };
    }

    private static Fight Furor()
    {
        const uint Ifrit = 9288;
        const uint Raktapaksa = 9289;
        const uint Touchdown = 0x4C09;
        const uint HatedOfEmbers = 0x4FA0;
        const uint BecomesRaktapaksa = 0x4D55;

        return new Fight(907, FightGroup.Eden, "Eden's Verse: Furor (Savage)")
        {
            Phases =
            [
                new(1, "Garuda"),
                new(2, "Ifrit", Cue.CastStarts(Touchdown), Cue.Named(Ifrit)),
                new(3, "Garuda and Ifrit", Cue.CastStarts(HatedOfEmbers)),
                new(4, "Raktapaksa", Cue.GoesOff(BecomesRaktapaksa), Cue.Named(Raktapaksa)),
            ],
        };
    }

    private static Fight Iconoclasm()
    {
        const uint Blasphemy = 9300;
        const uint Idolatry = 9301;

        // The Idol of Darkness becomes them, then itself again.
        const uint Splits = 0x4D0A;
        const uint EmptyFlood = 0x4C8B;
        const uint Rejoins = 0x4D0B;

        return new Fight(908, FightGroup.Eden, "Eden's Verse: Iconoclasm (Savage)")
        {
            Phases =
            [
                new(1, "The Idol of Darkness"),
                new(2, "Idolatry and Blasphemy", Cue.GoesOff(Splits), Cue.Named(Idolatry), Cue.Named(Blasphemy)),
                new(3, "The Idol of Darkness again", Cue.CastStarts(EmptyFlood), Cue.GoesOff(Rejoins)),
            ],
        };
    }

    private static Fight Refulgence()
    {
        const uint ShatteredWorld = 0x4D74;
        const uint Skyfall = 0x4DAD;
        const uint AkhMorn = 0x4D79;

        return new Fight(909, FightGroup.Eden, "Eden's Verse: Refulgence (Savage)")
        {
            Phases =
            [
                new(1, "Shiva"),
                new(2, "Mothercrystal and aethers", Cue.CastStarts(ShatteredWorld)),
                new(3, "Shiva again", Cue.GoesOff(Skyfall), Cue.CastStarts(AkhMorn)),
            ],
        };
    }

    private static Fight Eternity()
    {
        const uint OracleOfDarkness = 9832;
        const uint HellsJudgment = 0x58EF;

        return new Fight(949, FightGroup.Eden, "Eden's Promise: Eternity (Savage)")
        {
            Phases =
            [
                new(1, "Eden's Promise"),
                new(2, "Oracle of Darkness", Cue.Named(OracleOfDarkness), Cue.CastStarts(HellsJudgment)) { OwnPull = true },
            ],
        };
    }
}
