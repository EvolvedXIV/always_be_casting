using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Overlay;

/// <summary>A character's picture in a font, and where it goes.</summary>
/// <param name="Ink">How much ink each pixel has, 0 to 255, row by row from the top.</param>
/// <param name="Left">From the pen to the picture's left side.</param>
/// <param name="Top">From the top of the line to the picture's.</param>
/// <param name="Advance">From the pen to the next character's.</param>
public sealed record Letter(byte[] Ink, int Width, int Height, int Left, int Top, int Advance)
{
    /// <summary>Without the rows and columns around it that have no ink: the game's pictures are as high as the line.</summary>
    public Letter Trimmed()
    {
        var rows = Enumerable.Range(0, Height).Where(y => RowInk(y) > 0).ToList();
        var columns = Enumerable.Range(0, Width).Where(x => rows.Any(y => Ink[y * Width + x] > 0)).ToList();
        if (rows.Count == 0) {
            return this with { Ink = [], Width = 0, Height = 0 };
        }

        var (top, left) = (rows[0], columns[0]);
        var (height, width) = (rows[^1] + 1 - top, columns[^1] + 1 - left);
        var ink = new byte[width * height];
        for (var y = 0; y < height; y++) {
            Ink.AsSpan((top + y) * Width + left, width).CopyTo(ink.AsSpan(y * width));
        }

        return new Letter(ink, width, height, Left + left, Top + top, Advance);
    }

    /// <summary>The most ink a pixel of a row has, 0 to 1.</summary>
    public float RowInk(int row)
    {
        byte most = 0;
        foreach (var ink in Ink.AsSpan(row * Width, Width)) {
            most = Math.Max(most, ink);
        }

        return most / 255f;
    }
}

/// <summary>A font's characters at one of the sizes it was made at. The game's fonts are pictures, at a few sizes each.</summary>
/// <param name="Size">That size, in pixels.</param>
/// <param name="Kerning">How much closer (below 0) or further two characters stand than their own advance says.</param>
public sealed record LetterCut(float Size, IReadOnlyDictionary<char, Letter> Letters, IReadOnlyDictionary<(char, char), int> Kerning)
{
    /// <summary>How high its zero is: the rows with ink, the soft ones at its ends by how much they have.</summary>
    public float DigitHeight { get; } = Rows(Letters['0']).Sum(r => r.Ink);

    /// <summary>
    /// The line its characters stand on, from the top of a line of text: under its zero's last row, not counting one with less
    /// than half the ink of its others, where it only reaches past the line. In a small size none has much.
    /// </summary>
    public int Baseline { get; } = Rows(Letters['0']).Last(r => r.Ink >= 0.5f * Rows(Letters['0']).Max(o => o.Ink)).Y + 1;

    /// <summary>From a character's pen to the next one's.</summary>
    public int Step(char character, char next) =>
        Letters.TryGetValue(character, out var letter) ? letter.Advance + Kerning.GetValueOrDefault((character, next)) : 0;

    private static IEnumerable<(int Y, float Ink)> Rows(Letter zero) =>
        Enumerable.Range(0, zero.Height).Select(row => (zero.Top + row, zero.RowInk(row)));
}

/// <summary>A character's place among words, and its picture's in the sheet (parts of its width and height).</summary>
/// <param name="X">From where the words start.</param>
/// <param name="Y">From the line they stand on.</param>
public readonly record struct PlacedLetter(int X, int Y, int Width, int Height, float U0, float V0, float U1, float V1);

/// <summary>
/// A font's characters made for one size, whatever it is, on one picture. The graphics card stretching the font's own
/// pictures blurs them, and keeping to the sizes they were made at makes text jump from one to the next as the overlay grows
/// (the user, on 0.1.10.0 and 0.1.10.1). So they are made here from its biggest ones: each pixel weighs what it covers of them
/// (a Lanczos filter, which keeps edges sharp). At one of the font's own sizes its pictures are taken as they are.
/// </summary>
public sealed class LetterSheet
{
    /// <summary>
    /// Each character is made for this many places between two pixels: words are as wide as their size says, their characters
    /// evenly apart, at any size.
    /// </summary>
    public const int Steps = 4;

    /// <summary>
    /// How much steeper a letter's edges are made: strokes a pixel and a half wide would look grey. As many times more as a
    /// picture is made bigger, whose edges get as much wider.
    /// </summary>
    private const float Contrast = 1.3f;

    private const char First = ' ';
    private const char Last = '~';
    private const int SheetWidth = 512;

