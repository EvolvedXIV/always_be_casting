using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>A piece of a paragraph: plain text, text in a colour, or a link that runs <see cref="Click"/>.</summary>
internal readonly record struct Span(string Text, Vector4? Color = null, Action? Click = null)
{
    public static implicit operator Span(string text) => new(text);

    /// <summary>A setting's or a column's name, as the windows show it.</summary>
    public static Span Name(string text) => new(text, ImGuiColors.DalamudYellow);

    public static Span Link(string text, Action click) => new(text, TextPage.LinkColor, click);
}

/// <summary>
/// Text laid out like a web page (the user found ImGui's tight lines hard to read): lines spaced apart, a gap between
/// paragraphs, a smaller one between list items. Draw a window's text inside <see cref="Draw(Action)"/>: item spacing
/// has no height there, so the gaps are only these. They are in ems (the font's size), so they follow the font scale.
/// Paragraphs wrap at the right edge, and their pieces can have their own colour or be links (ImGui's wrapped text
/// has one colour): each word is an item, the next one on the same line when it fits. A link is kept on one line.
/// </summary>
internal static class TextPage
{
    public static readonly Vector4 LinkColor = ImGuiColors.TankBlue;

    /// <summary>Between the lines of a paragraph.</summary>
    private const float LineGap = 0.35f;

    /// <summary>Between paragraphs, and around a list.</summary>
    private const float ParagraphGap = 0.8f;

    /// <summary>Between the items of a list, and between questions.</summary>
    private const float ItemGap = 0.6f;

    /// <summary>Between a question and its answer.</summary>
    private const float AnswerGap = 0.45f;

    /// <summary>Between two closed questions' bars.</summary>
    private const float BarGap = 0.3f;

    /// <summary>The FAQ's look, for the user to pick one (preview only): 1 bar, 2 bar and line, 3 bar and box.</summary>
    internal static int FaqLook = 1;

    /// <summary>The questions' bars: violet, set apart from the sections' grey headers.</summary>
    private static Vector4 Violet(float alpha) => ImGuiColors.DalamudViolet with { W = alpha };

    private enum Block
    {
        None,
        Heading,
        Paragraph,
        Item,
        Question,
    }

    /// <summary>The block drawn last: the gap before the next one depends on it.</summary>
    private static Block last;

    private static float Em => ImGui.GetFontSize();

    /// <summary>
    /// <paramref name="ems"/> in whole pixels: a fraction would leave the text a fraction of a pixel taller than a
    /// window sized to it, which then shows a scrollbar.
    /// </summary>
    private static float Pixels(float ems) => MathF.Round(ems * Em);

