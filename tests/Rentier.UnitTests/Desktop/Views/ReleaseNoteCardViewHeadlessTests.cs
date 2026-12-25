using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Rentier.Desktop.Controls.ReleaseNotes;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>Headless tests for <see cref="ReleaseNoteCardView"/>: the one renderer behind both What's new surfaces.</summary>
[Trait("Category", "UI")]
public class ReleaseNoteCardViewHeadlessTests
{
    private static Window Show(ReleaseNoteCard card)
    {
        var window = new Window { Content = new ReleaseNoteCardView { Card = card }, Width = 600, Height = 500 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return window;
    }

    private static ReleaseNoteCard Card(string? published, params ReleaseNoteCardGroup[] groups) =>
        new("v1.6.0", published, published is null ? "v1.6.0" : $"v1.6.0, released {published}", groups);

    private static TextBlock VersionBlock(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "v1.6.0");

    [AvaloniaFact]
    public void WithDate_ShowsVersionAndDateOnOneLine()
    {
        var window = Show(Card("12/25/2026", new ReleaseNoteCardGroup(null, "- A")));

        var version = VersionBlock(window);
        var date = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "· 12/25/2026");
        version.GetVisualParent().Should().BeSameAs(date.GetVisualParent()).And.BeOfType<WrapPanel>();

        window.Close();
    }

    [AvaloniaFact]
    public void WithoutDate_ShowsOnlyVersion()
    {
        var window = Show(Card(null, new ReleaseNoteCardGroup(null, "- A")));

        window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Should().NotContain(t => t != null && t.StartsWith('·'));

        window.Close();
    }

    [AvaloniaFact]
    public void GroupHeadingsInKindOrder()
    {
        var window = Show(Card(null,
            new ReleaseNoteCardGroup("New", "- A"),
            new ReleaseNoteCardGroup("Fixed", "- B"),
            new ReleaseNoteCardGroup("Other", "- C")));

        window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => AutomationProperties.GetHeadingLevel(t) > 0).Select(t => t.Text)
            .Should().Equal("New", "Fixed", "Other");

        window.Close();
    }

    [AvaloniaFact]
    public void Ungrouped_NoHeading()
    {
        var window = Show(Card(null, new ReleaseNoteCardGroup(null, "- A")));

        window.GetVisualDescendants().OfType<TextBlock>().Should().NotContain(t => AutomationProperties.GetHeadingLevel(t) > 0);

        window.Close();
    }

    [AvaloniaFact]
    public void HidesEmptyGroups_OnlyTheGivenGroupsGetHeadings()
    {
        var window = Show(Card(null, new ReleaseNoteCardGroup("Fixed", "- B")));

        window.GetVisualDescendants().OfType<TextBlock>().Count(t => AutomationProperties.GetHeadingLevel(t) > 0).Should().Be(1);

        window.Close();
    }

    [AvaloniaFact]
    public void VersionLine_HasAccessibleName()
    {
        var window = Show(Card("12/25/2026", new ReleaseNoteCardGroup(null, "- A")));

        AutomationProperties.GetName(VersionBlock(window)).Should().Be("v1.6.0, released 12/25/2026");

        window.Close();
    }

    [AvaloniaFact]
    public void DateText_IsHiddenFromTheAutomationTree()
    {
        var window = Show(Card("12/25/2026", new ReleaseNoteCardGroup(null, "- A")));

        var date = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "· 12/25/2026");

        AutomationProperties.GetAccessibilityView(date).Should().Be(AccessibilityView.Raw);

        window.Close();
    }

    [AvaloniaFact]
    public void GroupHeading_HasAccessibleName()
    {
        var window = Show(Card(null, new ReleaseNoteCardGroup("Fixed", "- B")));

        var heading = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Fixed");

        AutomationProperties.GetName(heading).Should().Be("Fixed");

        window.Close();
    }
}
