using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Player;

namespace Nuvio.Desktop.Player;

public sealed partial class SubtitleMenu
{
    private sealed record TrackRow(int? Id, string Name, string Keywords, Border Badge, FontIcon Check);
    private readonly SolidColorBrush clear = new(Microsoft.UI.Colors.Transparent);

    private void AddRow(string id, string? code, string name, string detail, Action click,
        PlaybackTrack? track = null, string? actionGlyph = null)
    {
        var content = new Grid { ColumnSpacing = 12 };
        content.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var badge = new Border
        {
            MinWidth = 38, MinHeight = 30, Padding = new(5, 3, 5, 3), CornerRadius = new(7),
            Background = Brush("FieldSurface"), VerticalAlignment = VerticalAlignment.Center
        };
        if (code is { Length: >= 2 and <= 3 })
            badge.Child = new TextBlock
            {
                Text = code.ToUpperInvariant(), FontFamily = (FontFamily)App.Current.Resources["StrongFace"],
                FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        else
            badge.Child = new FontIcon { Glyph = id == "SubtitleOff" ? "\uE711" : "\uE7F0", FontSize = 15 };
        content.Children.Add(badge);

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Style = DesignMetrics.Style("FieldLabel"), Text = name });
        if (detail.Length != 0) text.Children.Add(new TextBlock
        {
            Style = DesignMetrics.Style("CaptionText"), Text = detail, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(text, 1);
        content.Children.Add(text);
        var icon = new FontIcon
        {
            Glyph = actionGlyph ?? "\uE73E", FontSize = 16, Foreground = Brush("PrimaryText"),
            MirroredWhenRightToLeft = actionGlyph == "\uE76C"
        };
        Grid.SetColumn(icon, 2);
        content.Children.Add(icon);
        Button button;
        if (actionGlyph == null)
            button = new ChoiceButton { Tag = new TrackRow(track?.Id, name, $"{code} {track?.Language} {name} {detail}", badge, icon) };
        else
        {
            button = new Button();
            AutomationProperties.SetName(button, name);
        }
        button.Style = DesignMetrics.Style("SubtleAction");
        button.Content = content;
        button.HorizontalAlignment = button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(10, 8, 12, 8);
        button.MinHeight = 48;
        button.BorderThickness = new(0);
        button.CornerRadius = new(10);
        button.Background = clear;
        button.Foreground = Brush("PrimaryText");
        AutomationProperties.SetAutomationId(button, id);
        if (detail.Length > 0)
        {
            AutomationProperties.SetHelpText(button, detail);
            ToolTipService.SetToolTip(button, detail);
        }
        button.Click += (_, _) => click();
        Rows.Children.Add(button);
    }

    // Keep focused rows in place when the decoder confirms a new secondary track.
    private void MarkSelection()
    {
        var selection = secondary ? secondaryId : primaryId;
        foreach (var button in Rows.Children.OfType<ChoiceButton>())
        {
            var row = (TrackRow)button.Tag;
            bool selected = row.Id == selection;
            button.SetSelection(selected, row.Name);
            row.Check.Visibility = Visible(selected);
            button.Background = selected ? Brush("SelectionTint") : clear;
            row.Badge.Background = Brush(selected ? "Accent" : "FieldSurface");
            var ink = Brush(selected ? "AccentForeground" : "SecondaryText");
            if (row.Badge.Child is TextBlock code) code.Foreground = ink;
            else ((FontIcon)row.Badge.Child).Foreground = ink;
        }
    }
}
