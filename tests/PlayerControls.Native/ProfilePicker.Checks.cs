using System.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Accounts;
using Nuvio.Infrastructure.Accounts;
using Nuvio.Windows.Accounts;

namespace Nuvio.Desktop.Profiles;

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
            account = await new AccountEntry(service).SignInAsync(
                ct => service.LoginAsync("https://fixture.invalid", "viewer@example.invalid", "sample", false, ct),
                remember: true, default);
            await ShowAsync();
            Check(picker!.RememberSelection is { Visibility: Visibility.Visible, IsChecked: false },
                "Remembered sign-in starts with profile restoration off");
            await ToggleAsync();
            Check(picker.model.RememberProfile, "Checkbox updates the selection policy");
            await picker.SelectAsync(picker.model.Rows.SelectMany(row => row).Single(card => card.Profile?.ProfileIndex == 2));
            picker.Pin.Password = "4321";
            await picker.SubmitPinAsync();
            Check(selection?.Profile.ProfileIndex == 2, "Verified PIN selects profile two");

            await RestartAsync();
            Check(picker.model.Locked?.Profile?.ProfileIndex == 2 && selection == null,
                "Restart restores the locked profile at the PIN prompt");
            picker.Pin.Password = "1111";
            await picker.SubmitPinAsync();
            Check(selection == null && picker.Pin.Password == "" && picker.model.Error.Length != 0,
                "Wrong PIN clears the field and opens no library");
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
                "/.well-known/nuvio" => """
                    {"service":"nuvio","version":2,"api_version":"v1","self_hosted":true,
                     "backend_url":"https://fixture.invalid","capabilities":{"email_password_auth":true}}
                    """,
                "/v1/auth/login" or "/v1/auth/refresh" => """
                    {"access_token":"sample","refresh_token":"rotation","expires_in":900,
                     "user":{"id":"fixture","email":"viewer@example.invalid"}}
                    """,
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
