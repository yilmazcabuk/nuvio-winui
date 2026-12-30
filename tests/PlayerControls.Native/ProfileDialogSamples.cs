using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Desktop.Accounts;
using Nuvio.Desktop.Home;
using Nuvio.Desktop.Party;
using Nuvio.Desktop.Player;
using Nuvio.Desktop.Profiles;
using Nuvio.Infrastructure.Accounts;

namespace Nuvio.Desktop.Home
{
    public sealed partial class CollectionDialog
    {
        internal static CollectionDialog WithSampleGroup(HomeViewModel model)
        {
            var dialog = new CollectionDialog(model.Collections, model);
            dialog.GroupName.Text = "Weekend films";
            dialog.AddCollection();
            return dialog;
        }
    }
}

namespace Nuvio.Desktop.Profiles
{
    public sealed partial class ProfilePicker
    {
        internal static HttpClient DialogFixtureClient() => new(new ProfilesFixture());
    }
}

namespace Nuvio.Desktop.Player
{
    public sealed partial class PlayerView
    {
        internal static PartyService DialogFixtureParty() => new(new HostFixture(), new("guest", 1, "Guest", false),
            TimeProvider.System, _ => { }, _ => Task.CompletedTask);
    }
}

namespace Nuvio.Desktop.Integration
{
    public sealed partial class UpdatesDialog
    {
        private static async Task CaptureProfileSamples(Func<ContentDialog, string, Task> capture)
        {
            // The account gateway has only the in-memory profile handler and no session store.
            using var http = ProfilePicker.DialogFixtureClient();
            var accounts = new AccountService(new NativeAccountGateway(http));
            var signIn = new SignInViewModel(accounts, "https://fixture.invalid", () => { }, (_, _) => { });
            await capture(new ServerConnectionDialog(signIn), "server");

            var session = await accounts.LoginAsync(signIn.Server, "viewer@example.invalid", "sample", false);
            try
            {
                var profiles = await accounts.ProfilesAsync(session);
                var picker = new ProfilePickerViewModel(accounts, session, profiles, (_, _) => { }, () => { }, null);
                try
                {
                    var editor = new ProfileEditor(profiles.Single(p => p.PinEnabled), picker);
                    editor.SetBackgrounds([]);
                    await capture(editor, "profile");
                }
                finally { picker.Cancel(); }
            }
            finally { await accounts.CloseAsync(session); }

            var panel = new PartyPanel(PlayerView.DialogFixtureParty());
            try
            {
                var dialog = new ContentDialog
                {
                    Content = panel,
                    CloseButtonText = UiStrings.Current[LabelKey.ActionDone],
                    Style = DesignMetrics.Style("SystemSettingsDialog")
                };
                ProfileDialogLayout.Apply(dialog, panel, maxWidth: 380);
                await capture(dialog, "party");
            }
            finally { panel.Detach(); }
        }
    }
}
