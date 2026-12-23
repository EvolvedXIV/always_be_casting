using System;
using System.Diagnostics;
using AlwaysBeCasting.Overlay;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.FontIdentifier;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// A font for one of the overlay's texts, which Dalamud makes in the background at the size it is drawn at, so it is sharp at
/// any size of the overlay (<see cref="FontSizes"/>). Until a new size is ready the last one is drawn, stretched.
/// </summary>
internal sealed class SharpFont : IDisposable
{
    // Where the digits are in the damage numbers' font and in the headings'. The game's fonts give each character a box as high
    // as the line: 0.1.10.0 took the box for the digit, and its big number came out half as big as it should. Measured in the
    // user's screenshots of it.
    private static readonly DigitPlace JupiterDigits = new(0.475f, 0.76f);
    private static readonly DigitPlace MiedingerDigits = new(0.5f, 0.81f);

    /// <summary>In a font drawn from outlines a digit fills its box.</summary>
    private static readonly DigitPlace FullDigits = new(1, 1);

    /// <summary>A size is made once it has stayed this long: not every one while the Size slider moves.</summary>
    private static readonly TimeSpan Settles = TimeSpan.FromSeconds(0.3);

    // The sizes of the game's fonts, in points (Dalamud's GameFontFamilyAndSize). Four are a little less than they were made at
    // (16, 16, 10 and 34): at those, Dalamud shrinks the next bigger one instead (GameFontStyle.GetRecommendedFamilyAndSize).
    private static readonly float[] Axis = [9.6f, 12, 14, 18, 36];
    private static readonly float[] Jupiter = [15.75f, 20, 23, 46];
    private static readonly float[] JupiterNumeric = [45, 90];
    private static readonly float[] Meidinger = [15.75f, 20, 40];
    private static readonly float[] MiedingerMid = [9.75f, 12, 14, 18, 36];
    private static readonly float[] TrumpGothic = [18.4f, 23, 33.75f, 68];

    private static float[] dalamudsPoints = [];
    private static int dalamudsFrame = -1;

    /// <summary>Makes the font at a size (in pixels before Dalamud's global scale, which it adds).</summary>
    private readonly Func<IFontAtlas, float, IFontHandle> make;

    /// <summary>The sizes it was made at, in points; none for one drawn from outlines, which is sharp at any size.</summary>
    private readonly Func<float[]> points;

    private readonly DigitPlace digits;

    private IFontHandle? ready;
    private float readyPx;
    private IFontHandle? next;
    private float nextPx;
    private float wantedPx;
    private long wantedSince;

    private ImFontPtr? font;
    private int frame = -1;

    /// <summary>How big the font is for digits a pixel high: a guess until there is one to measure.</summary>
    private float sizePerDigit = 1.6f;
    private bool measured;

    private SharpFont(Func<IFontAtlas, float, IFontHandle> make, Func<float[]> points, DigitPlace digits)
    {
        this.make = make;
        this.points = points;
        this.digits = digits;
    }

    /// <summary>Where a digit is in its box: how high it is and how far down its lower end is, both as parts of the box.</summary>
    private readonly record struct DigitPlace(float Height, float Bottom);

    /// <summary>One of the game's own fonts, from the player's install.</summary>
    public static SharpFont Game(GameFontFamily family)
    {
        var sizes = PointsOf(family);
        return new SharpFont((atlas, px) => atlas.NewGameFontHandle(new GameFontStyle(family, px)), () => sizes, family switch
        {
            GameFontFamily.Jupiter or GameFontFamily.JupiterNumeric => JupiterDigits,
            GameFontFamily.MiedingerMid => MiedingerDigits,
            _ => FullDigits,
        });
    }

