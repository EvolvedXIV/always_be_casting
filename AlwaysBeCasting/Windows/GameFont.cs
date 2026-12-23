using System;
using System.Diagnostics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// One of the game's own fonts, which Dalamud makes from the player's install in the background, at the size it is drawn at.
/// Until a new size is ready the last one is drawn, scaled.
/// </summary>
internal sealed class GameFont(GameFontFamily family) : IDisposable
{
    /// <summary>A size is made once it has stayed this long: not every one while the Size slider moves.</summary>
    private static readonly TimeSpan Settles = TimeSpan.FromSeconds(0.3);

    private IFontHandle? ready;
    private float readyPx;
    private IFontHandle? next;
    private float nextPx;
    private float wantedPx;
    private long wantedSince;

    private ImFontPtr? font;
    private int frame = -1;

    /// <summary>The font to draw with in this frame, or null while it isn't ready (the first moments).</summary>
    /// <param name="px">How big its text will be on the screen: the size to give <c>AddText</c>.</param>
    public ImFontPtr? For(float px)
    {
        // Once a frame: each push keeps the font locked until the frame ends.
        if (frame == ImGui.GetFrameCount()) {
            return font;
        }

        frame = ImGui.GetFrameCount();
        Follow(px);
        font = null;
        if (ready is { Available: true }) {
            using (ready.Push()) {
                font = ImGui.GetFont();
            }
        }

        return font;
    }

    public void Dispose()
    {
        ready?.Dispose();
        next?.Dispose();
        ready = next = null;
        font = null;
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
        next = atlas.NewGameFontHandle(new GameFontStyle(family, wantedPx));
        nextPx = wantedPx;
    }
}
