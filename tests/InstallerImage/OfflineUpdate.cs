using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;
using Nuvio.Infrastructure.Updates;
using Nuvio.Windows.Updates;

/// <summary>Exercise the feed and a cancelled handoff with real package bytes. Never invoke the installer.</summary>
internal static class OfflineUpdate
{
    private const string Repository = "fixture/windows-releases";

    public static async Task VerifyAsync(Package image)
    {
        var root = Directory.CreateTempSubdirectory("NuvioFeed-");
        try
        {
            CheckRejections(image, root.FullName);
            using var feed = new GitHubUpdates(root.FullName, Repository, new Assets(image));
            var client = new UpdateService(feed, "0.1.44-beta");
            var offer = await CheckChannelsAsync(image, feed, client);
            using var verified = await client.DownloadAsync(offer);
            using var cancellation = new CancellationTokenSource();
            try
            {
                await verified.InstallAsync(new Inspection(offer), _ =>
                {
                    cancellation.Cancel();
                    return Task.CompletedTask;
                }, cancellation.Token);
                throw new InvalidDataException("Cancellation did not stop the update.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        finally
        {
            // Disposal must discard the verified copy and its private directory.
            root.Delete(recursive: false);
        }
        Console.WriteLine("Verified offline channels, read-locked installer identity and discard on cancellation.");
    }

    private static async Task<DesktopUpdate> CheckChannelsAsync(Package image, IUpdateFeed feed, UpdateService client)
    {
        var check = await client.CheckAsync(UpdateChannel.AllReleases);
        if (!check.ShouldNotify || check.Available is not { } offer || offer.Tag != image.Release ||
            offer.ProductVersion != image.Version)
            throw new InvalidDataException("The updater could not select this MSI for the original installation.");

        var beta = await client.CheckAsync(UpdateChannel.Beta);
        var stable = await client.CheckAsync(UpdateChannel.Stable);
        bool preview = image.Release.Contains('-');
        if (beta.Available?.Tag != offer.Tag || stable.WaitingForStable != preview ||
            stable.Available?.Tag != (preview ? null : offer.Tag))
            throw new InvalidDataException("This release appeared on the wrong update channel.");

        var installed = new UpdateService(feed, image.Release);
        if ((await installed.CheckAsync(UpdateChannel.AllReleases)).Available != null ||
            (await client.CheckAsync(UpdateChannel.AllReleases, offer.Tag)).ShouldNotify ||
            !(await client.CheckAsync(UpdateChannel.AllReleases, offer.Tag, force: true)).ShouldNotify)
            throw new InvalidDataException("The same version or dismissed release produced an unexpected notice.");
        return offer;
    }

    // Exercise the same verified lease used during confirmation. This adapter has no process launcher.
    private sealed class Inspection(DesktopUpdate offer) : IUpdateInstaller
    {
        public Task VerifyAsync(string path, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (Path.GetFileName(path) != offer.AssetName ||
                !WindowsUpdateInstaller.MatchesPackage(path, offer.ProductVersion) ||
                WindowsUpdateInstaller.MatchesPackage(path, new Version(1, 1, 44)))
                throw new InvalidDataException("The read-locked download failed MSI identity validation.");
            try
            {
                using var writer = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                throw new InvalidDataException("The verified installer is writable before handoff.");
            }
            catch (IOException error) when ((error.HResult & 0xffff) == 32) { } // ERROR_SHARING_VIOLATION
            return Task.CompletedTask;
        }

        public Task StartAsync(string path, CancellationToken ct) =>
            throw new InvalidOperationException("The cancelled update reached the installer.");
    }

    // Change one table or summary field per scratch image. Never install a copy or edit the input.
    private static void CheckRejections(Package image, string root)
    {
        if (WindowsUpdateInstaller.MatchesAdministrativeImage(image.FilePath, image.Version))
            throw new InvalidDataException("A distributable MSI passed as an administrative extraction.");
        var type = Type.GetTypeFromProgID("WindowsInstaller.Installer", throwOnError: true)!;
        dynamic installer = Activator.CreateInstance(type)!;
        try
        {
            Reject("ambiguous installation scope", "UPDATE `Property` SET `Value` = '2' WHERE `Property` = 'ALLUSERS'");
            Reject("different launcher", "UPDATE `File` SET `Version` = '1.1.44.0' WHERE `File` = 'NuvioExe'");
            Reject("external cabinet", "UPDATE `Media` SET `Cabinet` = 'external.cab' WHERE `DiskId` = 1");
            Reject("missing embedded cabinet", "UPDATE `Media` SET `Cabinet` = '#missing.cab' WHERE `DiskId` = 1");
            Reject("wrong platform", property: 7, value: "Arm64;1033");
            Reject("administrative source", property: 15, value: 4);
        }
        finally { Marshal.FinalReleaseComObject(installer); }
        Console.WriteLine("Rejected incompatible scope, launcher, media, architecture and source on private MSI copies.");

        void Reject(string reason, string? statement = null, int property = 0, object? value = null)
        {
            var path = Path.Combine(root, "test.msi");
            File.Copy(image.FilePath, path);
            try
            {
                File.SetAttributes(path, FileAttributes.Normal);
                dynamic db = installer.OpenDatabase(path, 1);
                try
                {
                    if (statement != null)
                    {
                        dynamic view = db.OpenView(statement);
                        try { view.Execute(); }
                        finally { Marshal.FinalReleaseComObject(view); }
                    }
                    else
                    {
                        dynamic summary = db.SummaryInformation(1);
                        try { summary.Property[property] = value; summary.Persist(); }
                        finally { Marshal.FinalReleaseComObject(summary); }
                    }
                    db.Commit();
                }
                finally { Marshal.FinalReleaseComObject(db); }
                if (WindowsUpdateInstaller.MatchesPackage(path, image.Version))
                    throw new InvalidDataException($"The updater accepted an MSI with {reason}.");
            }
            finally { File.Delete(path); }
        }
    }

    private sealed class Assets(Package image) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var url = request.RequestUri!.AbsoluteUri;
            var prefix = $"https://github.com/{Repository}/releases/download/{image.Release}/";
            var file = new FileInfo(image.FilePath);
            var manifest = DesktopUpdate.ManifestName;
            var sums = Path.Combine(file.DirectoryName!, manifest);
            HttpContent content;
            if (url == prefix + file.Name || url == prefix + manifest)
            {
                content = new StreamContent(File.OpenRead(url == prefix + file.Name ? image.FilePath : sums));
            }
            else if (url == $"https://api.github.com/repos/{Repository}/releases?per_page=100")
            {
                var checksum = File.ReadAllBytes(sums);
                var assets = new[]
                {
                    new { name = file.Name, size = file.Length, state = "uploaded", browser_download_url = prefix + file.Name,
                        digest = "sha256:" + System.Text.Encoding.ASCII.GetString(checksum, 0, 64) },
                    new { name = manifest, size = checksum.LongLength, state = "uploaded", browser_download_url = prefix + manifest,
                        digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(checksum)) }
                };
                var release = new { tag_name = image.Release, draft = false,
                    prerelease = image.Release.Contains('-'), assets };
                content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new[] { release }));
            }
            else throw new InvalidDataException("The updater requested an unexpected URL.");

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