    /// <summary>A page of text: <paramref name="draw"/> with no item spacing in height, its first block at the top.</summary>
    public static void Draw(Action draw)
    {
        last = Block.None;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 0))) {
            draw();
        }
    }

    /// <summary>
    /// A margin of about an em around a window's text, as on a page: call in the window's <c>PreDraw</c>, and
    /// <see cref="PopPagePadding"/> in its <c>PostDraw</c>.
    /// </summary>
    public static void PushPagePadding() =>
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Pixels(1), Pixels(0.9f)));

    public static void PopPagePadding() => ImGui.PopStyleVar();

    /// <summary>A gap of <paramref name="ems"/> times the font's size.</summary>
    public static void Gap(float ems) => ImGui.Dummy(new Vector2(0, Pixels(ems)));

    /// <summary>The next block is the first of a part of the page (a section's): no gap before it.</summary>
    public static void Restart() => last = Block.None;

    /// <summary>A line in a colour that the text after it belongs to.</summary>
    public static void Heading(string text, Vector4 color)
    {
        Before(Block.Heading);
        ImGui.TextColored(color, text);
    }

    public static void Paragraph(params Span[] spans)
    {
        Before(Block.Paragraph);
        Flow(spans);
    }

    /// <summary>An item of a list: a bullet, and its text with the next lines under the first.</summary>
    public static void Bullet(params Span[] spans)
    {
        Before(Block.Item);
        ImGui.Bullet();
        ImGui.SameLine();
        Flow(spans);
    }

    /// <summary>
    /// A question in a violet bar that opens to its answer under the question's text, set apart by a line down its left
    /// or a box, depending on <see cref="FaqLook"/>.
    /// </summary>
    public static void Question(string question, params Span[] answer)
    {
        Before(Block.Question);
        var drawList = ImGui.GetWindowDrawList();
        var left = ImGui.GetCursorScreenPos().X;
        var right = left + ImGui.GetContentRegionAvail().X;
        var padding = ImGui.GetStyle().FramePadding;
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Header, Violet(0.22f)))
        using (ImRaii.PushColor(ImGuiCol.HeaderHovered, Violet(0.34f)))
        using (ImRaii.PushColor(ImGuiCol.HeaderActive, Violet(0.44f))) {
            // Its id and label are both the question (Dalamud's TreeNodeEx takes the label apart from the id).
            open = ImGui.TreeNodeEx(question, ImGuiTreeNodeFlags.Framed | ImGuiTreeNodeFlags.NoTreePushOnOpen, question);
        }

        if (!open) {
            return;
        }

        // The answer starts under the question's text (a framed node's text is after its arrow and three paddings).
        var indent = Em + padding.X * 3;
        var boxed = FaqLook == 3;
        if (boxed) {
            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);
        }

        var barBottom = ImGui.GetCursorScreenPos().Y;
        Gap(boxed ? 0.6f : AnswerGap);
        var top = ImGui.GetCursorScreenPos().Y;
        using (ImRaii.PushIndent(indent, scaled: false)) {
            Flow(answer, boxed ? Pixels(0.5f) : 0);
        }

        var bottom = ImGui.GetItemRectMax().Y;
        if (FaqLook == 2) {
            // A line down the answer's left, under the arrow.
            var x = left + padding.X + Em * 0.5f;
            drawList.AddLine(new Vector2(x, top), new Vector2(x, bottom), ImGui.GetColorU32(Violet(0.6f)), Pixels(0.12f));
        }

        if (boxed) {
            Gap(0.6f);
            // As wide as the bar: ImGui draws a framed header half the window's padding past the text on each side.
            var extend = MathF.Floor(ImGui.GetStyle().WindowPadding.X * 0.5f);
            var min = new Vector2(left - extend, barBottom + Pixels(0.12f));
            var max = new Vector2(right + extend, ImGui.GetCursorScreenPos().Y);
            drawList.ChannelsSetCurrent(0);
            var rounding = ImGui.GetStyle().FrameRounding;
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.045f)), rounding);
            drawList.AddRect(min, max, ImGui.GetColorU32(Violet(0.25f)), rounding);
            drawList.ChannelsMerge();
        }

        // More room before the next question.
        Gap(ItemGap);
    }

    private static void Before(Block block)
    {
        var gap = (last, block) switch
        {
            (Block.None, _) => 0,
            (Block.Heading, _) => ParagraphGap,
            (Block.Item, Block.Item) => ItemGap,
            (Block.Paragraph, Block.Item) => ItemGap,
            (Block.Question, Block.Question) => BarGap,
            _ => ParagraphGap,
        };

        if (gap > 0) {
            Gap(gap);
        }

        last = block;
    }

    /// <summary>
    /// The words, wrapped at the right edge (<paramref name="rightInset"/> before it), each line <see cref="LineGap"/>
    /// under the one before.
    /// </summary>
    private static void Flow(Span[] spans, float rightInset = 0)
    {
        var words = Words(spans);
        if (words.Count == 0) {
            return;
        }

        var space = ImGui.CalcTextSize(" ").X;
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - rightInset;

        // New lines start where the text does (under the text after a bullet, too), and the group is one item.
        using var group = ImRaii.Group();
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0, Pixels(LineGap)))) {
            var first = true;
            for (var i = 0; i < words.Count; i++) {
                // A word with no space before it (a full stop after a link) goes with the one before.
                var end = i + 1;
                var width = ImGui.CalcTextSize(words[i].Text).X;
                while (end < words.Count && !words[end].SpaceBefore) {
                    width += ImGui.CalcTextSize(words[end].Text).X;
                    end++;
                }

                if (!first && ImGui.GetItemRectMax().X + space + width <= right) {
                    ImGui.SameLine(0, space);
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
