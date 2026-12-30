using System.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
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
            await CheckLinkAsync();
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

        async Task CheckLinkAsync()
        {
            var model = new SignInViewModel(service, "", () => throw new InvalidOperationException(),
                (_, _) => throw new InvalidOperationException());
            var view = new SignInView(model);
            window.Content = view;
            window.Activate();
            for (int i = 0; i < 60 && !view.IsLoaded; i++) await Task.Delay(25);
            var email = (TextBox)view.FindName("Email");
            var password = (PasswordBox)view.FindName("Password");
            var submit = (Button)view.FindName("SubmitButton");
            Check(!submit.IsEnabled && !model.CanSubmit && model.Server == "", "Blank sign-in cannot open server selection");
            var server = new ServerConnectionDialog(model) { XamlRoot = view.XamlRoot };
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.Opened += (_, _) => opened.TrySetResult();
            var showing = server.ShowDismissibleAsync();
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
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
            await model.SelectServerAsync("https://link.invalid", false);
            var request = model.Link.ExecuteAsync(null);
            try
            {
                for (int i = 0; i < 60 && (model.LinkCode.Length == 0 || !view.IsLoaded); i++) await Task.Delay(25);
                var code = (TextBlock)view.FindName("DeviceCode");
                Check(model.ShowPasswordFields == Visibility.Collapsed && !model.CanSubmit &&
                    model.ShowRegistration == Visibility.Collapsed, "Link-only server hides password and account creation");
                Check(code.IsTextSelectionEnabled && code.Text == "135790" &&
                    model.LinkLabel == UiStrings.Current[LabelKey.ActionCancel],
                    "Device code is selectable and separate from Cancel");
                DesignGallery.CheckHovers(view, "Device link", Check);
            }
            finally { await model.StopAsync(); }
            await request;
            Check(model.Available && model.LinkCode.Length == 0, "Cancelling a link clears the code and stops polling");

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

    private sealed class ProfilesFixture : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            var data = request.RequestUri!.AbsolutePath switch
            {
                "/.well-known/nuvio" when request.RequestUri.Host == "link.invalid" => """
                    {"service":"nuvio","version":2,"api_version":"v1","self_hosted":true,
                     "backend_url":"https://link.invalid","capabilities":{"email_password_auth":false,"tv_login":true}}
                    """,
                "/v1/auth/tv-login/start" => """
                    {"code":"135790","device_nonce":"fixture","poll_interval_seconds":30,"expires_at":"2099-01-01T00:00:00Z"}
                    """,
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
