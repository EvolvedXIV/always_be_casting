using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AlwaysBeCasting.Overlay;
using Dalamud.Interface.GameFonts;
using Lumina.Data;
using Lumina.Data.Files;

namespace AlwaysBeCasting.Game;

/// <summary>
/// The characters of the game's fonts, read from the player's install in the background: pictures, at every size the game has
/// them (<see cref="LetterCut"/>). Only the plain ones (ASCII), which is all the overlay writes.
/// </summary>
internal static class GameLetters
{
    /// <summary>
    /// Each font's files, from the smallest, and how far left of the pen their pictures start: they have empty columns there
    /// (Dalamud's <see cref="GameFontFamilyAndSize"/> has both).
    /// </summary>
    private static readonly Dictionary<GameFontFamily, (string File, int Left)[]> Files = new()
    {
        [GameFontFamily.Axis] = [("AXIS_96", -1), ("AXIS_12", -1), ("AXIS_14", -1), ("AXIS_18", -1), ("AXIS_36", -4)],
        [GameFontFamily.Jupiter] = [("Jupiter_16", -1), ("Jupiter_20", -1), ("Jupiter_23", -1), ("Jupiter_46", -2)],
        [GameFontFamily.Meidinger] = [("Meidinger_16", -1), ("Meidinger_20", -1), ("Meidinger_40", -4)],
        [GameFontFamily.MiedingerMid] =
            [("MiedingerMid_10", -1), ("MiedingerMid_12", -1), ("MiedingerMid_14", -1), ("MiedingerMid_18", -1), ("MiedingerMid_36", -2)],
        [GameFontFamily.TrumpGothic] = [("TrumpGothic_184", -1), ("TrumpGothic_23", -1), ("TrumpGothic_34", -1), ("TrumpGothic_68", -3)],
    };

    /// <summary>What the overlay writes: a font's size that lacks some of it isn't used.</summary>
    private static readonly char[] Needed =
        [.. "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 +.,:()"];

    private static Task<Dictionary<GameFontFamily, LetterCut[]>>? reading;

    /// <summary>
    /// Whether they are there (or can't be read: <see cref="Of"/> has none then). The first call starts reading them; from the
    /// game's thread only.
    /// </summary>
    public static bool Ready => (reading ??= Task.Run(Read)).IsCompleted;

    /// <summary>A font at the sizes the game has it, from the smallest; none when they couldn't be read.</summary>
    public static IReadOnlyList<LetterCut> Of(GameFontFamily family) =>
        Ready && reading!.IsCompletedSuccessfully ? reading.Result.GetValueOrDefault(family) ?? [] : [];

    private static Dictionary<GameFontFamily, LetterCut[]> Read()
    {
        // The fonts share a few textures: each is opened once.
        var textures = new Dictionary<int, TexFile>();
        TexFile Texture(int index) =>
            textures.TryGetValue(index, out var open) ? open : textures[index] = Open<TexFile>($"font{index + 1}.tex");

        var fonts = new Dictionary<GameFontFamily, LetterCut[]>();
        foreach (var (family, files) in Files) {
            try {
                fonts[family] = files.Select(f => ReadCut(new FdtReader(Open<FileResource>($"{f.File}.fdt").Data), f.Left, Texture))
                    .OfType<LetterCut>().ToArray();
            }
            catch (Exception e) {
                // The overlay is written in Dalamud's font then.
                Service.Log.Warning(e, $"Could not read the game's font {family}");
            }
        }

        return fonts;
    }

    private static T Open<T>(string file) where T : FileResource =>
        Service.DataManager.GetFile<T>("common/font/" + file) ?? throw new FileNotFoundException($"The game has no common/font/{file}");

    /// <summary>
    /// A font at one size. Its table says where each character's picture is: in which texture, at which place on it, and in
    /// which of its four channels, as each holds pictures of its own. Null when it lacks some of what the overlay writes.
    /// </summary>
    private static LetterCut? ReadCut(FdtReader font, int left, Func<int, TexFile> texture)
    {
        static bool IsPlain(int character) => character is >= ' ' and <= '~';

        var letters = new Dictionary<char, Letter>();
        foreach (var entry in font.Glyphs.Where(g => IsPlain(g.CharInt))) {
            var from = texture(entry.TextureFileIndex);
            var ink = new byte[entry.BoundingWidth * entry.BoundingHeight];
            for (var y = 0; y < entry.BoundingHeight; y++) {
                for (var x = 0; x < entry.BoundingWidth; x++) {
                    ink[y * entry.BoundingWidth + x] = from.ImageData[
                        ((entry.TextureOffsetY + y) * from.Header.Width + entry.TextureOffsetX + x) * 4 + entry.TextureChannelByteIndex];
                }
            }

            letters[(char)entry.CharInt] =
                new Letter(ink, entry.BoundingWidth, entry.BoundingHeight, left, entry.CurrentOffsetY, entry.AdvanceWidth).Trimmed();
        }

        var kerning = font.Distances.Where(d => d.RightOffset != 0 && IsPlain(d.LeftInt) && IsPlain(d.RightInt))
            .GroupBy(d => ((char)d.LeftInt, (char)d.RightInt)).ToDictionary(g => g.Key, g => (int)g.First().RightOffset);

        // Its size is in points.
        return Needed.All(letters.ContainsKey) ? new LetterCut(font.FontHeader.Size * 4 / 3, letters, kerning) : null;
    }
}
