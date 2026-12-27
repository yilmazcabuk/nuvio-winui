using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Library;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Player;
using Nuvio.Domain.Library;

namespace Nuvio.Desktop.Home;

/// <summary>Navigation lifetime for an unlocked profile. Preserve the underlying feed and its scroll offsets.</summary>
internal sealed class ProfileBrowser
{
    private readonly ProfileServices profile;
    private readonly VideoPicker picker;
    private readonly ContentControl screen;
    private readonly ContentControl overlay;
    private readonly AppWindow window;
    private readonly HomeViewModel model;
    private readonly HomeView home;
    private PlaybackHost? playback;
    private bool cancelled;
    private bool busy;
    private bool returning;
    private bool Fullscreen => window.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    public ProfileBrowser(ProfileServices profile, VideoPicker picker, ContentControl screen,
        ContentControl overlay, AppWindow window, HomeViewModel model, Action switchProfile, Action signOut)
    {
        this.profile = profile;
        this.picker = picker;
        this.screen = screen;
        this.overlay = overlay;
        this.window = window;
        this.model = model;
        home = new HomeView(model);
        home.SetFullscreen(Fullscreen);
        home.ExitRequested += signOut;
        home.SwitchRequested += switchProfile;
        home.FullscreenRequested += ToggleFullscreen;
        home.DetailsRequested += Inspect;
        home.ProviderRequested += () => RunAsync(async () => await ConfigureAsync());
        home.OpenRequested += () => RunAsync(async () =>
        {
            if (await picker.ChooseAsync() is { } path && !cancelled)
                await PlayAsync(await model.AddAsync(path));
        });
    }

    public void Start(string? video)
    {
        screen.Content = home;
        RunAsync(async () =>
        {
            await model.RestoreProviderAsync();
            if (video == null) await model.ReloadAsync();
            else await PlayAsync(await model.AddAsync(video));
        });
    }

    private async Task<bool> ConfigureAsync()
    {
        var dialog = new ProviderDialog(profile.Catalog, model.Lifetime) { XamlRoot = screen.XamlRoot };
        home.SetCovered(true);
        try { await dialog.ShowAsync(); }
        finally
        {
            if (!cancelled && overlay.Content == null) home.SetCovered(false);
        }
        if (!dialog.Changed || cancelled) return false;
        model.Error = "";
        await model.ReloadAsync();
        if (profile.Catalog.Current is { Titles.Count: 0 } && model.Shelf.Count == 0)
            model.Error = "This add-on has no browsable movies or series. Choose another add-on in Settings.";
        return true;
    }

    private async void RunAsync(Func<Task> action)
    {
        if (busy || cancelled) return;
        busy = true;
        screen.IsEnabled = overlay.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (cancelled) { }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or
            UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            if (cancelled) return;
            await ClosePlayerAsync();
            ShowFeed();
            model.Error = "Could not open the video or update this library. Check file access and try again.";
        }
        finally
        {
            busy = false;
            if (!cancelled) screen.IsEnabled = overlay.IsEnabled = true;
        }
    }

    private void Inspect(LibraryEntry entry)
    {
        if (busy || cancelled) return;
        var details = new DetailsView(entry);
        details.BackRequested += (_, _) => ShowFeed();
        if (entry.File is { } video)
        {
            details.PlayRequested += (_, _) => RunAsync(() => PlayAsync(video));
            details.RemoveRequested += (_, _) => RunAsync(async () =>
            {
                await model.RemoveAsync(video);
                if (!cancelled) ShowFeed();
            });
        }
        ShowOverlay(details);
    }

    private void ShowFeed()
    {
        overlay.Content = null;
        overlay.Visibility = Visibility.Collapsed;
        screen.Visibility = Visibility.Visible;
        home.SetCovered(false);
    }

    private void ShowOverlay(UIElement content)
    {
        home.SetCovered(true);
        screen.Visibility = Visibility.Collapsed;
        overlay.Content = content;
        overlay.Visibility = Visibility.Visible;
    }

    private void ToggleFullscreen()
    {
        window.SetPresenter(Fullscreen ? AppWindowPresenterKind.Default : AppWindowPresenterKind.FullScreen);
        home.SetFullscreen(Fullscreen);
    }

    private async Task PlayAsync(LocalVideo video)
    {
        if (cancelled || playback != null) return;
        playback = new PlaybackHost(profile.CreatePlayback());
        playback.ToggleFullscreen += ToggleFullscreen;
        playback.SaveFailed += SaveFailed;
        playback.Back += ReturnFromPlayback;
        var player = await playback.OpenAsync(profile.Library.LocalPlayback(video), Fullscreen);
        if (player != null && !cancelled) ShowOverlay(player);
    }

    private void ReturnFromPlayback()
    {
        if (returning || cancelled) return;
        RunAsync(async () =>
        {
            returning = true;
            try
            {
                await ClosePlayerAsync();
                if (cancelled) return;
                ShowFeed();
                await model.ReloadAsync();
            }
            finally { returning = false; }
        });
    }

    private void SaveFailed() => model.Error = "Could not save your playback position on this PC.";

    private async Task ClosePlayerAsync()
    {
        if (playback == null) return;
        try { await playback.CloseAsync(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { SaveFailed(); }
        finally { playback = null; }
    }

    public void Cancel()
    {
        cancelled = true;
        home.SetCovered(true);
        model.Cancel();
    }

    public Task StopAsync()
    {
        Cancel();
        return ClosePlayerAsync();
    }
}
