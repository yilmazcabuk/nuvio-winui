using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Player;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

/// <summary>A decoder-free preview shared by the player settings and theme gallery.</summary>
public sealed partial class PlayerCustomizationPreview : UserControl
{
    private readonly Grid scene = new() { CornerRadius = new(14), MinHeight = 164 };
    private PlayerCustomization? current;
    private Brush? draftAccent;
    private Brush? draftGlass;

    internal void Update(ProfileSettings draft)
    {
        var palette = ProfileAppearance.Resolve(draft);
        draftAccent = new SolidColorBrush(palette.Accent);
        draftGlass = new SolidColorBrush(palette.Elevated) { Opacity = draft.Appearance.PlayerOpacity / 100d };
        Value = draft.Player;
    }

    public PlayerCustomizationPreview()
    {
        IsTabStop = false;
        IsHitTestVisible = false;
        scene.Children.Add(new ContentControl { Style = DesignMetrics.Style("WelcomeScene") });
        Content = scene;
        Value = new();
    }

    public PlayerCustomization Value
    {
        get => current!;
        set
        {
            current = value;
            while (scene.Children.Count > 1) scene.Children.RemoveAt(1);
            var preset = value.Caption(value.SelectedCaption);
            if (preset != null)
            {
                var sample = new TextBlock
                {
                    Text = UiStrings.Current[LabelKey.WindowsSubtitleSample], FontSize = 16 * preset.ScalePercent / 100,
                    FontFamily = PlayerVisuals.Font(preset.Typeface), Foreground = PlayerVisuals.Ink(preset.Primary),
                    MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center
                };
                scene.Children.Add(new Border
                {
                    Child = sample, Margin = new(12, 14, 12, 78), Padding = new(8, 2, 8, 2), CornerRadius = new(4),
                    Background = preset.Shade ? new SolidColorBrush(Colors.Black) { Opacity = .7 } : null,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = preset.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom
                });
            }

            var row = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(14) };
            var timeline = new Grid
            {
                Height = value.TimelineThickness, Background = (Brush)App.Current.Resources["PlayerTrack"],
                CornerRadius = new(5), FlowDirection = FlowDirection.LeftToRight
            };
            for (int i = 0; i < 5; i++) timeline.ColumnDefinitions.Add(new());
            var fill = new Border
            {
                Background = value.TimelineColor == TimelineColor.Accent && draftAccent != null ?
                    draftAccent : PlayerVisuals.Timeline(value.TimelineColor)
            };
            Grid.SetColumnSpan(fill, 2);
            timeline.Children.Add(fill);
            if (value.ChapterMarkers)
            {
                foreach (int column in new[] { 1, 3, 4 })
                {
                    var mark = new Border { Background = new SolidColorBrush(Colors.Black), Width = 2, HorizontalAlignment = HorizontalAlignment.Left };
                    Grid.SetColumn(mark, column);
                    timeline.Children.Add(mark);
                }
            }
            row.Children.Add(timeline);

            var bar = new Grid { ColumnSpacing = 4, CornerRadius = new(12) };
            var surface = draftGlass ?? (Brush)App.Current.Resources["PlayerGroupGlass"];
            if (value.Layout == PlayerControlLayout.Unified) bar.Background = surface;
            bar.ColumnDefinitions.Add(new());
            bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new());
            bool minimal = value.Layout == PlayerControlLayout.Minimal;
            var center = Group(1, HorizontalAlignment.Center);
            if (!minimal && value.IsVisible(PlayerTool.Rewind)) Jump(center, $"−{value.BackSeconds}");
            Icon(center, "\uE768");
            if (!minimal && value.IsVisible(PlayerTool.Forward)) Jump(center, $"+{value.ForwardSeconds}");
            if (!minimal && value.IsVisible(PlayerTool.Volume)) Icon(Group(0, HorizontalAlignment.Left), "\uE767");
            var options = Group(2, HorizontalAlignment.Right);
            if (!minimal)
                foreach (var tool in value.Tools().Where(value.IsVisible).Take(2))
                    Icon(options, tool switch
                    {
                        PlayerTool.Next => "\uE893", PlayerTool.Resize => "\uE9A6", PlayerTool.Speed => "\uEC4A",
                        PlayerTool.Sources => "\uE8A9", PlayerTool.Chapters => "\uE8FD", PlayerTool.Audio => "\uE8D6",
                        PlayerTool.Subtitles => "\uE7F0", _ => "\uE740"
                    });
            Icon(options, "\uE713");
            row.Children.Add(bar);
            scene.Children.Add(row);

            StackPanel Group(int column, HorizontalAlignment alignment)
            {
                var group = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 9, HorizontalAlignment = alignment,
                    CornerRadius = new(18), Padding = new(10, 7, 10, 7),
                    Background = value.Layout == PlayerControlLayout.Floating ? surface : null
                };
                Grid.SetColumn(group, column);
                bar.Children.Add(group);
                return group;
            }
        }
    }

    private static void Icon(StackPanel group, string glyph) =>
        group.Children.Add(new FontIcon { Glyph = glyph, FontSize = 15, Foreground = (Brush)App.Current.Resources["PlayerInk"] });

    private static void Jump(StackPanel group, string label) =>
        group.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)App.Current.Resources["PlayerInk"] });
}
