using System.Globalization;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Library;
using global::Windows.System;
using global::Windows.UI.Core;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView : UserControl
{
    private readonly bool _local;
    private bool _expanded;

    public event EventHandler? BackRequested;
    public event EventHandler? PlayRequested;
    public event EventHandler? SourcesRequested;
    public event EventHandler? RemoveRequested;

    public DetailsView(LibraryEntry entry)
    {
        InitializeComponent();
        _local = entry.File != null;
        var title = entry.Title;
        Heading.Text = title.Name;
        Backdrop.VideoPath = entry.File?.Path;
        Backdrop.SourcePath = title.Background ?? title.Poster;
        string? year = title.ReleaseInfo?.Trim() is { Length: >= 4 } release ? release[..4] : null;
        Metadata.Text = string.Join("    ", new[] { year, title.Runtime }.Where(value => value != null));
        if (Metadata.Text.Length == 0)
        {
            Metadata.Text = title.ContentType switch
            {
                "movie" => "Movie",
                "series" => "Series",
                "local" => "Local video",
                var type => type
            };
        }
        if (title.ImdbRating is > 0 and <= 10)
        {
            RatingValue.Text = title.ImdbRating.Value.ToString("0.0", CultureInfo.InvariantCulture);
            Rating.Visibility = Visibility.Visible;
        }

        Genres.Text = string.Join(" • ", title.Genres.Where(g => !string.IsNullOrWhiteSpace(g)).Take(4));
        if (Genres.Text.Length == 0) Genres.Visibility = Visibility.Collapsed;
        Synopsis.IsTextTrimmedChanged += (_, _) => RefreshExpandButton();
        Synopsis.Text = title.Description?.Trim() ?? "";
        if (Synopsis.Text.Length == 0) Synopsis.Visibility = Visibility.Collapsed;

        bool series = title.ContentType.Equals("series", StringComparison.OrdinalIgnoreCase);
        bool playable = _local || series || title.ContentType.Equals("movie", StringComparison.OrdinalIgnoreCase);
        LocalActions.Visibility = _local ? Visibility.Visible : Visibility.Collapsed;
        Actions.Visibility = playable ? Visibility.Visible : Visibility.Collapsed;
        Unavailable.Visibility = playable ? Visibility.Collapsed : Visibility.Visible;
        if (entry.File != null)
        {
            var extension = Path.GetExtension(entry.File.Path).TrimStart('.').ToUpperInvariant();
            Metadata.Text = $"Local video    {extension}";
            if (entry.Progress is { DurationMs: > 0 } stored)
                Metadata.Text += $"    {Clock(stored.DurationMs)}";
        }
        if (entry.Progress is { IsCompleted: true } && !series) Metadata.Text += "    Watched";
        if (series) PlayText.Text = "Choose episode";
        if (entry.CanResume && entry.Progress is { } resume)
        {
            string at = Clock(resume.ResumePosition(0));
            if (!series) PlayText.Text = $"Resume at {at}";
            else if (resume.Session is { SeasonNumber: int season, EpisodeNumber: int number } &&
                     !string.IsNullOrWhiteSpace(resume.Session.VideoId))
                PlayText.Text = $"Resume S{season} E{number} at {at}";
        }
        AutomationProperties.SetName(Play, PlayText.Text);
    }

    private static string Clock(long milliseconds)
    {
        long seconds = milliseconds / 1000;
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
    }

    private void ViewLoaded(object sender, RoutedEventArgs args) =>
        (Actions.Visibility == Visibility.Visible ? Play : Back).Focus(FocusState.Programmatic);

    private void UpdateLayoutMetrics(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        int inset = width switch { >= 1440 => 32, >= 1024 => 28, >= 768 => 24, _ => 16 };
        double available = Math.Max(0, width - 2 * inset);
        Back.Margin = new Thickness(inset, args.NewSize.Height >= 500 ? 32 : 12, 0, 16);
        Info.Margin = new Thickness(inset, 0, inset, args.NewSize.Height >= 500 ? 40 : 16);
        Info.Width = Math.Min(available, 760 - inset - 32);
        Actions.Width = Math.Min(520, Info.Width);
        Heading.FontSize = Math.Clamp(width / 16, 32, 51.84);
        Heading.LineHeight = Heading.FontSize * 52 / 48;
    }

    private void ViewportChanged(object sender, SizeChangedEventArgs args) =>
        Hero.MinHeight = args.NewSize.Height;

    private void RefreshExpandButton() =>
        Expand.Visibility = _expanded || Synopsis.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;

    private void ToggleSynopsis(object sender, RoutedEventArgs args)
    {
        _expanded = !_expanded;
        Synopsis.MaxLines = _expanded ? 0 : 4;
        ExpandText.Text = _expanded ? "Show less" : "Show more";
        Chevron.Glyph = _expanded ? "\uE70E" : "\uE70D";
        RefreshExpandButton();
    }

    private void GoBack(object sender, RoutedEventArgs args) => BackRequested?.Invoke(this, EventArgs.Empty);

    private void NavigateBack(object sender, KeyRoutedEventArgs args)
    {
        bool altLeft = args.Key == VirtualKey.Left &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        if (!altLeft && args.Key is not (VirtualKey.Back or VirtualKey.GoBack or VirtualKey.Escape or VirtualKey.GamepadB))
            return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void HandleMouseButton(object sender, PointerRoutedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
        args.Handled = true;
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void StartPlayback(object sender, RoutedEventArgs args)
    {
        if (_local) PlayRequested?.Invoke(this, EventArgs.Empty);
        else SourcesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveFromLibrary(object sender, RoutedEventArgs args)
    {
        if (_local) RemoveRequested?.Invoke(this, EventArgs.Empty);
    }
}
