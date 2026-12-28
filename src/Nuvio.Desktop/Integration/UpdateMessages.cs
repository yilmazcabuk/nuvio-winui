using Nuvio.Application.Localization;
using Nuvio.Application.Updates;

namespace Nuvio.Desktop.Integration;

internal static class UpdateMessages
{
    // Display only localized UI text. No release metadata, file names or diagnostic strings.
    internal static string Failure(UpdateFailure reason) => UiStrings.Current[reason switch
    {
        UpdateFailure.Feed => LabelKey.WindowsUpdateFeedFailed,
        UpdateFailure.InvalidRelease => LabelKey.WindowsReleaseInvalid,
        UpdateFailure.Download => LabelKey.UpdatesDownloadFailed,
        UpdateFailure.Checksum => LabelKey.WindowsChecksumFailed,
        UpdateFailure.Publisher => LabelKey.WindowsPublisherUnverified,
        UpdateFailure.Incompatible => LabelKey.WindowsPackageIncompatible,
        UpdateFailure.Recheck => LabelKey.WindowsRecheckUpdate,
        UpdateFailure.Save => LabelKey.WindowsSaveBeforeUpdateFailed,
        UpdateFailure.Start => LabelKey.UpdatesInstallFailed,
        UpdateFailure.ProfileChanged => LabelKey.WindowsUpdateProfileChanged,
        _ => throw new ArgumentOutOfRangeException(nameof(reason))
    }];
}
