namespace AlwaysBeCasting.Analysis;

/// <summary>Omega (Savage): Deltascape, Sigmascape and Alphascape.</summary>
public static partial class Fights
{
    private static Fight[] Omega() =>
    [
        new(695, FightGroup.Omega, "Deltascape V1.0 (Savage)"),
        new(696, FightGroup.Omega, "Deltascape V2.0 (Savage)"),
        new(697, FightGroup.Omega, "Deltascape V3.0 (Savage)"),
        Deltascape4(),
        Sigmascape1(),
        new(753, FightGroup.Omega, "Sigmascape V2.0 (Savage)"),
        new(754, FightGroup.Omega, "Sigmascape V3.0 (Savage)"),
        Sigmascape4(),
        new(802, FightGroup.Omega, "Alphascape V1.0 (Savage)"),
        Alphascape2(),
        Alphascape3(),
        Alphascape4(),
    ];

    /// <summary>Exdeath's Blizzard III after a Dualcast freezes whoever isn't moving. His Fire III then is Pyretic's.</summary>
    private static Fight Deltascape4()
    {
        const uint NeoExdeath = 6055;
        const uint Almagest = 0x2417;
        const uint BlizzardIII = 0x23FC;

        return new Fight(698, FightGroup.Omega, "Deltascape V4.0 (Savage)")
        {
            Phases =
            [
                new(1, "Exdeath"),
                new(2, "Neo Exdeath", Cue.Named(NeoExdeath), Cue.CastStarts(Almagest)) { OwnPull = true },
            ],
            Stops = [new("Blizzard III", BlizzardIII, BlizzardIII) { Moving = true }],
            Notes =
            [
                "Healers and casters: the end of the Blizzard III that freezes you if you stand still isn't measured, since you " +
                "must be moving.",
            ],
        };
    }

    /// <summary>The train leaves the group with the ghosts aboard, then comes back.</summary>
    private static Fight Sigmascape1()
    {
        const uint TakesThemAboard = 0x28A7;
        const uint DiabolicChimney = 0x28B3;
        const uint LetsThemOff = 0x28A8;

        return new Fight(752, FightGroup.Omega, "Sigmascape V1.0 (Savage)")
        {
            Phases =
            [
                new(1, "Phantom Train"),
                new(2, "Aboard the train", Cue.GoesOff(TakesThemAboard), Cue.GoesOff(DiabolicChimney)),
                new(3, "Phantom Train again", Cue.GoesOff(LetsThemOff)),
            ],
        };
    }

    /// <summary>Kefka keeps his name for the second, so only what he does tells it: his attack comes first.</summary>
    private static Fight Sigmascape4()
    {
        const uint Attack = 0x28EC;
        const uint HeartlessAngel = 0x28FA;
        const uint Forsaken = 0x28E9;

        return new Fight(755, FightGroup.Omega, "Sigmascape V4.0 (Savage)")
        {
            Phases =
            [
                new(1, "Kefka"),
                new(2, "God Kefka", Cue.GoesOff(Attack), Cue.CastStarts(HeartlessAngel), Cue.CastStarts(Forsaken)) { OwnPull = true },
            ],
        };
    }

    private static Fight Alphascape2()
    {
        const uint AncientDragon = 7645;
        const uint FrostBreath = 0x33F1;
        const uint DarkWave = 0x341A;
        const uint Touchdown = 0x31BB;

        return new Fight(803, FightGroup.Omega, "Alphascape V2.0 (Savage)")
        {
            Phases =
            [
                new(1, "Midgardsormr"),
                new(2, "Ancient Dragons", Cue.Named(AncientDragon), Cue.GoesOff(FrostBreath), Cue.CastStarts(DarkWave)),
                new(3, "Midgardsormr again", Cue.GoesOff(Touchdown)),
            ],
        };
    }

    private static Fight Alphascape3()
    {
        const uint ProgramLoop = 0x3251;
        const uint Executable = 0x3626;
        const uint DeltaAttack = 0x325B;
        const uint UpdateProgram = 0x36FC;

        return new Fight(804, FightGroup.Omega, "Alphascape V3.0 (Savage)")
        {
            Phases =
            [
                new(1, "Omega"),
                new(2, "Level Checkers", Cue.CastStarts(ProgramLoop), Cue.CastStarts(Executable)),
                new(3, "Delta Attack", Cue.CastStarts(DeltaAttack)),
                new(4, "Update Program", Cue.CastStarts(UpdateProgram)),
            ],
        };
    }

    /// <summary>
    /// Something named Omega takes part in the first too, so its name doesn't tell the second: its attack comes first.
    /// </summary>
    private static Fight Alphascape4()
    {
        const uint Attack = 0x3380;
        const uint TargetAnalysis = 0x336C;

        return new Fight(805, FightGroup.Omega, "Alphascape V4.0 (Savage)")
        {
            Phases =
            [
                new(1, "Omega-M and Omega-F"),
                new(2, "Omega", Cue.GoesOff(Attack), Cue.CastStarts(TargetAnalysis)) { OwnPull = true },
            ],
        };
    }
}
