using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Rentier.Desktop.Controls.Markdown;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.Controls.ReleaseNotes;

/// <summary>
/// One version's card in What's new: the version with its release date, then the notes under a
/// heading per group. The Settings page and the update dialog both render cards with this
/// control, so the two cannot drift. Every colour is a theme resource.
/// </summary>
public sealed class ReleaseNoteCardView : Decorator
{
    public static readonly StyledProperty<ReleaseNoteCard?> CardProperty =
        AvaloniaProperty.Register<ReleaseNoteCardView, ReleaseNoteCard?>(nameof(Card));

    private const string PRIMARY_BRUSH = "RentierTextPrimaryBrush";
    private const string SECONDARY_BRUSH = "RentierTextSecondaryBrush";
    private const string BORDER_BRUSH = "RentierBorderBrush";
    private const string DATE_SEPARATOR = "· ";
    private const int GROUP_HEADING_LEVEL = 3;

    public ReleaseNoteCard? Card
    {
        get => GetValue(CardProperty);
        set => SetValue(CardProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CardProperty)
            Child = Card is null ? null : Build(Card);
    }

    private static Border Build(ReleaseNoteCard card)
    {
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(VersionLine(card));

        var groups = new StackPanel { Spacing = 10 };
        foreach (var group in card.Groups)
            groups.Children.Add(Group(group));

        content.Children.Add(groups);

        var border = new Border { Classes = { "card" }, BorderThickness = new Thickness(1), Child = content };
        return Themed(border, Border.BorderBrushProperty, BORDER_BRUSH);
    }

    private static WrapPanel VersionLine(ReleaseNoteCard card)
    {
        var version = Themed(
            new TextBlock { Text = card.Version, FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            TextBlock.ForegroundProperty, PRIMARY_BRUSH);
        AutomationProperties.SetName(version, card.AccessibleName);

        var line = new WrapPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(version);

        if (card.PublishedText is not null)
        {
            var date = Themed(
                new TextBlock
                {
                    Text = DATE_SEPARATOR + card.PublishedText,
                    FontSize = 13,
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                },
                TextBlock.ForegroundProperty, SECONDARY_BRUSH);
            AutomationProperties.SetAccessibilityView(date, AccessibilityView.Raw);
            line.Children.Add(date);
        }

        return line;
    }

    private static StackPanel Group(ReleaseNoteCardGroup group)
    {
        var panel = new StackPanel { Spacing = 4 };
        if (group.Heading is not null)
        {
            var heading = Themed(
                new TextBlock { Text = group.Heading, FontSize = 13, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 0) },
                TextBlock.ForegroundProperty, PRIMARY_BRUSH);
            AutomationProperties.SetName(heading, group.Heading);
            AutomationProperties.SetHeadingLevel(heading, GROUP_HEADING_LEVEL);
            panel.Children.Add(heading);
        }

        var notes = Themed(new MarkdownView { Markdown = group.Markdown }, TextElement.ForegroundProperty, PRIMARY_BRUSH);
        TextElement.SetFontSize(notes, 13);
        panel.Children.Add(notes);
        return panel;
    }

    private static T Themed<T>(T control, AvaloniaProperty property, string resourceKey) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(resourceKey));
        return control;
    }
}
