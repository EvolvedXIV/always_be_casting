using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>A piece of a <see cref="Paragraph"/>: plain text, text in a colour, or a link that runs <see cref="Click"/>.</summary>
internal readonly record struct Span(string Text, Vector4? Color = null, Action? Click = null)
{
    public static implicit operator Span(string text) => new(text);

    /// <summary>A setting's or a column's name, as the windows show it.</summary>
    public static Span Name(string text) => new(text, ImGuiColors.DalamudYellow);

    public static Span Link(string text, Action click) => new(text, Paragraph.LinkColor, click);
}

/// <summary>
/// Text wrapped at the right edge whose pieces can have their own colour or be links (ImGui's wrapped text has one
/// colour): each word is an item, the next one on the same line when it fits. A link is kept on one line.
/// </summary>
internal static class Paragraph
{
    public static readonly Vector4 LinkColor = ImGuiColors.TankBlue;

    public static void Draw(params Span[] spans)
    {
        var words = Words(spans);
        if (words.Count == 0) {
            return;
        }

        var space = ImGui.CalcTextSize(" ").X;
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;

        // New lines start where the paragraph does (under the text after a bullet, too), and the group is one item with
        // the usual spacing after it.
        using var group = ImRaii.Group();
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0, 0))) {
            var first = true;
            for (var i = 0; i < words.Count; i++) {
                // A word with no space before it (a full stop after a link) goes with the one before.
                var end = i + 1;
                var width = ImGui.CalcTextSize(words[i].Text).X;
                while (end < words.Count && !words[end].SpaceBefore) {
                    width += ImGui.CalcTextSize(words[end].Text).X;
                    end++;
                }

                if (!first) {
                    var fits = ImGui.GetItemRectMax().X + space + width <= right;
                    if (fits) {
                        ImGui.SameLine(0, space);
                    }
                }

                for (var j = i; j < end; j++) {
                    if (j > i) {
                        ImGui.SameLine(0, 0);
                    }

                    DrawWord(words[j]);
                }

                first = false;
                i = end - 1;
            }
        }
    }

    /// <summary>A paragraph after a bullet.</summary>
    public static void Bullet(params Span[] spans)
    {
        ImGui.Bullet();
        ImGui.SameLine();
        Draw(spans);
    }

    private readonly record struct Word(string Text, Vector4? Color, Action? Click, bool SpaceBefore);

    private static List<Word> Words(Span[] spans)
    {
        var words = new List<Word>();
        var spaceBefore = false;
        foreach (var span in spans) {
            if (span.Click is not null) {
                words.Add(new Word(span.Text.Trim(), span.Color, span.Click, spaceBefore || span.Text.StartsWith(' ')));
                spaceBefore = span.Text.EndsWith(' ');
                continue;
            }

            var start = 0;
            var text = span.Text;
            for (var i = 0; i <= text.Length; i++) {
                if (i < text.Length && text[i] != ' ') {
                    continue;
                }

                if (i > start) {
                    words.Add(new Word(text[start..i], span.Color, null, spaceBefore));
                    spaceBefore = false;
                }

                if (i < text.Length) {
                    spaceBefore = true;
                }

                start = i + 1;
            }
        }

        return words;
    }

    private static void DrawWord(Word word)
    {
        if (word.Click is null) {
            Widgets.Text(word.Text, word.Color);
            return;
        }

        // A button under the text takes the click (a click on plain text would start moving the window), and the
        // text is drawn over it: underlined, white and with the hand cursor when hovered.
        var clicked = ImGui.InvisibleButton("##link" + word.Text, ImGui.CalcTextSize(word.Text));
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var hovered = ImGui.IsItemHovered();
        var color = ImGui.GetColorU32(hovered ? ImGuiColors.DalamudWhite : word.Color ?? LinkColor);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddText(min, color, word.Text);
        drawList.AddLine(new Vector2(min.X, max.Y), max, color);
        if (hovered) {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (clicked) {
            word.Click();
        }
    }
}
