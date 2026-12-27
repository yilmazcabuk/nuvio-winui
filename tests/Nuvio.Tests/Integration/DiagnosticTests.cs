using Nuvio.Windows.Integration;

namespace Nuvio.Tests.Integration;

public sealed class DiagnosticTests
{
    [Fact]
    public void OnlyKeepsTheLatestRedactedFailure()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var recorder = new LocalDiagnostics(folder.FullName, TimeProvider.System);
            recorder.Record(FailureSource.BackgroundTask, new Exception("secret"));
            recorder.Record(FailureSource.Process, new IOException(@"C:\secret\personal-name.mkv",
                new InvalidOperationException("https://private.invalid/secret")));
            var raw = File.ReadAllText(Assert.Single(folder.GetFiles()).FullName);
            Assert.DoesNotContain("secret", raw);
            Assert.DoesNotContain("private.invalid", raw);
            Assert.DoesNotContain("personal-name", raw);
            var recovered = new LocalDiagnostics(folder.FullName, TimeProvider.System);
            Assert.Contains("Application error", recovered.Description());
            recovered.Clear();
            Assert.Null(recorder.Description());
            Assert.Empty(folder.GetFiles());
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void AnUnwritableFolderCannotMaskTheOriginalException()
    {
        var path = Path.GetTempFileName();
        try
        {
            var recorder = new LocalDiagnostics(path, TimeProvider.System);
            recorder.Record(FailureSource.Xaml, new Exception("synthetic"));
            Assert.Null(recorder.Description());
        }
        finally { File.Delete(path); }
    }
}
