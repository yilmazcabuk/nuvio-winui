using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Application.Plugins;
using Nuvio.Application.Profiles;
using Nuvio.Infrastructure.Plugins;

namespace Nuvio.Desktop.Plugins;

public sealed partial class PluginDialog
{
    internal static async Task CheckRemovalAsync(XamlRoot root, List<string> results)
    {
        using var client = new HttpClient();
        var snapshot = new PluginSnapshot();
        var original = snapshot.Saved[0];
        var configured = snapshot.Saved[1];
        foreach (bool fail in new[] { true, false })
        {
            snapshot.Fail = fail;
            using var profile = new ProfilePlugins(snapshot, new ScriptRuntime(client));
            await profile.LoadAsync(default);
            var dialog = new PluginDialog(profile, null, default) { XamlRoot = root };
            var showing = dialog.ShowDismissibleAsync();
            try
            {
                for (int i = 0; i < 80 && !dialog.IsLoaded; i++) await Task.Delay(25);
                await Task.Delay(300);
                dialog.Installed.SelectedIndex = 1;
                if (dialog.Config.Password != configured.Scripts[0].Settings)
                    throw new InvalidOperationException("Stored settings were lost on reopening.");
                if (fail) DesignGallery.CheckHovers(dialog, "Plugins", results);
                dialog.Remove(dialog.RemoveButton, new());
                if (fail) DesignGallery.CheckHovers(dialog, "Confirm plugin removal", results);
                if (!ReferenceEquals(FocusManager.GetFocusedElement(root), dialog.Keep) ||
                    !dialog.Prompt.Text.Contains(configured.Name) || !dialog.Prompt.Text.Contains(" · 2") ||
                    dialog.Prompt.Text.Contains("private") || snapshot.Writes != 0)
                    throw new InvalidOperationException("Removal must identify the repository safely and focus Cancel.");
                dialog.CancelRemoval(dialog.Keep, new());
                if (dialog.pendingRemoval != null || dialog.Installed.SelectedIndex != 1 || snapshot.Writes != 0)
                    throw new InvalidOperationException("Cancelling changed the selected repository.");
                dialog.Remove(dialog.RemoveButton, new());
                dialog.Hide();
                await Task.Delay(180);
                if (showing.IsCompleted || dialog.pendingRemoval != null || snapshot.Writes != 0)
                    throw new InvalidOperationException("Dismissing the confirmation changed the plugin configuration.");
                dialog.Remove(dialog.RemoveButton, new());
                dialog.ConfirmRemoval(dialog, new());
                for (int i = 0; i < 80 && dialog.active != null; i++) await Task.Delay(25);
                if (fail && (snapshot.Saved.Length != 2 || dialog.Status.Text != UiStrings.Current[LabelKey.WindowsPluginError]))
                    throw new InvalidOperationException("Failed writes should preserve the configured script and report the error.");
                if (!fail && (snapshot.Saved.Length != 1 || snapshot.Saved[0] != original || snapshot.Writes != 1))
                    throw new InvalidOperationException("Removal must change only the confirmed repository.");
            }
            finally
            {
                dialog.pendingRemoval = null;
                if (!showing.IsCompleted) dialog.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        results.Add("Plugin removal protects configuration on cancellation, dismissal, write failure and restart");
    }

    private sealed class PluginSnapshot : IProfileSnapshot<PluginRepository[]>
    {
        internal PluginRepository[] Saved { get; private set; } =
        [
            new("https://one.invalid/private", "First", "1", [new("one", "First", "", ["movie"], true)]),
            new("https://two.invalid/private?key=private", "Second", "1",
                [new("two", "Second", "", ["movie"], true, """{"key":"private"}"""),
                 new("three", "Third", "", ["movie"], true)])
        ];
        internal bool Fail { get; set; }
        internal int Writes { get; private set; }
        public Task<PluginRepository[]?> LoadAsync(CancellationToken ct) => Task.FromResult<PluginRepository[]?>(Saved);

        public Task SaveAsync(PluginRepository[] state, CancellationToken ct)
        {
            if (Fail) throw new IOException("Write failed");
            Writes++;
            Saved = state;
            return Task.CompletedTask;
        }
    }
}
