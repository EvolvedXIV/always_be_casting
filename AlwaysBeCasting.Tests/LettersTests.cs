using System;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Overlay;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class LettersTests
{
    /// <summary>In these fonts the characters stand 40 pixels under the top of the line.</summary>
    private const int Line = 40;

    /// <summary>A block of ink, its picture a pixel right of the pen and as high as the line, as the game's are.</summary>
    private static Letter Block(int width, int height, int advance)
    {
        var ink = new byte[width * (Line + 10)];
        ink.AsSpan((Line - height) * width, height * width).Fill(255);
        return new Letter(ink, width, Line + 10, 1, 0, advance);
    }

    /// <summary>An upright stroke, as in most letters, with grey edges in the font's own picture.</summary>
    private static Letter Stroke(int width, int height)
    {
        var ink = new byte[(width + 2) * height];
        for (var y = 0; y < height; y++) {
            for (var x = 0; x < width + 2; x++) {
                ink[y * (width + 2) + x] = x == 0 || x == width + 1 ? (byte)85 : (byte)255;
            }
        }

        return new Letter(ink, width + 2, height, 2, Line - height, width + 6);
    }

    private static LetterCut Font(float size, params (char, Letter)[] letters) =>
        new(size, letters.ToDictionary(l => l.Item1, l => l.Item2), new Dictionary<(char, char), int> { [('0', '1')] = -3 });

    private static readonly LetterCut Big =
        Font(48, ('0', Block(20, 30, 24)), ('1', Stroke(4, 30)), (' ', new Letter([], 0, 0, 0, 0, 12)));

    private static PlacedLetter[] Place(LetterSheet sheet, string words) => sheet.Place(words);

    /// <summary>A placed letter's picture on the sheet.</summary>
    private static byte[,] Picture(LetterSheet sheet, PlacedLetter letter)
    {
        var (x0, y0) = ((int)MathF.Round(letter.U0 * sheet.Width), (int)MathF.Round(letter.V0 * sheet.Height));
        var picture = new byte[letter.Height, letter.Width];
        for (var y = 0; y < letter.Height; y++) {
            for (var x = 0; x < letter.Width; x++) {
                picture[y, x] = sheet.Ink[(y0 + y) * sheet.Width + x0 + x];
            }
        }

        return picture;
    }

    private static float Measure(float size, string words, params LetterCut[] cuts) => new LetterSheet(cuts, size, words).Measure(words);

    private static double InkOf(LetterSheet sheet, string words) =>
        Place(sheet, words).Sum(l => Picture(sheet, l).Cast<byte>().Sum(b => (double)b)) / 255;

    [Fact]
    public void AtTheFontsOwnSizeItsPicturesAreTakenAsTheyAre()
    {
        var sheet = new LetterSheet([Big], 48, "01 ");
        var places = Place(sheet, "0 1");
        Assert.Equal(2, places.Length);
        Assert.Equal((1, -Line, 20, Line + 10), (places[0].X, places[0].Y, places[0].Width, places[0].Height));
        Assert.Equal((24 + 12 + 2, -30), (places[1].X, places[1].Y));
        Assert.Equal(Big.Letters['0'].Ink, Picture(sheet, places[0]).Cast<byte>());
        Assert.Equal(Big.Letters['1'].Ink, Picture(sheet, places[1]).Cast<byte>());
    }

    [Fact]
    public void AThirdOfTheSizeIsAThirdOfTheBlockWithSharpEdges()
    {
        // From 1 to 21 and 30 high: a third is from 0.33 to 7 and 10 high, down to the line.
        var sheet = new LetterSheet([Big], 16, "0");
        var place = Assert.Single(Place(sheet, "0"));
        var picture = Picture(sheet, place);
        byte At(int x, int y) => picture[y - place.Y, x - place.X];
        for (var y = -10; y < 0; y++) {
            for (var x = 1; x < 7; x++) {
                Assert.InRange(At(x, y), 250, 255);
            }

            Assert.InRange(At(0, y), 100, 230);
            Assert.Equal(0, At(7, y));
            Assert.Equal(0, At(-1, y));
        }

        Assert.All(Enumerable.Range(0, 7), x => Assert.Equal((0, 0), (At(x, 0), At(x, -11))));
    }

    [Fact]
    public void AStrokeStaysBrightWhenItGetsThin()
    {
        // Four pixels and two grey ones at 48: about 1.6 at 16, somewhere between two pixels.
        for (var size = 14f; size < 30; size += 0.37f) {
            var sheet = new LetterSheet([Big], size, "1");
            foreach (var words in (string[])["1", "11", "111"]) {
                var picture = Picture(sheet, Place(sheet, words)[^1]);
                Assert.InRange(picture.Cast<byte>().Max(), 185, 255);
            }
        }
    }

    [Fact]
    public void WordsGrowSmoothlyWithTheirSize()
    {
        // The Size slider goes in hundredths: no step may show, neither in how wide words are nor in how much ink they have.
        const string words = "0101 10";
        double? before = null;
        for (var size = 8f; size < 100; size *= 1.01f) {
            Assert.Equal(Measure(48, words, Big) * size / 48, Measure(size, words, Big), 2);
            if (Math.Abs(size - 48) < 0.3f) {
                continue;
            }

            var ink = Math.Sqrt(InkOf(new LetterSheet([Big], size, words), words));
            Assert.InRange(ink / (before ?? ink / 1.01), 0.985, 1.035);
            before = ink;
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(17.3)]
    [InlineData(23.2)]
    [InlineData(61)]
    public void LettersStandWhereTheirSizeSays(double size)
    {
        // Each at the nearest quarter of a pixel: their middles are as far apart as in the font.
        var scale = size / 48;
        var sheet = new LetterSheet([Big], (float)size, "0");
        double Middle(PlacedLetter letter)
        {
            var picture = Picture(sheet, letter);
            var (sum, weight) = (0.0, 0.0);
            for (var x = 0; x < letter.Width; x++) {
                var ink = picture[letter.Height / 2, x];
                (sum, weight) = (sum + ink * (letter.X + x + 0.5), weight + ink);
            }

            return sum / weight;
        }

        var places = Place(sheet, "00000000");
        for (var i = 0; i < places.Length; i++) {
            Assert.InRange(Middle(places[i]) - (i * 24 + 11) * scale, -0.2, 0.2);
        }
    }

    [Fact]
    public void KerningBringsTwoLettersCloser()
    {
        Assert.Equal(24 + 10, Measure(48, "10", Big));
        Assert.Equal(24 + 10 - 3, Measure(48, "01", Big));
        Assert.Equal((24 + 10 - 3) / 2f, Measure(24, "01", Big), 4);
    }

    [Fact]
    public void WordsAreAsWideAsTheFontsOwnAtItsSizesAndDontJumpThere()
    {
        // At 16 its zero is wider than a third of the one at 48, in whole pixels.
        var small = Font(16, ('0', Block(7, 10, 9)));
        Assert.Equal(9 * 4, Measure(16, "0000", small, Big), 4);
        Assert.Equal(24 * 4, Measure(48, "0000", small, Big), 4);
        Assert.Equal((9f / 16 + 24f / 48) / 2 * 32 * 4, Measure(32, "0000", small, Big), 4);
        Assert.Equal(9 * 4 / 2f, Measure(8, "0000", small, Big), 4);
        Assert.Equal(24 * 4 * 2, Measure(96, "0000", small, Big), 4);
        for (var size = 8f; size < 100; size += 0.16f) {
            Assert.InRange(Measure(size + 0.16f, "0000", small, Big) - Measure(size, "0000", small, Big), 0.25, 0.4);
        }

        // Its own pictures there, the biggest's anywhere else.
        Assert.Equal(small.Letters['0'].Ink, Picture(new LetterSheet([small, Big], 16, "0"), Place(new LetterSheet([small, Big], 16, "0"), "0")[0]).Cast<byte>());
        Assert.Equal(new LetterSheet([Big], 16.1f, "0").Ink, new LetterSheet([small, Big], 16.1f, "0").Ink);
    }

    [Fact]
    public void WhatTheFontLacksIsLeftOut()
    {
        var sheet = new LetterSheet([Big], 20, "01?é");
        Assert.True(sheet.Has('0'));
        Assert.False(sheet.Has('?'));
        Assert.False(sheet.Has('é'));
        Assert.Equal(2, Place(sheet, "0?é1").Length);
        Assert.Empty(Place(sheet, ""));

        // Asked for but not among those made: it isn't drawn, only the room for it is there.
        Assert.False(new LetterSheet([Big], 20, "0").Has('1'));
        Assert.Single(Place(new LetterSheet([Big], 20, "0"), "01"));
    }

    [Fact]
    public void ABiggerPictureKeepsItsEdgesSharp()
    {
        // Three times as big, an edge would take three pixels.
        var sheet = new LetterSheet([Big], 144, "0");
        var place = Assert.Single(Place(sheet, "0"));
        var picture = Picture(sheet, place);
        var row = Enumerable.Range(0, place.Width).Select(x => (int)picture[-45 - place.Y, x]).ToList();
        Assert.InRange(row.Count(ink => ink is > 12 and < 243), 0, 2);
        Assert.InRange(row.Sum() / 255.0, 59, 61);
    }

    [Fact]
    public void TheLineIsUnderTheZeroWhateverThePicturesPlace()
    {
        // The same zero, its picture as high as the line or no higher than its ink.
        var tight = new Letter([.. Enumerable.Repeat((byte)255, 20 * 30)], 20, 30, 1, Line - 30, 24);
        Assert.Equal(Line, Big.Baseline);
        Assert.Equal(Line, Font(48, ('0', tight)).Baseline);
        var (high, low) = (Place(new LetterSheet([Big], 48, "0"), "0")[0], Place(new LetterSheet([Font(48, ('0', tight))], 48, "0"), "0")[0]);
        Assert.Equal(high.Y + Line, low.Y + 30);
    }

    [Fact]
    public void APictureIsTrimmedToItsInk()
    {
        // The game's are as high as the line: the same letter, at the same place.
        var trimmed = Big.Letters['0'].Trimmed();
        Assert.Equal((20, 30, 1, Line - 30, 24), (trimmed.Width, trimmed.Height, trimmed.Left, trimmed.Top, trimmed.Advance));
        Assert.All(trimmed.Ink, ink => Assert.Equal(255, ink));

        // They have empty columns on the left. One between two with ink stays.
        var two = new Letter([0, 0, 0, 0, 0, 9, 0, 7, 0, 0, 0, 0], 4, 3, -1, 5, 6).Trimmed();
        Assert.Equal((3, 1, 0, 6), (two.Width, two.Height, two.Left, two.Top));
        Assert.Equal([9, 0, 7], two.Ink);
        Assert.Equal((0, 0, 6), (new Letter(new byte[12], 4, 3, 0, 0, 6).Trimmed() is var none ? none.Width : 1, none.Height, none.Advance));

        foreach (var size in (float[])[16, 23.3f, 70]) {
            var whole = new LetterSheet([Big], size, "0");
            var small = new LetterSheet([Font(48, ('0', trimmed))], size, "0");
            Assert.Equal(InkOf(whole, "0"), InkOf(small, "0"), 1);
            Assert.True(small.Height < whole.Height);
        }
    }

    [Fact]
    public void AZeroWithSoftEdgesIsMeasuredByItsInk()
    {
        var ink = Enumerable.Repeat((byte)255, 12).ToArray();
        (ink[0], ink[1], ink[2]) = (0, 0, 0);
        (ink[3], ink[4], ink[5]) = (51, 102, 51);
        var soft = Font(10, ('0', new Letter(ink, 3, 4, 0, 2, 4)));
        Assert.Equal(2.4f, soft.DigitHeight, 3);
        Assert.Equal(6, soft.Baseline);

        // A last row with hardly any is under the line, where a round letter reaches past it.
        (ink[9], ink[10], ink[11]) = (0, 90, 0);
        Assert.Equal(5, Font(10, ('0', new Letter(ink, 3, 4, 0, 2, 4))).Baseline);

        // In a small size, no row of its thin strokes has more.
        for (var i = 0; i < ink.Length; i++) {
            ink[i] = Math.Min(ink[i], (byte)100);
        }

        Assert.Equal(6, Font(10, ('0', new Letter(ink, 3, 4, 0, 2, 4))).Baseline);
    }
}
