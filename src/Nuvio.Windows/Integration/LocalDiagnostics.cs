using System.Reflection;

namespace Nuvio.Windows.Integration;

public enum FailureSource { Xaml, Process, BackgroundTask }

/// <summary>One bounded local marker. No exception text, stack, local paths, links or network activity.</summary>
public sealed class LocalDiagnostics(string root, TimeProvider clock)
{
    private readonly string path = Path.Combine(root, "last-failure.json");
    private sealed record Report(FailureSource Source, DateTimeOffset At, int Code, Version? Version);

    public void Record(FailureSource source, Exception? error)
    {
        // This can run on a failing process' last thread. It must never hide the original failure.
        try
        {
            LocalState.Save(path, new Report(source, clock.GetUtcNow(), error?.HResult ?? 0,
                Assembly.GetEntryAssembly()?.GetName().Version));
        }
        catch (Exception) { }
    }

    public string? Description()
    {
        if (LocalState.Load<Report>(path) is not { } report || !Enum.IsDefined(report.Source)) return null;
        string operation = report.Source switch
        {
            FailureSource.Xaml => "Window",
            FailureSource.BackgroundTask => "Background task",
            _ => "Application"
        };
        return $"{operation} error 0x{report.Code:X8} · {report.At:yyyy-MM-dd HH:mm} UTC · v{report.Version}";
    }

    public void Clear() => File.Delete(path);
}
