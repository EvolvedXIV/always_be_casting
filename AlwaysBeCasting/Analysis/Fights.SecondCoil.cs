namespace AlwaysBeCasting.Analysis;

/// <summary>The Second Coil of Bahamut (Savage).</summary>
/// <remarks>
/// Public timelines only know the normal version. The sheets have a second set of its actions, with the same names in the
/// same order, which must be the savage version's; not seen in a log yet, so both ids are cues (the normal one first).
/// </remarks>
public static partial class Fights
{
    private static Fight[] SecondCoil() => [Turn6(), Turn7(), Turn8(), Turn9()];

    private static Cue[] Casts(uint normal, uint savage) => [Cue.CastStarts(normal), Cue.CastStarts(savage)];

    private static Cue[] Effects(uint normal, uint savage) => [Cue.GoesOff(normal), Cue.GoesOff(savage)];

    /// <summary>The first turn has a few enemies to fight before the boss, as the next two.</summary>
    private static Fight Turn6()
    {
        const uint Rafflesia = 2609;

        // Anyone who does anything as it ends dies.
        const uint BlightedBouquet = 0x79D;
        const uint BlightedBouquetSavage = 0x9BD;

        return new Fight(380, FightGroup.SecondCoil, "The Second Coil of Bahamut (Savage) - Turn 1")
        {
            Phases =
            [
                new(1, "Rafflesia", Cue.Named(Rafflesia)),
                new(2, "Blighted Bouquet", Casts(BlightedBouquet, BlightedBouquetSavage)),
                new(3, "Leafstorm and Swarm", [.. Casts(0x79E, 0x9BE), .. Effects(0x7A0, 0x9C1)]),
            ],
            Stops =
            [
                new("Blighted Bouquet", BlightedBouquet, BlightedBouquet),
                new("Blighted Bouquet", BlightedBouquetSavage, BlightedBouquetSavage),
            ],
            Notes = ["The end of Blighted Bouquet isn't measured, since you must not act."],
        };
    }

    private static Fight Turn7()
    {
        const uint Melusine = 2610;
        const uint LamiaProsector = 2626;

        return new Fight(381, FightGroup.SecondCoil, "The Second Coil of Bahamut (Savage) - Turn 2")
        {
            Phases =
            [
                new(1, "Melusine", Cue.Named(Melusine)),
                new(2, "Cursed Shriek", Effects(0x7AF, 0x9D2)),
                new(3, "Red Lotus Blade", Effects(0x7A9, 0x9CC)),

                // From her Prosector on: Sacrifice, Frenzy, Petrifaction, Venomous Tail.
                new(4, "Lamia Prosector and Venomous Tail",
                [
                    Cue.Named(LamiaProsector),
                    .. Effects(0x86E, 0x9E1), .. Effects(0x86D, 0x9E0), .. Casts(0x7B1, 0x9D4), .. Casts(0x7B2, 0x9D5),
                ]),
            ],
        };
    }

    private static Fight Turn8()
    {
        const uint TheAvatar = 2611;

        return new Fight(382, FightGroup.SecondCoil, "The Second Coil of Bahamut (Savage) - Turn 3")
        {
            Phases =
            [
                new(1, "The Avatar", Cue.Named(TheAvatar)),

                // Inertia Stream, Ballistic Missile, Brainjack.
                new(2, "Brainjack", [.. Effects(0x7C9, 0x9EE), .. Casts(0x7CA, 0x9EF), .. Effects(0x7C3, 0x9E8)]),
                new(3, "Allagan Field", Casts(0x7C4, 0x9E9)),
            ],
        };
    }

    private static Fight Turn9()
    {
        const uint DalamudSpawn = 2634;
        const uint DalamudFragment = 2638;

        return new Fight(383, FightGroup.SecondCoil, "The Second Coil of Bahamut (Savage) - Turn 4")
        {
            Phases =
            [
                new(1, "Nael deus Darnus"),

                // The golems, and the meteors they come from.
                new(2, "Golems", [Cue.Named(DalamudSpawn), Cue.Named(DalamudFragment), .. Effects(0x7EB, 0xA11)]),

                // Megaflare, Heavensfall (hers, then Ragnarok's).
                new(3, "Heavensfall", [.. Effects(0x7E7, 0xA0D), .. Casts(0x83B, 0xA28), .. Effects(0x7E4, 0xA0A)]),
                new(4, "Bahamut's Favor", Casts(0x7E6, 0xA0C)),
            ],
        };
    }
}
