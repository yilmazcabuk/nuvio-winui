namespace Nuvio.Domain.Settings;

[Flags]
public enum PreferenceFields
{
    None = 0,
    RotateFeatured = 1,
    RotationSeconds = 2,
    ShowContinueWatching = 4,
    StartFullscreen = 8,
    Sort = 16,
    Filter = 32,
    All = RotateFeatured | RotationSeconds | ShowContinueWatching | StartFullscreen | Sort | Filter
}

public sealed record ProfileSettingsState(ProfileSettings Value, PreferenceFields Pending = PreferenceFields.None)
{
    // Earlier local-only files had no change mask. Keep their non-default choices on the first pull.
    public static ProfileSettingsState Restore(ProfileSettings value, PreferenceFields? pending) =>
        new(value, pending ?? Difference(new ProfileSettings(), value));

    public bool IsValid() => Value.IsValid() && (Pending & ~PreferenceFields.All) == 0;

    public ProfileSettingsState Edit(ProfileSettings original, ProfileSettings draft, bool syncEnabled)
    {
        // An open dialog may predate the last pull. Only apply the fields the user actually edited.
        var edits = Difference(original, draft);
        return new(Overlay(Value, draft, edits), syncEnabled ? Pending | edits : PreferenceFields.None);
    }

    public ProfileSettings Merge(ProfileSettings? remote) =>
        remote == null ? Value : Overlay(remote, Value, Pending);

    public ProfileSettingsState Acknowledge(ProfileSettingsState sent, ProfileSettings accepted)
    {
        // A save during the request can change a queued field or introduce a new one.
        var remaining = Pending & (~sent.Pending | Difference(sent.Value, Value));
        return new(Overlay(accepted, Value, remaining), remaining);
    }

    private static PreferenceFields Difference(ProfileSettings before, ProfileSettings after)
    {
        var result = PreferenceFields.None;
        if (before.RotateFeatured != after.RotateFeatured) result |= PreferenceFields.RotateFeatured;
        if (before.RotationSeconds != after.RotationSeconds) result |= PreferenceFields.RotationSeconds;
        if (before.ShowContinueWatching != after.ShowContinueWatching) result |= PreferenceFields.ShowContinueWatching;
        if (before.StartFullscreen != after.StartFullscreen) result |= PreferenceFields.StartFullscreen;
        if (before.Sort != after.Sort) result |= PreferenceFields.Sort;
        if (before.Filter != after.Filter) result |= PreferenceFields.Filter;
        return result;
    }

    private static ProfileSettings Overlay(ProfileSettings target, ProfileSettings source, PreferenceFields fields) =>
        target with
        {
            RotateFeatured = fields.HasFlag(PreferenceFields.RotateFeatured) ? source.RotateFeatured : target.RotateFeatured,
            RotationSeconds = fields.HasFlag(PreferenceFields.RotationSeconds) ? source.RotationSeconds : target.RotationSeconds,
            ShowContinueWatching = fields.HasFlag(PreferenceFields.ShowContinueWatching) ? source.ShowContinueWatching : target.ShowContinueWatching,
            StartFullscreen = fields.HasFlag(PreferenceFields.StartFullscreen) ? source.StartFullscreen : target.StartFullscreen,
            Sort = fields.HasFlag(PreferenceFields.Sort) ? source.Sort : target.Sort,
            Filter = fields.HasFlag(PreferenceFields.Filter) ? source.Filter : target.Filter
        };
}
