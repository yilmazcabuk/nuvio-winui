using Nuvio.Application.Updates;
using Nuvio.Windows.Integration;

namespace Nuvio.Windows.Updates;

public sealed class DeviceUpdatePreferences(string root) : IUpdatePreferences
{
    private readonly string path = Path.Combine(root, "updates.json");

    public UpdatePreferences Load() => LocalState.Load<UpdatePreferences>(path) is { } p &&
        Enum.IsDefined(p.Channel) && p.IgnoredTag is not { Length: > 80 } ? p : new();

    public void Save(UpdatePreferences preferences)
    {
        if (!Enum.IsDefined(preferences.Channel) || preferences.IgnoredTag is { Length: > 80 })
            throw new ArgumentException("Invalid update preferences.");
        LocalState.Save(path, preferences);
    }
}
