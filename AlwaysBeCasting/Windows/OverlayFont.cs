using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Game;
using AlwaysBeCasting.Overlay;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.FontIdentifier;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The font of one of the overlay's texts, sharp at any size and growing with the overlay without a jump: the game's letters
/// made for the size it is drawn at (<see cref="LetterSheet"/>). A font that isn't the game's (the player's own choice for
/// Dalamud) goes through ImGui (<see cref="SharpFont"/>), as does one of the game's that couldn't be read.
/// </summary>
/// <param name="family">Which of the game's fonts; null for one that isn't the game's.</param>
internal sealed class OverlayFont(Func<GameFontFamily?> family) : IDisposable
{
    /// <summary>How many words are kept laid out: far more than the overlay ever shows at once.</summary>
    private const int MostLines = 200;

    private readonly SharpFont other = new();

    /// <summary>The characters asked for so far: only those are made. A new time's digits are there from the start.</summary>
    private readonly HashSet<char> characters = [.. "0123456789.:+()s "];

    /// <summary>The words drawn at this size so far: they come back every frame, and several times in each for a glow.</summary>
    private readonly Dictionary<string, (PlacedLetter[] Letters, float Width)> lines = [];

    /// <summary>The game's font at its sizes; none for another.</summary>
    private IReadOnlyList<LetterCut> cuts = [];
    private LetterSheet? sheet;
    private IDalamudTextureWrap? texture;

    /// <summary>One of the game's own fonts.</summary>
    public static OverlayFont Game(GameFontFamily family) => new(() => family);

    /// <summary>The font of Dalamud's windows: the game's Axis, unless the player picked another in Dalamud's settings.</summary>
    public static OverlayFont Dalamuds() => new(() =>
        (Service.PluginInterface.UiBuilder.DefaultFontSpec as SingleFontSpec)?.FontId switch
        {
            GameFontAndFamilyId game => game.GameFontFamily,
            DalamudDefaultFontAndFamilyId => GameFontFamily.Axis,
            _ => null,
        });

    /// <summary>How big it is drawn, in pixels on the screen.</summary>
    public float Size { get; private set; } = 16;

    /// <summary>How high its digits are.</summary>
    public float DigitHeight { get; private set; } = 10;

    /// <summary>Sets its size for what is drawn next. Once a frame.</summary>
    public void Use(float size)
    {
        cuts = family() is { } known ? GameLetters.Of(known) : [];
        if (cuts.Count == 0) {
            Size = size;
            lines.Clear();
            using var pushed = other.Push(size);
            DigitHeight = Zero(size).Height;
            return;
        }

        // Exactly one of the font's own sizes when it comes to that: its pictures are the sharpest there.
        Size = cuts.FirstOrDefault(c => MathF.Abs(c.Size - size) < 0.02f)?.Size ?? size;
        DigitHeight = cuts[^1].DigitHeight * Size / cuts[^1].Size;
        if (sheet is null || sheet.Size != Size || sheet.Cuts != cuts) {
            Make();
        }
    }

    public float Width(string words)
    {
        if (Line(words) is { } line) {
            return line.Width;
        }

        using var pushed = other.Push(Size);
        return ImGui.CalcTextSize(words).X * Size / ImGui.GetFontSize();
    }

    /// <summary>Draws words at one or more places: around where they go, for a glow.</summary>
    /// <param name="at">Where they go: their start, on the line they stand on.</param>
    /// <param name="around">The places, from there.</param>
    /// <param name="apart">How much further apart those are.</param>
    /// <param name="stretch">How much bigger the words are for a moment: that is the graphics card's work.</param>
    public void Draw(
        ImDrawListPtr drawList, string words, Vector2 at, uint ink, ReadOnlySpan<Vector2> around, float apart, float stretch)
    {
        if (Line(words) is not { } line) {
            using var pushed = other.Push(Size);
            var font = ImGui.GetFont();
            var corner = at - new Vector2(0, Zero(Size).Bottom * stretch);
            foreach (var offset in around) {
                // ImGui would round its places down.
                var place = corner + offset * apart;
                drawList.AddText(font, Size * stretch, new Vector2(MathF.Round(place.X), MathF.Round(place.Y)), ink, words);
            }

            return;
        }

        drawList.PushTextureID(texture!.Handle);
        drawList.PrimReserve(6 * line.Letters.Length * around.Length, 4 * line.Letters.Length * around.Length);
        foreach (var offset in around) {
            var start = at + offset * apart;
            foreach (var letter in line.Letters) {
                var min = start + new Vector2(letter.X, letter.Y) * stretch;
                drawList.PrimRectUV(
                    min, min + new Vector2(letter.Width, letter.Height) * stretch, new Vector2(letter.U0, letter.V0),
                    new Vector2(letter.U1, letter.V1), ink);
            }
        }

        drawList.PopTextureID();
    }

    public void Dispose()
    {
        other.Dispose();
        texture?.Dispose();
        texture = null;
        sheet = null;
    }

    /// <summary>Words laid out in the game's font; null when it isn't one, or lacks one of their characters.</summary>
    private (PlacedLetter[] Letters, float Width)? Line(string words)
    {
        if (lines.TryGetValue(words, out var line)) {
            return line;
        }

        if (cuts.Count == 0 || !words.All(cuts[^1].Letters.ContainsKey)) {
            return null;
        }

        if (!words.All(sheet!.Has)) {
            characters.UnionWith(words);
            Make();
        }

        if (lines.Count == MostLines) {
            lines.Clear();
        }

        return lines[words] = (sheet.Place(words), sheet.Measure(words));
    }

    /// <summary>Makes the letters at this size, on a texture.</summary>
    private void Make()
    {
        sheet = new LetterSheet(cuts, Size, characters);
        lines.Clear();
        var pixels = new byte[sheet.Ink.Length * 4];
        for (var i = 0; i < sheet.Ink.Length; i++) {
            pixels.AsSpan(i * 4, 3).Fill(255);
            pixels[i * 4 + 3] = sheet.Ink[i];
        }

        // Dalamud frees the old one only when the frame it may have been drawn in is done.
        texture?.Dispose();
        texture = Service.TextureProvider.CreateFromRaw(
            RawImageSpecification.Rgba32(sheet.Width, sheet.Height), pixels, "Always Be Casting overlay text");
    }

    /// <summary>Where the current font's zero is when it is drawn at a size: how high it is, and its lower end from its top.</summary>
    private static unsafe (float Height, float Bottom) Zero(float size)
    {
        var font = ImGui.GetFont();
        var zero = font.FindGlyphNoFallback('0');
        var scale = size / font.FontSize;
        return zero is null ? (0.7f * size, 0.9f * size) : ((zero->Y1 - zero->Y0) * scale, zero->Y1 * scale);
    }
}
