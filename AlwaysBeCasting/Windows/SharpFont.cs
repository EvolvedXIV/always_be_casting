using System;
using System.Diagnostics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The font of Dalamud's windows, which Dalamud makes in the background at the size it is drawn at. Until a new size is ready
/// the last one is drawn, stretched.
/// </summary>
internal sealed class SharpFont : IDisposable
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

    /// <summary>Makes it ImGui's font until disposed; the last one pushed stays while it isn't ready (the first moments).</summary>
    /// <param name="px">The size it will be drawn at, in pixels on the screen, the same all frame.</param>
    public Pushed Push(float px)
    {
        // Looked up once a frame: each of Dalamud's pushes keeps the font locked until the frame ends.
        if (frame != ImGui.GetFrameCount()) {
            frame = ImGui.GetFrameCount();
            Follow(px);
            font = null;
            if (ready is { Available: true }) {
                using (ready.Push()) {
                    font = ImGui.GetFont();
                }
            }
        }

        return new Pushed(font);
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
        var made = nextPx = wantedPx;
        next = atlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(made)));
    }

    /// <summary>A font pushed until disposed, or none.</summary>
    public readonly struct Pushed : IDisposable
    {
        private readonly bool isPushed;

        public Pushed(ImFontPtr? font)
        {
            isPushed = font is not null;
            if (font is { } f) {
                ImGui.PushFont(f);
            }
        }

        public void Dispose()
        {
            if (isPushed) {
                ImGui.PopFont();
            }
        }
    }
}
