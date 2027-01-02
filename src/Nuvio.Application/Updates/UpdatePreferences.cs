using Nuvio.Domain.Updates;

namespace Nuvio.Application.Updates;

public sealed record UpdatePreferences(UpdateChannel Channel = UpdateChannel.AllReleases,
    bool CheckAtLaunch = false, string? IgnoredTag = null)
{
    public UpdatePreferences Select(UpdateChannel channel) => !Enum.IsDefined(channel)
        ? throw new ArgumentOutOfRangeException(nameof(channel))
        : Channel == channel ? this : this with { Channel = channel, IgnoredTag = null };
}

public interface IUpdatePreferences
{
    UpdatePreferences Load();
    void Save(UpdatePreferences preferences);
}

/// <summary>One check per process when the user has opted in. Scheduled Windows notifications stay disabled.</summary>
public sealed class UpdateCenter(UpdateService service, IUpdatePreferences store, string version)
{
    private readonly HashSet<string> dismissedBanners = new(StringComparer.Ordinal);
    private bool launchChecked;
    private int revision;
    public string Version { get; } = version;
    public UpdatePreferences Preferences { get; private set; } = store.Load();
    public DesktopUpdate? Notice { get; private set; }
    public bool ShowBanner => Notice is { } release && !dismissedBanners.Contains(release.Tag);
    public event Action? Changed;

    public void DismissBanner()
    {
        if (Notice is { } release && dismissedBanners.Add(release.Tag)) Changed?.Invoke();
    }

    // Checks against a different channel need their own offer and revision. Keep the
    // live notification and its download guard intact until Settings is saved.
    public UpdateCenter Preview(UpdateChannel channel) =>
        new(service, new PreviewPreferences(Preferences.Select(channel)), Version);

    private sealed class PreviewPreferences(UpdatePreferences current) : IUpdatePreferences
    {
        public UpdatePreferences Load() => current;
        public void Save(UpdatePreferences preferences) => current = preferences;
    }

    public void Save(UpdatePreferences preferences)
    {
        if (preferences != Preferences) store.Save(preferences);
        revision++;
        if (preferences.Channel != Preferences.Channel || preferences.IgnoredTag == Notice?.Tag)
            Notice = null;
        Preferences = preferences;
        Changed?.Invoke();
    }

    public async Task<UpdateCheck?> CheckAsync(bool manual, CancellationToken ct)
    {
        if (!manual && (launchChecked || !Preferences.CheckAtLaunch)) return null;
        launchChecked = true;
        var ticket = ++revision;
        var result = await service.CheckAsync(Preferences.Channel, Preferences.IgnoredTag, manual, ct);
        if (ticket != revision) return null;
        Notice = result.ShouldNotify ? result.Available : null;
        Changed?.Invoke();
        return result;
    }

    public Task<IVerifiedUpdate> DownloadAsync(DesktopUpdate release, IProgress<double> progress, CancellationToken ct)
    {
        if (release != Notice)
            throw new UpdateException(UpdateFailure.Recheck, "Check for updates again before downloading.");
        return service.DownloadAsync(release, progress, ct);
    }
}