    /// <summary>The font of Dalamud's windows: the game's Axis, unless the player picked another in Dalamud's settings.</summary>
    public static SharpFont Dalamuds() => new(
        (atlas, px) => atlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(px))), DalamudsPoints, FullDigits);

    /// <summary>FontAwesome's icons.</summary>
    public static SharpFont Icons() => new(
        (atlas, px) => atlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddFontAwesomeIconFont(new SafeFontConfig { SizePx = px }))),
        () => [], FullDigits);

    /// <summary>The size to draw text at when it should be <paramref name="px"/> high on the screen: as sharp as it can be.</summary>
    public float SizeFor(float px) => FontSizes.Sharp(px, points());

    /// <summary>The same when its digits should be this high.</summary>
    public float SizeForDigits(float height) => SizeFor(height * sizePerDigit);

    /// <summary>How high a digit is when this font is drawn at a size.</summary>
    public float DigitHeight(float size) => size / sizePerDigit;

    /// <summary>The font to draw with in this frame, or null while it isn't ready (the first moments).</summary>
    /// <param name="size">The size to draw at (from <see cref="SizeFor"/>), the same all frame: the one to give <c>AddText</c>.</param>
    public ImFontPtr? For(float size)
    {
        // Once a frame: each push keeps the font locked until the frame ends.
        if (frame == ImGui.GetFrameCount()) {
            return font;
        }

        frame = ImGui.GetFrameCount();
        Follow(size);
        font = null;
        if (ready is { Available: true }) {
            using (ready.Push()) {
                font = ImGui.GetFont();
            }
        }

        if (font is { } made && !measured) {
            // Once: a size a little off each time would have it made again and again.
            measured = true;
            sizePerDigit = made.FontSize / Math.Max(1, DigitIn(made).Height);
        }

        return font;
    }

    /// <summary>A digit in this font as it was made: how high it is, and how far down its line its lower end is.</summary>
    public (float Height, float Baseline) DigitIn(ImFontPtr made) => DigitIn(made, digits);

    /// <summary>The same in any other font.</summary>
    public static (float Height, float Baseline) DigitInAny(ImFontPtr made) => DigitIn(made, FullDigits);

    public void Dispose()
    {
        ready?.Dispose();
        next?.Dispose();
        ready = next = null;
        font = null;
    }

    private static unsafe (float Height, float Baseline) DigitIn(ImFontPtr made, DigitPlace digits)
    {
        var zero = made.FindGlyphNoFallback('0');
        if (zero is null) {
            return (made.FontSize, made.FontSize);
        }

        // The line the font says its characters stand on is the exact one, but only if it is about where it was measured.
        var box = zero->Y1 - zero->Y0;
        var measured = zero->Y0 + box * digits.Bottom;
        return (box * digits.Height, Math.Abs(made.Ascent - measured) < 0.1f * box ? made.Ascent : measured);
    }

    private static float[] PointsOf(GameFontFamily family) => family switch
    {
        GameFontFamily.Axis => Axis,
        GameFontFamily.Jupiter => Jupiter,
        GameFontFamily.JupiterNumeric => JupiterNumeric,
        GameFontFamily.Meidinger => Meidinger,
        GameFontFamily.MiedingerMid => MiedingerMid,
        GameFontFamily.TrumpGothic => TrumpGothic,
        _ => [],
    };

    /// <summary>The sizes of Dalamud's font, asked for once a frame: Dalamud may make its answer anew each time.</summary>
    private static float[] DalamudsPoints()
    {
        if (dalamudsFrame != ImGui.GetFrameCount()) {
            dalamudsFrame = ImGui.GetFrameCount();
            dalamudsPoints = (Service.PluginInterface.UiBuilder.DefaultFontSpec as SingleFontSpec)?.FontId switch
            {
                GameFontAndFamilyId game => PointsOf(game.GameFontFamily),
                DalamudDefaultFontAndFamilyId => Axis,
                _ => [],
            };
        }

        return dalamudsPoints;
    }

    /// <summary>Has the size made when it changes, and takes it once it is ready.</summary>
    private void Follow(float px)
    {
        if (next is { Available: true }) {
            ready?.Dispose();
            (ready, readyPx, next) = (next, nextPx, null);
        }

        // Dalamud multiplies the sizes asked for by the player's global scale.
        var atlas = Service.PluginInterface.UiBuilder.FontAtlas;
        px /= atlas.IsGlobalScaled ? Widgets.Scale : 1;
        if (Math.Abs(px - wantedPx) > 0.01f) {
            wantedPx = px;
            wantedSince = Stopwatch.GetTimestamp();
        }

        var last = next is not null ? nextPx : ready is not null ? readyPx : 0;
        if (Math.Abs(last - wantedPx) <= 0.01f || (last > 0 && Stopwatch.GetElapsedTime(wantedSince) < Settles)) {
            return;
        }

        next?.Dispose();
        next = make(atlas, wantedPx);
        nextPx = wantedPx;
    }
}
