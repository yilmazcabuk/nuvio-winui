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
            var error = new IOException(@"C:\secret\personal-name.mkv",
                new InvalidOperationException("https://private.invalid/secret"));
            recorder.Record(FailureSource.Process, error);
            var raw = File.ReadAllText(Assert.Single(folder.GetFiles()).FullName);
            Assert.DoesNotContain("secret", raw);
            Assert.DoesNotContain("private.invalid", raw);
            Assert.DoesNotContain("personal-name", raw);
            var recovered = new LocalDiagnostics(folder.FullName, TimeProvider.System);
            var latest = Assert.IsType<LocalFailure>(recovered.Read());
            Assert.Equal(FailureSource.Process, latest.Source);
            Assert.Equal(error.HResult, latest.Code);
            Assert.Equal(TimeSpan.Zero, latest.At.Offset);
            recovered.Clear();
            Assert.Null(recorder.Read());
            Assert.Empty(folder.GetFiles());
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void ExistingLocalReportPreservesCodeTimeAndVersion()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "last-failure.json");
            File.WriteAllText(path, """
                {"Source":2,"At":"2026-12-20T10:30:00+00:00","Code":-1,"Version":"1.1.45.0"}
                """);
            var recorder = new LocalDiagnostics(folder.FullName, TimeProvider.System);
            var time = new DateTimeOffset(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);
            Assert.Equal(new LocalFailure(FailureSource.BackgroundTask, time, -1, new Version(1, 1, 45, 0)),
                recorder.Read());
            File.WriteAllText(path, """{"Source":99,"At":"2026-12-20T10:30:00+00:00"}""");
            Assert.Null(recorder.Read());
            File.WriteAllText(path, "{}");
            Assert.Null(recorder.Read());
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
            Assert.Null(recorder.Read());
        }
        finally { File.Delete(path); }
    }
}
