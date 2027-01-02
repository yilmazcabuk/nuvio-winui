using System.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Desktop.Accounts;
using Nuvio.Infrastructure.Accounts;
using Nuvio.Windows.Accounts;

namespace Nuvio.Desktop.Profiles;

public sealed partial class ProfileEditor
{
    internal bool RejectedPinVisible => Error.Visibility == Visibility.Visible && !string.IsNullOrEmpty(Error.Text);
}

public sealed partial class ProfilePicker
{
    // The test entry point replaces App. Only a synthetic handler and a temporary DPAPI store are reachable.
    internal static async Task CheckRestoreAsync(Window window, List<string> results)
    {
        var root = Directory.CreateTempSubdirectory("Nuvio-Picker-");
        using var http = new HttpClient(new ProfilesFixture());
        AccountService Open() => new(new NativeAccountGateway(http, new DpapiSessionStore(root.FullName)));
        var service = Open();
        OpenAccount? account = null;
        UnlockedProfile? selection = null;
        ProfilePicker? picker = null;
        try
        {
            await CheckSignInAsync();
            account = await new AccountEntry(service).SignInAsync(
                ct => service.LoginAsync("https://fixture.invalid", "viewer@example.invalid", "sample", false, ct),
                remember: true, default);
            await ShowAsync();
            Check(picker!.RememberSelection is { Visibility: Visibility.Visible, IsChecked: false },
                "Remembered sign-in starts with profile restoration off");
            DesignGallery.CheckHovers(picker, "Profile picker", Check);
            var cards = DesignGallery.HoverTargets(picker).OfType<Button>()
                .Where(button => button.DataContext is ProfileCard { Profile: not null }).ToArray();
            Check(cards.Length > 0, "Profile previews have realized cards");
            foreach (var button in cards)
            {
                var card = (ProfileCard)button.DataContext;
                picker.Hover(button, null!);
                Check(PreviewMatches(card.Accent.Color) && picker.Backdrop.SourcePath == picker.model.BackgroundFor(card.Profile),
                    "Entering a profile previews its own accent and background");
                picker.Leave(button, null!);
                Check(PreviewMatches(picker.model.DefaultColor) && picker.model.Locked == null && selection == null,
                    "Leaving a profile restores the default accent without choosing it");
            }

            bool PreviewMatches(global::Windows.UI.Color color) =>
                (picker.Accent.Color.R, picker.Accent.Color.G, picker.Accent.Color.B) == (color.R, color.G, color.B);

            await ToggleAsync();
            Check(picker.model.RememberProfile, "Checkbox updates the selection policy");
            await picker.SelectAsync(picker.model.Rows.SelectMany(row => row).Single(card => card.Profile?.ProfileIndex == 2));
            picker.Pin.Password = "4321";
            await picker.SubmitPinAsync();
            Check(selection?.Profile.ProfileIndex == 2, "Verified PIN selects profile two");

            await RestartAsync();
            Check(picker.model.Locked?.Profile?.ProfileIndex == 2 && selection == null,
                "Restart restores the locked profile at the PIN prompt");
            DesignGallery.CheckHovers(picker, "Profile unlock", Check);
            picker.Pin.Password = "1111";
            await picker.SubmitPinAsync();
            Check(selection == null && picker.Pin.Password == "" && picker.model.Error.Length != 0 &&
                AutomationProperties.GetHelpText(picker.Pin) == picker.model.Error &&
                ReferenceEquals(FocusManager.GetFocusedElement(picker.XamlRoot), picker.Pin),
                "Wrong PIN clears the field, associates the error and returns focus without opening the library");
            picker.Pin.Password = "4321";
            await picker.SubmitPinAsync();
            Check(selection?.Profile.ProfileIndex == 2, "Fresh PIN unlocks the restored owner");

            await ShowAsync();
            Check(picker.model.Locked == null && selection == null && picker.RememberSelection.IsChecked == true,
                "Switching profiles always presents the picker");
            await picker.SelectAsync(picker.model.Rows[0][0]);
            await RestartAsync();
            Check(selection?.Profile.ProfileIndex == 1, "Next restart enters the last unlocked profile");
            await ShowAsync();
            await ToggleAsync();
            await picker.SelectAsync(picker.model.Rows[0][0]);
            await RestartAsync();
            Check(selection == null && picker.model.Locked == null && picker.RememberSelection.IsChecked == false,
                "Opt-out restores the picker");

            await picker.SelectAsync(picker.model.Rows.SelectMany(row => row).Single(card => card.Profile?.ProfileIndex == 2));
            Check(ReferenceEquals(FocusManager.GetFocusedElement(picker.XamlRoot), picker.Pin),
                "Selecting a locked profile moves keyboard focus to PIN entry");
            picker.Pin.Password = "1234";
            picker.model.Arrange(1);
            Check(picker.CanGoBack, "PIN entry enables title bar navigation");
            picker.GoBack();
            Check(!picker.CanGoBack && picker.Pin.Password == "" && FocusManager.GetFocusedElement(picker.XamlRoot) is
                Button { DataContext: ProfileCard { Profile.ProfileIndex: 2 } },
                "Back clears the PIN and refocuses the same profile after the rows change");
            await CheckEditorAsync(picker);
            await Plugins.PluginDialog.CheckRemovalAsync(picker.XamlRoot, results);
        }
        finally
        {
            picker?.Cancel();
            if (account != null) await service.CloseAsync(account.Session);
            root.Delete(recursive: true);
        }

        async Task ToggleAsync()
        {
            var peer = new CheckBoxAutomationPeer(picker!.RememberSelection);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            await Task.Yield();
        }

        async Task CheckSignInAsync()
        {
            var accounts = new AccountService(new PendingRestoreGateway());
            var model = new SignInViewModel(accounts, "", () => throw new InvalidOperationException(),
                (_, _) => throw new InvalidOperationException());
            var view = new SignInView(model);
            var layer = new Grid { Children = { view } };
            window.Content = layer;
            window.Activate();
            for (int i = 0; i < 60 && !view.IsLoaded; i++) await Task.Delay(25);
            var reduced = DesktopMotion.Reduced;
            try
            {
                DesktopMotion.Reduced = false;
                if (DesktopMotion.EffectsEnabled)
                {
                    LaunchMark.Show(layer);
                    Check(layer.Children.Count == 2 && !LaunchMark.Revealing.IsCompleted,
                        "Launch overlay starts before the profile entrance");
                }
                DesktopMotion.Reduced = true;
                Check(layer.Children.Count == 1 && LaunchMark.Revealing.IsCompletedSuccessfully,
                    "Enabling reduced motion releases the launch overlay and any waiting profile entrance immediately");
                LaunchMark.Show(layer);
                Check(layer.Children.Count == 1, "Reduced motion skips the launch overlay");
            }
            finally { DesktopMotion.Reduced = reduced; }
            var email = (TextBox)view.FindName("Email");
            var password = (PasswordBox)view.FindName("Password");
            var submit = (Button)view.FindName("SubmitButton");
            Check(!submit.IsEnabled && !model.CanSubmit && model.Server == "", "Blank sign-in cannot open server selection");
            var serverPicker = (Button)view.FindName("ServerPicker");
            await CheckFieldFocusAsync(email, (Border)view.FindName("EmailField"), serverPicker);
            await CheckFieldFocusAsync(password, (Border)view.FindName("PasswordField"), serverPicker);
            var server = new ServerConnectionDialog(model) { XamlRoot = view.XamlRoot };
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.Opened += (_, _) => opened.TrySetResult();
            var showing = server.ShowDismissibleAsync();
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await CheckFieldFocusAsync((TextBox)server.FindName("Address"), (Border)server.FindName("AddressField"),
                    (CheckBox)server.FindName("Remember"));
                DesignGallery.CheckHovers(server, "Server connection", Check);
            }
            finally
            {
                server.Hide();
                await showing;
            }
            Check(model.Server == "" && !server.ForgetRequested, "Hover leaves the server and account unchanged");
            password.Password = "short";
            email.Text = "  ";
            await Task.Yield();
            Check(!model.CanSubmit, "Whitespace is not a sign-in address");
            email.Text = "viewer@example.invalid";
            await WaitForSubmitAsync(true);
            Check(model.CanSubmit && submit.IsEnabled, "Existing accounts can use shorter passwords");
            DesignGallery.CheckHovers(view, "Sign in", Check);
            model.ToggleMode.Execute(null);
            await WaitForSubmitAsync(false);
            Check(!model.CanSubmit && ((TextBlock)view.FindName("PasswordHint")).Visibility == Visibility.Visible,
                "Registration shows the password rule and blocks short passwords");
            password.Password = "1234567🌙";
            await WaitForSubmitAsync(true);
            Check(model.CanSubmit, "Eight Unicode characters enable registration");
            DesignGallery.CheckHovers(view, "Registration", Check);
            password.Password = new string('x', 129);
            await WaitForSubmitAsync(false);
            Check(!model.CanSubmit, "A 129-character registration password is blocked");
            password.Password = "";
            model.ToggleMode.Execute(null);

            var cancel = (Button)view.FindName("CancelRestoreButton");
            Check(cancel.Visibility == Visibility.Collapsed, "Cancel is hidden during normal sign-in");
            var restore = model.RestoreAsync();
            try
            {
                await Task.Yield();
                Check(cancel.Visibility == Visibility.Visible && cancel.IsEnabled &&
                    AutomationProperties.GetAutomationId(cancel) == "CancelRestore",
                    "A pending saved sign-in can be cancelled");
                ((IInvokeProvider)new ButtonAutomationPeer(cancel).GetPattern(PatternInterface.Invoke)).Invoke();
                await restore.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally { await model.StopAsync(); }
            Check(model.Available && model.ShowRetry == Visibility.Visible && cancel.Visibility == Visibility.Collapsed,
                "Cancelling restore returns to sign-in and offers a retry");

            async Task CheckFieldFocusAsync(Control input, Border field, Control other)
            {
                // A ContentDialog can raise Opened before its controls accept focus.
                for (int i = 0; i < 40 && !other.Focus(FocusState.Programmatic); i++) await Task.Delay(25);
                await WaitForOutlineAsync("FineBorder");
                var editor = (Grid)DialogPresentation.Part(input, "Editor")!;
                var content = DialogPresentation.Part(input, "ContentElement")!;
                var placeholder = DialogPresentation.Part(input, "PlaceholderTextContentPresenter")!;
                global::Windows.Foundation.Rect Bounds(FrameworkElement part) => part.TransformToVisual(field)
                    .TransformBounds(new(0, 0, part.ActualWidth, part.ActualHeight));

                var bounds = (field.ActualSize, Bounds(content), Bounds(placeholder));
                foreach (var state in new[] { FocusState.Pointer, FocusState.Keyboard })
                {
                    input.Focus(state);
                    await WaitForOutlineAsync("Accent");
                    Check(input.FocusState == state && editor.BorderThickness.Bottom == 0,
                        $"{input.Name} {state} focus highlights the field without an inner underline");
                    Check(bounds == (field.ActualSize, Bounds(content), Bounds(placeholder)),
                        $"{input.Name} {state} focus keeps the text and placeholder stationary");
                    other.Focus(FocusState.Programmatic);
                    await WaitForOutlineAsync("FineBorder");
                    Check(input.FocusState == FocusState.Unfocused, $"{input.Name} restores its border after {state} focus");
                }

                async Task WaitForOutlineAsync(string key)
                {
                    var brush = (Brush)App.Current.Resources[key];
                    for (int i = 0; i < 40 && field.BorderBrush != brush; i++) await Task.Delay(25);
                    if (field.BorderBrush != brush) throw new InvalidOperationException($"{input.Name} outline did not update ({input.FocusState}).");
                    field.UpdateLayout();
                }
            }

            async Task WaitForSubmitAsync(bool expected)
            {
                // Native edit and binding notifications can finish on a later dispatcher turn.
                for (int i = 0; i < 40 && submit.IsEnabled != expected; i++) await Task.Delay(25);
            }
        }

        async Task CheckEditorAsync(ProfilePicker host)
        {
            var locked = host.model.Rows.SelectMany(row => row).Single(card => card.Profile?.ProfileIndex == 2);
            var dialog = new ProfileEditor(locked.Profile, host.model) { XamlRoot = host.XamlRoot };
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Opened += (_, _) => opened.TrySetResult();
            var showing = dialog.ShowDismissibleAsync();
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var name = (TextBox)dialog.FindName("ProfileName");
                var pin = (PasswordBox)dialog.FindName("CurrentPin");
                var save = (Button)DialogPresentation.Part(dialog, "PrimaryButton")!;
                DesignGallery.CheckHovers(dialog, "Profile editor", Check);
                name.Text = "New name";
                pin.Password = "1111";
                Invoke();
                await Task.Delay(450);
                Check(!showing.IsCompleted && dialog.RejectedPinVisible, "Rejected PIN keeps the editor open with an error");
                Check(string.IsNullOrEmpty(pin.Password) && name.Text == "New name", "Only the rejected PIN is cleared");
                Check(ReferenceEquals(FocusManager.GetFocusedElement(host.XamlRoot), pin), "Rejected PIN refocuses the field");
                pin.Password = "4321";
                Invoke();
                Check(await showing.WaitAsync(TimeSpan.FromSeconds(5)) == ContentDialogResult.Primary,
                    "Correcting only the PIN commits the edit");

                void Invoke() => ((IInvokeProvider)new ButtonAutomationPeer(save).GetPattern(PatternInterface.Invoke)).Invoke();
            }
            finally
            {
                if (!showing.IsCompleted) dialog.Hide();
                await showing;
            }
        }

