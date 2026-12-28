using System.Reflection;

namespace Nuvio.Windows.Integration;

public enum FailureSource { Xaml, Process, BackgroundTask }

public sealed record LocalFailure(FailureSource Source, DateTimeOffset At, int Code, Version? Version);

/// <summary>One bounded local marker. No exception text, stack, local paths, links or network activity.</summary>
public sealed class LocalDiagnostics(string root, TimeProvider clock)
{
    private readonly string path = Path.Combine(root, "last-failure.json");

    public void Record(FailureSource source, Exception? error)
    {
        // This can run on a failing process' last thread. It must never hide the original failure.
        try
        {
            LocalState.Save(path, new LocalFailure(source, clock.GetUtcNow(), error?.HResult ?? 0,
                Assembly.GetEntryAssembly()?.GetName().Version));
        }
        catch (Exception) { }
    }

    public LocalFailure? Read() =>
        LocalState.Load<LocalFailure>(path) is { } report && Enum.IsDefined(report.Source) && report.At != default
            ? report : null;

    public void Clear() => File.Delete(path);
}
