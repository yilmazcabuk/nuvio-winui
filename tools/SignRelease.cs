using System.Diagnostics;
using System.Text.RegularExpressions;

// Explicit release-machine step. The Windows SDK uses a provisioned code-signing
// certificate from the signing user's store. No key material is passed to MSBuild.
if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
if (args is not [var sdkTool, var target, var thumbprint, var timestamp])
    throw new ArgumentException("Specify the full SDK SignTool path, release file, certificate thumbprint and timestamp URL.");
if (!Path.IsPathFullyQualified(sdkTool) || !File.Exists(sdkTool) ||
    !Path.GetFileName(sdkTool).Equals("signtool.exe", StringComparison.OrdinalIgnoreCase))
    throw new ArgumentException("Select the SDK signtool.exe executable.");
if (thumbprint.Length != 40 || !thumbprint.All(char.IsAsciiHexDigit))
    throw new ArgumentException("Choose a Windows certificate by its 40-digit thumbprint.");
if (!Uri.TryCreate(timestamp, UriKind.Absolute, out var server) || server.Scheme != Uri.UriSchemeHttps ||
    server.UserInfo.Length != 0 || server.Fragment.Length != 0)
    throw new ArgumentException("Use the signing provider's HTTPS timestamp URL.");

var file = Path.GetFullPath(target);
if (!File.Exists(file) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) ||
    Path.GetFileName(file) != "Nuvio.Desktop.exe" &&
    !Regex.IsMatch(Path.GetFileName(file), @"\ANuvio-Windows-x64-[0-9]+\.[0-9]+\.[0-9]+(-beta)?\.msi\z"))
    throw new ArgumentException("Sign a published launcher or a verified Nuvio MSI.");

// Sign a private copy. Do not leave a half-signed build if the timestamp service is down.
var copy = Path.Combine(Path.GetDirectoryName(file)!, Guid.NewGuid().ToString("N") + Path.GetExtension(file));
File.Copy(file, copy);
try
{
    Run("sign", "/fd", "SHA256", "/sha1", thumbprint, "/tr", server.AbsoluteUri, "/td", "SHA256", copy);
    Run("verify", "/pa", "/all", "/tw", copy);
    File.Move(copy, file, overwrite: true);
}
finally { File.Delete(copy); }

void Run(params string[] parameters)
{
    var start = new ProcessStartInfo(sdkTool) { UseShellExecute = false };
    foreach (var value in parameters) start.ArgumentList.Add(value);
    using var process = Process.Start(start) ?? throw new IOException("Could not start SignTool.");
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidDataException($"SignTool {parameters[0]} failed or returned a warning.");
}
