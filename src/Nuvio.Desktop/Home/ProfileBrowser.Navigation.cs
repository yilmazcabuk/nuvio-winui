using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Downloads;
using Nuvio.Desktop.Player;
using Nuvio.Desktop.Streams;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    // Keep pages mounted so Back does not run Loaded again and lose a folder, date or scroll position.
    private readonly Grid pages = new();
    private readonly Dictionary<UIElement, Control?> returnTo = [];
    private Control? restoreFocus;
    private bool restoringPage;
    internal UIElement? CurrentPage => pages.Children.LastOrDefault();
    internal event Action? PageChanged;

    private Control? FocusedControl() => screen.XamlRoot is { } root
        ? FocusManager.GetFocusedElement(root) as Control : null;

    private void RestoreFocus()
    {
        if (CurrentPage == null && home.RestorePoster()) return;
        if (restoreFocus is { IsLoaded: true, IsEnabled: true } target && target.Focus(FocusState.Programmatic)) return;
        if (CurrentPage is DetailsView details) details.FocusPrimaryAction();
        else if (CurrentPage is { } page && FocusManager.FindFirstFocusableElement(page) is Control first)
            first.Focus(FocusState.Programmatic);
    }

    private void RemoveSources(bool keepParty = false)
    {
        if (sources == null) return;
        if (!keepParty) DiscardSuspendedParty();
        sources.Cancel();
        if (CurrentPage is PlayerView player) returnTo[player] = returnTo[sources];
        returnTo.Remove(sources);
        pages.Children.Remove(sources);
        sources = null;
    }

    private void GoBack()
    {
        if (cancelled || CurrentPage is not { } current) return;
        restoreFocus = returnTo[current];
        if (current is StreamsView) RemoveSources();
        else
        {
            pages.Children.Remove(current);
            returnTo.Remove(current);
        }

        if (CurrentPage is { } previous)
        {
            previous.Visibility = Visibility.Visible;
            Settings.ProfileAppearance.SetArtworkAccent(ArtworkAccent(previous));
            if (previous is DownloadsView downloads)
            {
                downloads.SetFullscreen(Fullscreen);
                downloads.RefreshOnReturn();
            }
            if (pages.Children.OfType<DetailsView>().LastOrDefault() is { } details)
            {
                UpdateProviderHint(details);
                if (model.Find(details.Entry) is { } latest)
                {
                    details.UpdateEntry(latest);
                    sources?.UpdateEntry(latest);
                }
            }
            DesktopMotion.Reveal(previous, 160, fastOutSlowIn: true);
            PageChanged?.Invoke();
        }
        else ShowFeed();
        if (busy) restoringPage = true;
        else
        {
            RestoreFocus();
            restoreFocus = null;
        }
    }

    private void ShowFeed()
    {
        DiscardSuspendedParty();
        var returningFromPage = screen.Visibility == Visibility.Collapsed;
        sources?.Cancel();
        sources = null;
        pages.Children.Clear();
        returnTo.Clear();
        overlay.Content = null;
        overlay.Visibility = Visibility.Collapsed;
        screen.Visibility = Visibility.Visible;
        home.SetCovered(false);
        PageChanged?.Invoke();
        if (returningFromPage) DesktopMotion.Reveal(home);
    }

    private void ShowOverlay(UIElement content, bool keepParty = false)
    {
        if (!keepParty && content is not StreamsView) DiscardSuspendedParty();
        var previous = CurrentPage;
        var focus = busy ? restoreFocus : FocusedControl();
        restoringPage = false;
        if (previous is DetailsView details) details.StopPreview();
        if (previous is PlayerView || previous is StreamsView && content is StreamsView)
        {
            // A source switch replaces the outgoing view without adding another Back step.
            focus = returnTo[previous];
            returnTo.Remove(previous);
            pages.Children.Remove(previous);
        }
        else if (previous != null) previous.Visibility = Visibility.Collapsed;
        else
        {
            home.SetCovered(true);
            screen.Visibility = Visibility.Collapsed;
            overlay.Content = pages;
            overlay.Visibility = Visibility.Visible;
        }
        returnTo[content] = focus;
        pages.Children.Add(content);
        Settings.ProfileAppearance.SetArtworkAccent(ArtworkAccent(content));
        PageChanged?.Invoke();
        if (content is PlayerView) return;
        if (content is StreamsView || previous is StreamsView) DesktopMotion.Reveal(content, 160, fastOutSlowIn: true);
        else if (content is not DetailsView) DesktopMotion.Reveal(content, offsetY: 5);
    }

    private static int? ArtworkAccent(UIElement page) => page switch
    {
        DetailsView details => details.BackdropAccent,
        StreamsView streams => streams.Accent,
        FilmographyView credits => credits.Accent,
        _ => null
    };
}