    private readonly LetterCut cut;
    private readonly float scale;
    private readonly LetterCut below;
    private readonly LetterCut above;
    private readonly bool[] has = new bool[Last - First + 1];
    private readonly PlacedLetter[] places = new PlacedLetter[(Last - First + 1) * Steps];

    /// <param name="cuts">The font at each size it was made at, from the smallest.</param>
    /// <param name="size">The size to draw at, in pixels.</param>
    /// <param name="characters">Those needed: the rest aren't made.</param>
    public LetterSheet(IReadOnlyList<LetterCut> cuts, float size, IEnumerable<char> characters)
    {
        (Cuts, Size) = (cuts, size);
        cut = cuts.FirstOrDefault(c => c.Size == size) ?? cuts[^1];
        scale = size / cut.Size;
        below = cuts.LastOrDefault(c => c.Size <= size) ?? cuts[0];
        above = cuts.FirstOrDefault(c => c.Size >= size) ?? cuts[^1];

        // On shelves: from the left to the right, then a new one under the highest of the last.
        List<(int Index, Picture Picture, int X, int Y)> made = [];
        var (x, y, shelf) = (1, 1, 0);
        foreach (var character in characters.Where(c => c is >= First and <= Last && cut.Letters.ContainsKey(c)).Distinct()) {
            has[character - First] = true;
            var pictures = Make(cut.Letters[character]);
            for (var step = 0; step < pictures.Length; step++) {
                var picture = pictures[step];
                if (x + picture.Width + 1 > SheetWidth && x > 1) {
                    (x, y, shelf) = (1, y + shelf + 1, 0);
                }

                made.Add(((character - First) * Steps + step, picture, x, y));
                (x, shelf) = (x + picture.Width + 1, Math.Max(shelf, picture.Height));
                Width = Math.Max(Width, x);
            }
        }

        (Width, Height) = (Math.Max(1, Width), y + shelf + 1);
        Ink = new byte[Width * Height];
        foreach (var (index, picture, left, top) in made) {
            for (var row = 0; row < picture.Height; row++) {
                picture.Ink.AsSpan(row * picture.Width, picture.Width).CopyTo(Ink.AsSpan((top + row) * Width + left));
            }

            places[index] = new PlacedLetter(
                picture.X, picture.Y, picture.Width, picture.Height, left / (float)Width, top / (float)Height,
                (left + picture.Width) / (float)Width, (top + picture.Height) / (float)Height);
        }
    }

    /// <summary>The font it was made from.</summary>
    public IReadOnlyList<LetterCut> Cuts { get; }

    public float Size { get; }

    /// <summary>The picture with all of them: how much ink each pixel has.</summary>
    public byte[] Ink { get; }

    public int Width { get; }

    public int Height { get; }

    public bool Has(char character) => character is >= First and <= Last && has[character - First];

    /// <summary>How wide words are.</summary>
    public float Measure(string words)
    {
        var pen = 0f;
        for (var i = 0; i < words.Length; i++) {
            pen += Step(words, i);
        }

        return pen;
    }

    /// <summary>Where each character of words goes; those without ink are left out.</summary>
    public PlacedLetter[] Place(string words)
    {
        var letters = new List<PlacedLetter>(words.Length);
        var pen = 0f;
        for (var i = 0; i < words.Length; i++) {
            if (Has(words[i])) {
                // The nearest step: past the last one it is the next pixel's first.
                var steps = (int)MathF.Round(pen * Steps);
                var place = places[(words[i] - First) * Steps + steps % Steps];
                if (place.Width > 0) {
                    letters.Add(place with { X = steps / Steps + place.X });
                }
            }

            pen += Step(words, i);
        }

        return [.. letters];
    }

    /// <summary>
    /// From the pen to the next character's: between the font's own sizes on either side of this one. Each of those has its own,
    /// in whole pixels, so words would jump at one if they were as wide as the biggest's everywhere else.
    /// </summary>
    private float Step(string words, int index)
    {
        var next = index + 1 < words.Length ? words[index + 1] : '\0';
        float Of(LetterCut own) => own.Step(words[index], next) / own.Size;
        return Size * (below == above ? Of(below)
            : float.Lerp(Of(below), Of(above), (Size - below.Size) / (above.Size - below.Size)));
    }

    /// <summary>A letter's picture at this size, and where it goes: from the pen, and from the line it stands on.</summary>
    private readonly record struct Picture(byte[] Ink, int X, int Y, int Width, int Height);

