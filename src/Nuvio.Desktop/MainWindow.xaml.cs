using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Accounts;
using Nuvio.Desktop.Home;
using Nuvio.Desktop.Profiles;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Migration;
using Nuvio.Windows.Integration;
using Windows.Graphics;

namespace Nuvio.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly DesktopServices services = new();
    private readonly CancellationTokenSource lifetime = new();
    private SignInViewModel? signIn;
    private IAccountSession? account;
    private IReadOnlyList<AccountProfile> profiles = [];
    private ProfileBrowser? browser;
    private string server = "";
    private Task? logout;
    private Task stopping = Task.CompletedTask;

    public MainWindow(string root, LocalDiagnostics diagnostics, bool sandbox)
    {
        InitializeComponent();
        if (UiStrings.Current.IsRightToLeft) Root.FlowDirection = FlowDirection.RightToLeft;
        preferences = new WindowsPreferencesStore(root);
        this.diagnostics = diagnostics;
        this.sandbox = sandbox;
        InitializeWindows();
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            // Keep the system drag region and caption buttons over the app's own background.
            ExtendsContentIntoTitleBar = true;
            var bar = AppWindow.TitleBar;
            bar.PreferredHeightOption = TitleBarHeightOption.Tall;
            bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonForegroundColor = Microsoft.UI.Colors.White;
            bar.ButtonInactiveForegroundColor = Microsoft.UI.Colors.LightGray;
        }

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var density = Nuvio.Windows.WindowMetrics.Density(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var width = Math.Min((int)(1280 * density), area.Width);
        var height = Math.Min((int)(820 * density), area.Height);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        Root.Loaded += Start;
        navigation.Tick += Navigate;
        AppWindow.Closing += OnClosing;
        Closed += (_, _) => services.Dispose();
    }

    private void TrackTitleBar(XamlRoot root)
    {
        var layout = (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
        var window = AppWindow;
        root.Changed += Resize;
        window.Changed += OnWindowChanged;
        Closed += (_, _) =>
        {
            root.Changed -= Resize;
            window.Changed -= OnWindowChanged;
        };
        Update();

        void Resize(XamlRoot sender, XamlRootChangedEventArgs args) => Update();
        void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (args.DidPresenterChange) Update();
        }

        void Update()
        {
            // AppWindow reports physical pixels. XAML margins use effective pixels.
            var height = window.Presenter.Kind == AppWindowPresenterKind.FullScreen
                ? 0 : Math.Ceiling(window.TitleBar.Height / root.RasterizationScale);
            if (height == layout.Inset.Top) return;
            layout.SetHeight(height);
            CaptionShade.Height = height * 2;
        }
    }

    private void Start(object sender, RoutedEventArgs args)
    {
        Root.Loaded -= Start;
        if (ExtendsContentIntoTitleBar) TrackTitleBar(Root.XamlRoot);
        if (Environment.GetCommandLineArgs().Length == 1) LaunchMark.Show(Root);
        // Let WinUI finish window activation and the first layout before attaching a page.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, OpenInitialPage);
    }

    private async void OpenInitialPage()
    {
        if (lifetime.IsCancellationRequested) return;
        var command = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (command is ["--guest"]) ShowGuest();
        else if (command is ["--play", var path]) ShowGuest(video: path);
        else if (command is ["--profile-copy", ..])
        {
            try
            {
                if (command.Length != 2) throw new ArgumentException();
                var copy = await services.OpenGuestCopyAsync(command[1], lifetime.Token);
                Browse(copy, null, [], "Imported library", null);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception e) when (e is MigrationException or IOException or InvalidDataException or
                ArgumentException or UnauthorizedAccessException)
            {
                ShowSignIn("Could not open the guest copy. Choose the workspace created by ProfileMigration on this PC.");
            }
        }
        else if (command is ["--catalog", var directory, ..] &&
                 (command.Length == 2 || command is [_, _, "--play", _]))
        {
            try
            {
                var catalog = await DesktopServices.ReadCatalogAsync(directory, lifetime.Token);
                ShowGuest(directory, catalog.Titles, command.Length == 4 ? command[3] : null, catalog.Name);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                ShowSignIn();
                await new Microsoft.UI.Xaml.Controls.ContentDialog
                {
                    XamlRoot = Root.XamlRoot, Title = "Could not open the catalog",
                    Content = "Check films.json and the artwork in the selected folder.", CloseButtonText = "Close"
                }.ShowAsync();
            }
        }
        else
        {
            ShowSignIn();
            await signIn!.RestoreAsync();
        }
    }

    private void ShowSignIn(string warning = "")
    {
        DesktopServices.ResetCatalog();
        signIn = new(services.Accounts, server, () => ShowGuest(), (session, available) =>
        {
            account = session;
            profiles = available;
            server = session.Server;
            signIn = null;
            ShowProfiles();
        }, warning);
        Screen.Content = new SignInView(signIn);
    }

    private async void ShowProfiles(bool refresh = false)
    {
        await LeaveProfileAsync();
        if (lifetime.IsCancellationRequested || account is not { } session) return;
        if (refresh) profiles = [];
        var picker = new ProfilePicker(services.Accounts, session, profiles,
            (profile, unlocked) => Browse(services.ForAccount(session, unlocked), profile, unlocked.LegacyTitles,
                UiStrings.Current[LabelKey.ComposeNavLibrary], null),
            SignOut, updated => profiles = updated);
        Screen.Content = picker;
        if (refresh) await picker.RefreshAfterRetirementAsync();
    }

    private void ShowGuest(string? catalog = null, IReadOnlyList<LibraryTitle>? titles = null,
        string? video = null, string? heading = null)
    {
        if (signIn != null) server = signIn.Server;
        signIn = null;
        Browse(services.ForGuest(catalog), null, titles ?? [], heading ?? UiStrings.Current[LabelKey.ComposeNavLibrary], video);
    }

    private void Browse(ProfileServices profile, AccountProfile? identity,
        IReadOnlyList<LibraryTitle> titles, string heading, string? video)
    {
        if (lifetime.IsCancellationRequested) return;
        var model = new HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
            profile.NextUp, titles, identity, heading, profile.Tracking, profile.Collections);
        if (identity?.AvatarId != null && identity.AvatarUrl == null && account is { IsLegacy: false } session &&
            Screen.Content is ProfilePicker picker)
            _ = model.ResolveProfileIconAsync(services.Accounts, session, picker.Avatars);
        model.ProfileRetired += () => ShowProfiles(refresh: true);
        browser = new ProfileBrowser(profile, new VideoPicker(this), Screen, Overlay, AppWindow, model,
            () => ShowProfiles(), SignOut);
        AttachProfile(browser, profile.DirectoryPath);
        browser.Start(video);
        if (links.Count > 0) navigation.Start();
    }

    private Task LeaveProfileAsync()
    {
        if (Screen.Content is ProfilePicker picker) picker.Cancel();
        if (browser != null)
        {
            ClearLinks();
            stopping = Task.WhenAll(DetachProfileAsync(), browser.StopAsync());
        }
        browser = null;
        Screen.Content = Overlay.Content = null;
        Screen.IsEnabled = Overlay.IsEnabled = true;
        Screen.Visibility = Visibility.Visible;
        Overlay.Visibility = Visibility.Collapsed;
        Settings.ProfileAppearance.Reset();
        return stopping;
    }

    private async void SignOut()
    {
        await LeaveProfileAsync();
        if (lifetime.IsCancellationRequested) return;
        Screen.IsEnabled = false;
        var attempt = LogoutAsync();
        logout = attempt;
        var warning = await attempt;
        if (lifetime.IsCancellationRequested) return;
        ShowSignIn(warning);
        Screen.IsEnabled = true;
    }

    private async Task<string> LogoutAsync(bool closing = false)
    {
        if (account is not { } session) return "";
        account = null;
        profiles = [];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            if (closing) await services.Accounts.CloseAsync(session, timeout.Token);
            else await services.Accounts.LogoutAsync(session, timeout.Token);
            return "";
        }
        catch (AccountException e)
        {
            return $"Could not confirm sign-out. {e.Message}";
        }
        catch (OperationCanceledException) { return "Sign-out timed out. The server session may still be active."; }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        if (lifetime.IsCancellationRequested) return;
        if (tray?.CanHide() == true)
        {
            sender.Hide();
            return;
        }
        Shutdown();
    }

    private void Shutdown()
    {
        if (lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        ClearLinks();
        var shell = StopWindowsAsync();
        Root.IsHitTestVisible = false;
        var pending = signIn?.StopAsync() ?? Task.CompletedTask;
        if (Screen.Content is ProfilePicker picker) picker.Cancel();
        var stop = browser?.StopAsync(exitingApp: true) ?? stopping;
        var disconnect = account == null ? logout ?? Task.CompletedTask : LogoutAsync(closing: true);
        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.WhenAll(stop, disconnect, pending, shell);
            AppWindow.Closing -= OnClosing;
            Close();
        });
    }
}
