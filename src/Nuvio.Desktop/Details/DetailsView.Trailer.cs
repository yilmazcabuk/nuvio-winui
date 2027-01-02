using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Trailers;
using Nuvio.Desktop.Player;
using Nuvio.Domain.Metadata;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private TrailerView? preview;

    internal void EnableTrailers(TrailerPlayback playback)
    {
        preview = new(playback);
        preview.Changed += UpdateTrailer;
        Scene.Children.Insert(1, preview);
    }

    internal void StopPreview() => preview?.Stop();

    private void UpdateTrailer()
    {
        if (preview == null) return;
        var clip = titleDetails?.Trailer;
        TrailerControls.Visibility = Show(clip != null);
        var external = clip?.YouTubeId != null;
        var strings = UiStrings.Current;
        var toggle = external ? $"{TrailerText.Text} · YouTube"
            : !preview.Active ? TrailerText.Text : strings.Format(LabelKey.WindowsActionTarget,
                strings[preview.Paused ? LabelKey.ActionResume : LabelKey.ComposeActionPause], TrailerText.Text);
        TrailerIcon.Glyph = external ? "\uE8A7" : preview.Active && !preview.Paused ? "\uE769" : "\uE768";
        TrailerText.Visibility = Show(!preview.Active);
        AutomationProperties.SetName(TrailerToggle, toggle);
        ToolTipService.SetToolTip(TrailerToggle, toggle);
        TrailerStop.Visibility = TrailerSound.Visibility = Show(preview.Active);
        TrailerSoundIcon.Glyph = preview.Muted ? "\uE74F" : "\uE767";
        var label = strings.Format(LabelKey.WindowsActionTarget,
            strings[preview.Muted ? LabelKey.ComposePlayerUnmute : LabelKey.ComposePlayerMute], TrailerText.Text);
        AutomationProperties.SetName(TrailerSound, label);
        ToolTipService.SetToolTip(TrailerSound, label);
        ArrangeActions();
    }

    private async void ToggleTrailer(object sender, RoutedEventArgs args)
    {
        if (preview == null || titleDetails?.Trailer is not { } clip) return;
        if (preview.Active) preview.TogglePause();
        else if (clip.Video != null) await preview.PlayAsync(clip);
        else if (Trailer.YouTube(clip.YouTubeId) is { } youtube)
        {
            try
            {
                var url = new Uri($"https://www.youtube.com/watch?v={youtube.YouTubeId}");
                if (await global::Windows.System.Launcher.LaunchUriAsync(url)) return;
            }
            catch (System.Runtime.InteropServices.COMException) { }
            Status.Text = UiStrings.Current[LabelKey.WindowsTrailerOpenFailed];
            FormFeedback.Announce(Status);
            Supplement.Visibility = Status.Visibility = Visibility.Visible;
        }
    }

    private void TrailerVolume(object sender, RoutedEventArgs args) => preview?.ToggleMute();
    private void CloseTrailer(object sender, RoutedEventArgs args) => StopPreview();
}