    /// <summary>A letter at this size, for each place between two pixels its pen can be at; none when it has no ink.</summary>
    private Picture[] Make(Letter letter)
    {
        if (letter.Width == 0 || letter.Height == 0) {
            return [];
        }

        var over = letter.Top - cut.Baseline;
        if (scale == 1) {
            // Its pens are all on whole pixels.
            return [new Picture(letter.Ink, letter.Left, over, letter.Width, letter.Height)];
        }

        // Down the columns once for all of them, then along the rows.
        var rows = new Shares(over * scale, letter.Height, scale);
        var down = new float[rows.Count * letter.Width];
        for (var y = 0; y < rows.Count; y++) {
            var line = down.AsSpan(y * letter.Width, letter.Width);
            var shares = rows.Of(y, out var from);
            for (var i = 0; i < shares.Length; i++) {
                var old = letter.Ink.AsSpan((from + i) * letter.Width, letter.Width);
                for (var x = 0; x < line.Length; x++) {
                    line[x] += shares[i] * old[x];
                }
            }
        }

        var contrast = Contrast * MathF.Max(1, scale);
        var pictures = new Picture[Steps];
        for (var step = 0; step < Steps; step++) {
            var columns = new Shares(letter.Left * scale + step / (float)Steps, letter.Width, scale);
            var ink = new byte[rows.Count * columns.Count];
            for (var x = 0; x < columns.Count; x++) {
                var shares = columns.Of(x, out var from);
                for (var y = 0; y < rows.Count; y++) {
                    var line = down.AsSpan(y * letter.Width + from, shares.Length);
                    var sum = 0f;
                    for (var i = 0; i < shares.Length; i++) {
                        sum += shares[i] * line[i];
                    }

                    ink[y * columns.Count + x] = (byte)Math.Clamp((sum - 127.5f) * contrast + 127.5f, 0, 255);
                }
            }

            pictures[step] = new Picture(ink, columns.First, rows.First, columns.Count, rows.Count);
        }

        return pictures;
    }

    /// <summary>
    /// Along one side of a letter's new picture: which of the old one's pixels each of its own is made of, and how much of each.
    /// </summary>
    private readonly struct Shares
    {
        private const int Lobes = 3;
        private const int PerPixel = 256;

        /// <summary>The filter, from its middle on: looked up rather than worked out for every pixel.</summary>
        private static readonly float[] Lanczos = [.. Enumerable.Range(0, Lobes * PerPixel + 1).Select(i => {
            var angle = MathF.PI * i / PerPixel;
            return i == 0 ? 1 : Lobes * MathF.Sin(angle) * MathF.Sin(angle / Lobes) / (angle * angle);
        })];

        private readonly (int From, int Start, int Count)[] pixels;
        private readonly float[] shares;

        /// <param name="start">Where the old picture starts, in new pixels.</param>
        /// <param name="old">How many pixels it has.</param>
        public Shares(float start, int old, float scale)
        {
            First = (int)MathF.Floor(start) - 1;
            pixels = new (int, int, int)[(int)MathF.Ceiling(start + old * scale) + 1 - First];

            // Shrinking, a pixel covers more than one of the old picture's; growing, it still weighs those around it.
            var reach = MathF.Max(1, 1 / scale);
            shares = new float[pixels.Length * ((int)(2 * Lobes * reach) + 2)];
            var used = 0;
            for (var i = 0; i < pixels.Length; i++) {
                var center = (First + i + 0.5f - start) / scale - 0.5f;
                var (lowest, highest) = ((int)MathF.Ceiling(center - Lobes * reach), (int)MathF.Floor(center + Lobes * reach));

                // All of them count for the sum, those past the picture's edges too: there is no ink there.
                var (begin, sum) = (used, 0f);
                for (var j = lowest; j <= highest; j++) {
                    var share = Lanczos[Math.Min(Lanczos.Length - 1, (int)MathF.Round(MathF.Abs(j - center) / reach * PerPixel))];
                    sum += share;
                    if (j >= 0 && j < old) {
                        shares[used++] = share;
                    }
                }

                foreach (ref var share in shares.AsSpan(begin, used - begin)) {
                    share /= sum;
                }

                pixels[i] = (Math.Clamp(lowest, 0, old), begin, used - begin);
            }
        }

        /// <summary>Where the new picture starts: on a whole pixel, with room for soft edges.</summary>
        public int First { get; }

        public int Count => pixels.Length;

        /// <param name="from">The first of the old pixels.</param>
        public ReadOnlySpan<float> Of(int pixel, out int from)
        {
            (from, var start, var count) = pixels[pixel];
            return shares.AsSpan(start, count);
        }
    }
}
