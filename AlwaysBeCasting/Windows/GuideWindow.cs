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
/// sections that open and close like the report's Summary and Filters. The texts are in <see cref="Guides"/>.
/// </summary>
internal sealed class GuideWindow : Window
{
    private readonly GuideSection[] sections;

    public GuideWindow(string title, string id, GuideSection[] sections)
        : base($"{title}###{id}")
    {
        this.sections = sections;
        Size = new Vector2(560, 600);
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

    public override void Draw()
    {
        foreach (var section in sections) {
            if (ImGui.CollapsingHeader(section.Title, section.Open ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None)) {
                ImGui.Spacing();
                section.Draw();
                ImGui.Spacing();
            }
        }
    }

    /// <summary>A question that opens to its answer.</summary>
    public static void Question(string question, params Span[] answer)
    {
        using var node = ImRaii.TreeNode(question);
        if (node) {
            Paragraph.Draw(answer);
        }
    }
}
