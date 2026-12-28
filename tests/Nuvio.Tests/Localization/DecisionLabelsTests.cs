using System.Globalization;
using System.Resources;
using Nuvio.Application.Localization;
using Nuvio.Domain.Localization;

namespace Nuvio.Tests.Localization;

public sealed class DecisionLabelsTests
{
    [Fact]
    public void ConsequentialActionsHaveExplicitTranslationsAndKeepLongNamesAndIdsIntact()
    {
        var manager = new ResourceManager("Nuvio.Application.Localization.Labels", typeof(UiStrings).Assembly);
        var title = $"⟦{new string('İ', 100)} tt0123456 %1$s⟧";
        foreach (var locale in UiLocale.Supported)
        {
            var culture = locale == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(locale);
            var resources = manager.GetResourceSet(culture, true, false)!;
            var labels = new UiStrings(locale);
            foreach (var key in new[] { LabelKey.WindowsDeleteOffline, LabelKey.WindowsPluginRemoval,
                         LabelKey.ProfileDeleteConfirmMessage, LabelKey.SettingsTrackingDisconnectTitle })
            {
                Assert.NotNull(resources.GetString(key.ToString()));
                Assert.Contains(title, labels.Format(key, title));
            }
            Assert.Contains(title, labels.Format(LabelKey.LibraryRemoveFromListMessage, title, "Watchlist"));
            Assert.Contains("Watchlist", labels.Format(LabelKey.LibraryRemoveFromListMessage, title, "Watchlist"));
            Assert.NotNull(resources.GetString(nameof(LabelKey.WindowsPlaybackPrivacy)));
        }
    }
}
