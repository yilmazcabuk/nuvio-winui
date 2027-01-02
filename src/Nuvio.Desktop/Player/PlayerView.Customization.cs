using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Application.Player.Controls;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private PlayerCustomization _custom = new();
    private PlaybackSleepTimer _sleep = new();
    private bool _skippedIntro;
    private string _keys = PlayerShortcuts.Defaults;
    private PlayerTool[] _priority = [PlayerTool.Fullscreen, PlayerTool.Subtitles, PlayerTool.Next, PlayerTool.Chapters,
        PlayerTool.Audio, PlayerTool.Sources, PlayerTool.Speed, PlayerTool.Resize];

    internal void Customize(PlayerCustomization custom, PlaybackSleepTimer sleep)
    {
        _custom = custom;
        _sleep = sleep;
        _overlay.AutoHideMilliseconds = custom.AutoHideMilliseconds;
        var keys = custom.Shortcuts;
        _keys = keys.Letters();
        var labels = UiStrings.Current;
        if (keys.Play == 'K') AutomationProperties.SetAcceleratorKey(PlayPause, "K");
        else ShortcutTip(PlayPause, labels[LabelKey.WindowsPlayPause], keys.Play);
        ShortcutTip(Mute, labels[LabelKey.WindowsMuteUnmute], keys.Mute);
        ShortcutTip(PictureInPicture, labels[LabelKey.ComposePlayerPictureInPicture], keys.PictureInPicture);
        ShortcutTip(Audio, labels[LabelKey.ComposePlayerAudioTracks], keys.Audio);
        ShortcutTip(Subtitles, labels[LabelKey.ComposePlayerSubtitles], keys.Subtitles);
        IsFullscreen = _fullscreen;
        SetJump(Rewind, custom.BackSeconds, keys.Back);
        SetJump(Forward, custom.ForwardSeconds, keys.Forward);
        SeekRail.Height = Played.Height = ChapterMarks.Height = custom.TimelineThickness;
        SeekRail.CenterPoint = Played.CenterPoint = new(0, custom.TimelineThickness / 2f, 0);
        Played.Background = Playhead.Fill = PlayerVisuals.Timeline(custom.TimelineColor);
        PreviewFrame.Width = custom.PreviewWidth;
        PreviewFrame.Height = custom.PreviewWidth * 9d / 16;
        if (custom.Layout != PlayerControlLayout.Floating)
        {
            foreach (var group in new[] { VolumeGroup, TransportGroup, ToolsGroup })
            {
                group.Background = null;
                group.BorderThickness = new(0);
            }
            if (custom.Layout == PlayerControlLayout.Unified)
            {
                TransportBar.Background = (Brush)App.Current.Resources["PlayerGroupGlass"];
                TransportBar.CornerRadius = new(18);
            }
        }
        if (custom.ToolOrder != PlayerCustomization.DefaultOrder)
        {
            _priority = custom.Tools();
            foreach (var tool in _priority)
            {
                var button = ToolButton(tool);
                Tools.Children.Remove(button);
                Tools.Children.Add(button);
            }
            Tools.Children.Remove(PlayerSettings);
            Tools.Children.Add(PlayerSettings);
        }
        if (custom.Caption(custom.SelectedCaption) is { } preset) UseCaption(preset);
    }

    private static void ShortcutTip(Button button, string description, char key, bool escape = false)
    {
        AutomationProperties.SetAcceleratorKey(button, key.ToString());
        ToolTipService.SetToolTip(button, escape ? $"{description} ({key}, Esc)" : $"{description} ({key})");
    }

    private static void SetJump(Button button, int seconds, char key)
    {
        var name = AutomationProperties.GetName(button);
        if (seconds != 10)
        {
            name = name.Replace("10", seconds.ToString(), StringComparison.Ordinal);
            AutomationProperties.SetName(button, name);
            var icon = (Canvas)((Viewbox)button.Content).Child;
            while (icon.Children.Count > 1) icon.Children.RemoveAt(1);
            var number = new TextBlock
            {
                Text = seconds.ToString(), Width = 24, TextAlignment = TextAlignment.Center,
                FontSize = 10, IsTextScaleFactorEnabled = false, Foreground = (Brush)App.Current.Resources["PlayerInk"],
                FontFamily = (FontFamily)App.Current.Resources["StrongFace"]
            };
            Canvas.SetTop(number, 5);
            icon.Children.Add(number);
        }
        ShortcutTip(button, name, key);
    }

    private bool VisibleTool(PlayerTool tool) => _custom.IsVisible(tool) &&
        (_custom.Layout != PlayerControlLayout.Minimal || tool == PlayerTool.Fullscreen);

    private Button ToolButton(PlayerTool tool) => tool switch
    {
        PlayerTool.Next => Next,
        PlayerTool.Resize => Resize,
        PlayerTool.Speed => Speed,
        PlayerTool.Sources => Sources,
        PlayerTool.Chapters => Chapters,
        PlayerTool.Audio => Audio,
        PlayerTool.Subtitles => Subtitles,
        PlayerTool.Fullscreen => Fullscreen,
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };

    private void UseCaption(CaptionPreset preset)
    {
        PrimaryCaption.FontFamily = SecondaryCaption.FontFamily = PlayerVisuals.Font(preset.Typeface);
        PrimaryCaption.Foreground = PlayerVisuals.Ink(preset.Primary);
        SecondaryCaption.Foreground = PlayerVisuals.Ink(preset.Secondary);
        ApplyCaptions(preset.ScalePercent / 100d, preset.Shade, preset.Top, true);
    }
}

internal static class PlayerVisuals
{
    public static Brush Timeline(TimelineColor color)
    {
        if (ProfileAppearance.Contrast.HighContrast || color == TimelineColor.Accent)
            return (Brush)App.Current.Resources["Accent"];
        return new SolidColorBrush(color switch
        {
            TimelineColor.Gold => Colors.Gold,
            TimelineColor.Coral => Colors.Coral,
            TimelineColor.Cyan => Colors.Cyan,
            _ => Colors.White
        });
    }

    public static FontFamily Font(CaptionTypeface typeface) => typeface switch
    {
        CaptionTypeface.Default => (FontFamily)App.Current.Resources["StrongFace"],
        CaptionTypeface.SegoeUI => new("Segoe UI"),
        _ => new(typeface.ToString())
    };

    public static Brush Ink(CaptionColor color) => new SolidColorBrush(color switch
    {
        CaptionColor.Gold => ColorHelper.FromArgb(255, 255, 207, 100),
        CaptionColor.Green => Colors.Lime,
        CaptionColor.Cyan => Colors.Cyan,
        CaptionColor.Yellow => Colors.Yellow,
        _ => Colors.White
    });
}