        async Task RestartAsync()
        {
            picker!.Cancel();
            await service.CloseAsync(account!.Session);
            account = null;
            service = Open();
            account = await new AccountEntry(service).RestoreAsync(default) ?? throw new InvalidOperationException();
            await ShowAsync();
        }

        async Task ShowAsync()
        {
            picker?.Cancel();
            selection = null;
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            picker = new ProfilePicker(service, account!.Session, account.Profiles,
                (_, active) => selection = active, () => throw new InvalidOperationException());
            picker.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = picker;
            window.Activate();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (!picker.model.Available)
                await WaitForUnlockAsync(picker).WaitAsync(TimeSpan.FromSeconds(5));
        }

        static async Task WaitForUnlockAsync(ProfilePicker target)
        {
            while (!target.model.Available) await Task.Delay(20);
        }

        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            results.Add(name);
        }
    }

    private sealed class PendingRestoreGateway : IAccountGateway
    {
        public async Task<IAccountConnection?> RestoreAsync(CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return null;
        }

        public Task<IAccountEndpoint> DiscoverAsync(string server, CancellationToken ct) => throw new InvalidOperationException();
        public Task ForgetAsync(CancellationToken ct) => throw new InvalidOperationException();
    }

    private sealed class ProfilesFixture : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            var data = request.RequestUri!.AbsolutePath switch
            {
                "/.well-known/nuvio" => """
                    {"service":"nuvio","version":2,"api_version":"v1","self_hosted":true,
                     "backend_url":"https://fixture.invalid","capabilities":{"email_password_auth":true}}
                    """,
                "/v1/auth/logout" => "true",
                "/v1/auth/login" or "/v1/auth/refresh" => """
                    {"access_token":"sample","refresh_token":"rotation","expires_in":900,
                     "user":{"id":"fixture","email":"viewer@example.invalid"}}
                    """,
                "/v1/profiles" when request.Method == HttpMethod.Put && !body.Contains("New name", StringComparison.Ordinal)
                    => throw new InvalidOperationException("Draft was lost after a rejected PIN."),
                "/v1/profiles" => """
                    [{"id":"first","name":"One","profile_index":1,"pin_enabled":false},
                     {"id":"second","name":"Two","profile_index":2,"pin_enabled":true}]
                    """,
                "/v1/profiles/2/pin/verify" => body.Contains("\"4321\"", StringComparison.Ordinal)
                    ? """{"unlocked":true,"retry_after_seconds":0}"""
                    : """{"unlocked":false,"retry_after_seconds":0}""",
                _ => throw new InvalidOperationException("Unexpected route in profile fixture.")
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(data) };
        }
    }
}
