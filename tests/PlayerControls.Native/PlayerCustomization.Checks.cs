using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Player.Controls;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;
using global::Windows.System;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal static async Task CheckCustomizationsAsync(Window window, List<string> results)
    {
        void Check(bool ok, string title)
        {
            if (!ok) throw new InvalidOperationException(title);
            results.Add(title);
        }

        var editor = new PlayerCustomizationPanel();
        window.Content = new ScrollViewer { Content = editor };
        await Task.Delay(90);
        var changes = 0;
        editor.Changed += () => changes++;
        editor.Value = new()
        {
            Layout = PlayerControlLayout.Unified, Hidden = PlayerTool.Volume | PlayerTool.Rewind,
            ToolOrder = "Speed,Next,Resize,Sources,Chapters,Audio,Subtitles,Fullscreen",
            BackSeconds = 5, ForwardSeconds = 30, AutoHideMilliseconds = 0, HoldSpeed = 2.5,
            Intro = IntroMode.Automatic, NextEpisode = NextEpisodeMode.Countdown, CountdownSeconds = 3,
            TimelineColor = TimelineColor.Coral, TimelineThickness = 8, PreviewWidth = 112, ChapterMarkers = false,
            Caption1 = new("Languages", CaptionTypeface.Georgia, ScalePercent: 120, Top: true)
        };
        var sections = ((StackPanel)editor.Content).Children.OfType<Expander>().ToArray();
        foreach (var section in sections) section.IsExpanded = true;
        editor.UpdateLayout();
        Check(changes == 0 && sections.Length == 5 && sections.All(section => section.Content != null),
            "Loading a profile expands all player sections without dirtying the draft");
        var bindings = ((StackPanel)sections[3].Content).Children.OfType<ComboBox>().ToArray();
        bindings[2].SelectedIndex = 'Q' - 'A';
        var preset = ((StackPanel)sections[4].Content).Children.OfType<ComboBox>().Single();
        preset.SelectedIndex = 1;
        Check(changes == 2 && editor.Value.Shortcuts.Forward == 'Q' && editor.Value.SelectedCaption == 1,
            "Keyboard and subtitle choices update the player draft");
        var caption = ((StackPanel)sections[4].Content).Children.OfType<StackPanel>().Single();
        caption.Children.OfType<TextBox>().Single().Text = "Evening";
        Check(editor.Value.Caption1?.Name == "Evening" && ((ComboBoxItem)preset.SelectedItem).Content as string == "Evening",
            "Named subtitle preset follows the selected slot");
        using var media = new MediaFixture();
        var player = new PlayerView(media, "Custom player", window.AppWindow);
        try
        {
            player.Customize(editor.Value, new());
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = player;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            player._timer.Stop();
            player.ArrangeControls();
            Check(player.VolumeGroup.Visibility == Visibility.Collapsed && player.Rewind.Visibility == Visibility.Collapsed &&
                player.TransportBar.Background != null && player.Tools.Children[0] == player.Speed &&
                player.Played.Height == 8 && player.PreviewFrame.Width == 112 && player._captionScale == 1.2 &&
                player.Captions.VerticalAlignment == VerticalAlignment.Top, "Toolbar order, timeline, visibility and captions apply together");

            var now = Environment.TickCount64;
            Check(player.RouteKey(VirtualKey.Q) && !player.RouteKey(VirtualKey.L), "Unbound playback letter is released");
            player.RenderFrame(now + 200);
            Check(media.Snapshot.Position.TotalSeconds == 60, "Custom jump interval reaches the decoder");
            player._awaitingSeek = false;
            player.ConfigureOverlay(null, (PlayerChapter[])[new(TimeSpan.FromSeconds(55), "Intro"), new(TimeSpan.FromSeconds(80), "Chapter 1")], null);
            player.RenderFrame(now + 250);
            player.RenderFrame(now + 450);
            Check(media.Snapshot.Position.TotalSeconds == 80 && player.ChapterMarks.Children.Count == 0,
                "Intro auto-skip uses chapter data even with markers hidden");
            player._sleep.StartMinutes(10, now);
            player.ShowSleepTimer();
            Check(player.MenuOpen && player.PanelTitle.Text.Contains("10 min"), "Sleep timer menu reports time left");
            player.CloseMenu();
            player._sleep.Cancel();

            var loads = 0;
            var started = false;
            player.EnableStreams((next, _, _) =>
            {
                loads++;
                return Task.FromResult<IReadOnlyList<StreamOption>>((StreamOption[])[new("1080p", "", "https://example.test/video")]);
            }, (next, _) => started = next, true);
            media.Snapshot = media.Snapshot with { IsEnded = true };
            player.RenderFrame(now + 500);
            player.RenderFrame(now + 3499);
            Check(player.MenuOpen && loads == 0, "Countdown waits before requesting a source");
            player.CloseMenu();
            Check(!player.ContinuePlayback(media.Snapshot, now + 3500) && loads == 0,
                "Cancelling the countdown leaves the provider untouched");
            player.ContinuePlayback(media.Snapshot with { IsEnded = false }, now + 3500);
            player.RenderFrame(now + 3500);
            player.RenderFrame(now + 6500);
            Check(started && loads == 1, "Countdown advances exactly once");
        }
        finally { player.Detach(); }
    }
}
