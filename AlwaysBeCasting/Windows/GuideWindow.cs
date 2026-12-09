using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>A section of a guide, under a header that opens and closes it; open at first when <see cref="Open"/>.</summary>
internal sealed record GuideSection(string Title, Action Draw, bool Open = false);

/// <summary>
/// A window's guide (the user's design: the ? in the report's and the settings' title bars each open their own), in
/// sections that open and close like the report's Summary and Filters, laid out by <see cref="TextPage"/>. The texts
/// are in <see cref="Guides"/>.
/// </summary>
internal sealed class GuideWindow : Window
{
    /// <summary>Between two section headers.</summary>
    private const float HeaderGap = 0.3f;

    /// <summary>Between a header and its text.</summary>
    private const float SectionTop = 0.7f;

    /// <summary>After a section's text, before the next header.</summary>
    private const float SectionBottom = 1f;

    private readonly GuideSection[] sections;

    public GuideWindow(string title, string id, GuideSection[] sections)
        : base($"{title}###{id}")
    {
        this.sections = sections;
        Size = new Vector2(580, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 260),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public void Show()
    {
        IsOpen = true;
        BringToFront();
    }

    /// <summary>A ? in a window's title bar that opens this guide.</summary>
    public TitleBarButton OpenButton(string tooltip) => new()
    {
        Icon = FontAwesomeIcon.QuestionCircle,
        IconOffset = new Vector2(1.5f, 1),
        Click = _ => Show(),
        ShowTooltip = () => {
            using var tip = ImRaii.Tooltip();
            ImGui.TextUnformatted(tooltip);
        },
    };

    /// <summary>A margin around the text, as on a page.</summary>
    public override void PreDraw() => TextPage.PushPagePadding();

    public override void PostDraw() => TextPage.PopPagePadding();

    public override void Draw() => TextPage.Draw(DrawSections);

    private void DrawSections()
    {
        // A section's text starts under its header's title, after the arrow.
        var indent = ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.X * 3;
        for (var i = 0; i < sections.Length; i++) {
            if (i > 0) {
                TextPage.Gap(HeaderGap);
            }

            var section = sections[i];
            if (!ImGui.CollapsingHeader(section.Title, section.Open ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None)) {
                continue;
            }

            TextPage.Gap(SectionTop);
            using (ImRaii.PushIndent(indent, scaled: false)) {
                TextPage.Restart();
                section.Draw();
            }

            TextPage.Gap(SectionBottom);
        }
    }
}
