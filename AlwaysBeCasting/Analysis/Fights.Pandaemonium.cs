namespace AlwaysBeCasting.Analysis;

/// <summary>Pandæmonium (Savage): Asphodelos, Abyssos and Anabaseios.</summary>
public static partial class Fights
{
    private static Fight[] Pandaemonium() =>
    [
        new(1003, FightGroup.Pandaemonium, "Asphodelos: The First Circle (Savage)"),
        new(1005, FightGroup.Pandaemonium, "Asphodelos: The Second Circle (Savage)"),
        TheThirdCircle(),
        TheFourthCircle(),
        new(1082, FightGroup.Pandaemonium, "Abyssos: The Fifth Circle (Savage)"),
        new(1084, FightGroup.Pandaemonium, "Abyssos: The Sixth Circle (Savage)"),
        new(1086, FightGroup.Pandaemonium, "Abyssos: The Seventh Circle (Savage)"),
        TheEighthCircle(),
        new(1148, FightGroup.Pandaemonium, "Anabaseios: The Ninth Circle (Savage)"),
        new(1150, FightGroup.Pandaemonium, "Anabaseios: The Tenth Circle (Savage)"),
        new(1152, FightGroup.Pandaemonium, "Anabaseios: The Eleventh Circle (Savage)"),
        TheTwelfthCircle(),
    ];

    private static Fight TheThirdCircle()
    {
        const uint Phoinix = 0x353F;
        const uint SmallSunbird = 0x3541;
        const uint LargeSunbird = 0x3543;
        const uint DeadRebirth = 0x66E4;

        return new Fight(1007, FightGroup.Pandaemonium, "Asphodelos: The Third Circle (Savage)")
        {
            Phases =
            [
                new(1, "Phoinix"),
                new(2, "Sunbirds", Cue.Appears(SmallSunbird), Cue.Appears(LargeSunbird)),
                new(3, "Phoinix again", Cue.CastStarts(DeadRebirth)) { AfterPrevious = [Cue.Appears(Phoinix)] },
            ],
        };
    }

    private static Fight TheFourthCircle()
    {
        const uint HesperosTransformed = 0x3600;
        const uint SearingStream = 0x6A2D;
        const uint AkanthaiAct1 = 0x6A0C;

        return new Fight(1009, FightGroup.Pandaemonium, "Asphodelos: The Fourth Circle (Savage)")
        {
            Phases =
            [
                new(1, "Hesperos"),
                new(2, "Hesperos, transformed",
                    Cue.Appears(HesperosTransformed), Cue.CastStarts(SearingStream), Cue.CastStarts(AkanthaiAct1))
                {
                    OwnPull = true,
                },
            ],
        };
    }

    private static Fight TheEighthCircle()
    {
        const uint HephaistosTransformed = 0x3AE5;
        const uint Aioniopyr = 0x79DF;

        return new Fight(1088, FightGroup.Pandaemonium, "Abyssos: The Eighth Circle (Savage)")
        {
            Phases =
            [
                new(1, "Hephaistos"),
                new(2, "Hephaistos, transformed", Cue.Appears(HephaistosTransformed), Cue.CastStarts(Aioniopyr)) { OwnPull = true },
            ],
        };
    }

    private static Fight TheTwelfthCircle()
    {
        const uint PallasAthena = 0x3F35;
        const uint Ultima = 0x8682;

        return new Fight(1154, FightGroup.Pandaemonium, "Anabaseios: The Twelfth Circle (Savage)")
        {
            Phases =
            [
                new(1, "Athena"),
                new(2, "Pallas Athena", Cue.Appears(PallasAthena), Cue.CastStarts(Ultima)) { OwnPull = true },
            ],
        };
    }
}
