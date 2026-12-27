using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;
using Nuvio.Infrastructure.Updates;
using Nuvio.Windows.Updates;

/// <summary>Exercise the feed and read-only MSI inspection with real package bytes. Never invoke the installer.</summary>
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
            var check = await client.CheckAsync(UpdateChannel.AllReleases);
            if (check.Available is not { } offer || offer.ProductVersion != image.Version)
                throw new InvalidDataException("The updater could not select this MSI for the original installation.");

            using var verified = await feed.DownloadVerifiedAsync(offer, null, default);
            if (!WindowsUpdateInstaller.MatchesPackage(verified.Path, offer.ProductVersion) ||
                WindowsUpdateInstaller.MatchesPackage(verified.Path, new Version(1, 1, 44)))
                throw new InvalidDataException("The read-locked download failed MSI identity validation.");
            try
            {
                using var writer = File.Open(verified.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                throw new InvalidDataException("The verified installer is writable before handoff.");
            }
            catch (IOException error) when ((error.HResult & 0xffff) == 32) { } // ERROR_SHARING_VIOLATION
        }
        finally
        {
            // Disposal must discard the verified copy and its private directory.
            root.Delete(recursive: false);
        }
        Console.WriteLine("Verified offline feed, read-locked installer identity and discard. No installer launched.");
    }

    // Change one table or summary field per scratch image. Never install a copy or edit the input.
    private static void CheckRejections(Package image, string root)
    {
        var type = Type.GetTypeFromProgID("WindowsInstaller.Installer", throwOnError: true)!;
        dynamic installer = Activator.CreateInstance(type)!;
        try
        {
            Reject("ambiguous installation scope", "UPDATE `Property` SET `Value` = '2' WHERE `Property` = 'ALLUSERS'");
            Reject("different launcher", "UPDATE `File` SET `Version` = '1.1.44.0' WHERE `File` = 'NuvioExe'");
            Reject("external cabinet", "UPDATE `Media` SET `Cabinet` = 'external.cab' WHERE `DiskId` = 1");
            Reject("wrong platform", null);
        }
        finally { Marshal.FinalReleaseComObject(installer); }
        Console.WriteLine("Rejected incompatible scope, launcher, cabinet and architecture on private MSI copies.");

        void Reject(string reason, string? statement)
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
                        try { summary.Property[7] = "Arm64;1033"; summary.Persist(); }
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
