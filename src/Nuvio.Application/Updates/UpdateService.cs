using Nuvio.Domain.Updates;

namespace Nuvio.Application.Updates;

public enum UpdateFailure
{
    Feed, InvalidRelease, Download, Checksum, Publisher, Incompatible, Recheck, Save, Start, ProfileChanged
}

/// <summary>Callers select display text by reason. The message is a sanitized diagnostic.</summary>
public sealed class UpdateException(UpdateFailure reason, string message) : Exception(message)
{
    public UpdateFailure Reason { get; } = reason;
}

/// <summary>In-app notification state. A manual check can resurface a previously dismissed build.</summary>
public sealed record UpdateCheck(DesktopUpdate? Available, bool ShouldNotify, bool WaitingForStable);

public interface IUpdateFeed
{
    Task<IReadOnlyList<UpdateRelease>> ReleasesAsync(CancellationToken ct);
    Task<IUpdatePackage> DownloadVerifiedAsync(DesktopUpdate update, IProgress<double>? progress, CancellationToken ct);
}

/// <summary>The feed keeps the verified file read-locked. Disposing a non-retained lease deletes the download.</summary>
public interface IUpdatePackage : IDisposable
{
    string Path { get; }
    void RetainForInstaller();
}

public interface IUpdateInstaller
{
    // Validate platform trust while the caller still has a working profile.
    Task VerifyAsync(string path, CancellationToken ct);
    // Return only after Windows has accepted the launch. Never report cancellation after a successful launch.
    Task StartAsync(string path, CancellationToken ct);
}

public interface IVerifiedUpdate : IDisposable
{
    /// <summary>Only call after confirmation. Consumes this download even if flushing or launching fails.</summary>
    Task InstallAsync(IUpdateInstaller installer, Func<CancellationToken, Task> flush, CancellationToken ct = default);
}

public sealed class UpdateService(IUpdateFeed feed, string installedVersion)
{
    private readonly ReleasePolicy policy = new(installedVersion);

    public async Task<UpdateCheck> CheckAsync(UpdateChannel channel, string? ignoredTag = null,
        bool force = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var releases = await feed.ReleasesAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        try
        {
            var available = policy.Select(releases, channel);
            return new(available, available != null && (force || available.Tag != ignoredTag),
                available == null && channel == UpdateChannel.Stable && policy.IsPrerelease);
        }
        catch (InvalidReleaseException error) { throw new UpdateException(UpdateFailure.InvalidRelease, error.Message); }
    }

    public async Task<IVerifiedUpdate> DownloadAsync(DesktopUpdate update, IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!policy.IsUpgrade(update))
            throw new UpdateException(UpdateFailure.Incompatible, "This version cannot upgrade the installed app.");
        var package = await feed.DownloadVerifiedAsync(update, progress, ct).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
        {
            package.Dispose();
            ct.ThrowIfCancellationRequested();
        }
        return new VerifiedUpdate(package);
    }

    private sealed class VerifiedUpdate(IUpdatePackage package) : IVerifiedUpdate
    {
        private IUpdatePackage? pending = package;

        public async Task InstallAsync(IUpdateInstaller installer, Func<CancellationToken, Task> flush,
            CancellationToken ct = default)
        {
            // Transfer ownership to the active call so a simultaneous dialog close cannot release the file.
            using var current = Interlocked.Exchange(ref pending, null)
                ?? throw new UpdateException(UpdateFailure.Recheck, "This download has already been used or discarded.");
            var failure = UpdateFailure.Publisher;
            try
            {
                ct.ThrowIfCancellationRequested();
                await installer.VerifyAsync(current.Path, ct);
                ct.ThrowIfCancellationRequested();
                failure = UpdateFailure.Save;
                await flush(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                failure = UpdateFailure.Start;
                await installer.StartAsync(current.Path, ct).ConfigureAwait(false);
                current.RetainForInstaller();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (UpdateException) { throw; }
            catch (Exception)
            {
                throw new UpdateException(failure, failure switch
                {
                    UpdateFailure.Publisher => "Could not verify the installer.",
                    UpdateFailure.Save => "Could not finish saving changes.",
                    _ => "Could not start the installer."
                });
            }
        }

        public void Dispose() => Interlocked.Exchange(ref pending, null)?.Dispose();
    }
}
