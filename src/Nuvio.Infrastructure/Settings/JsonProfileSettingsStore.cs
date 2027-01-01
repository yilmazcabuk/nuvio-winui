using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Infrastructure.Settings;

/// <summary>Local preferences only. The composition root provides the account and profile directory.</summary>
public sealed class JsonProfileSettingsStore(string profileDirectory) : IProfileSettingsStore
{
    private const int Version = 1;
    private const int MaxPortableBytes = 16 * 1024;
    // Local hidden and pending episode keys can each contain 300 escaped provider IDs.
    private const int MaxLocalBytes = 4 * 1024 * 1024;
    private const string PortableFormat = "nuvio-winui.preferences";
    private sealed record Document(int Version, JsonObject Settings, string? Format = null,
        PreferenceFields? Pending = null, IReadOnlyList<string>? LocalSearches = null, NextUpVisibility? NextUp = null)
    {
        [JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; init; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter<LibrarySort>(allowIntegerValues: false),
            new JsonStringEnumConverter<PreferenceFields>(allowIntegerValues: false),
            new JsonStringEnumConverter<DesktopNavigationLayout>(allowIntegerValues: false),
            new JsonStringEnumConverter<HomeLayout>(allowIntegerValues: false),
            new JsonStringEnumConverter<DetailsLayout>(allowIntegerValues: false),
            new JsonStringEnumConverter<ProfileTheme>(allowIntegerValues: false),
            new JsonStringEnumConverter<ContinueWatchingStyle>(allowIntegerValues: false),
            new JsonStringEnumConverter<ContinueWatchingOrder>(allowIntegerValues: false),
            new JsonStringEnumConverter<ContinueWatchingAction>(allowIntegerValues: false),
            new JsonStringEnumConverter<LibraryFilter>(allowIntegerValues: false)
        }
    };

    private readonly string path = Path.Combine(Path.GetFullPath(profileDirectory), "settings.json");
    private Document? original;

    public async Task<ProfileSettingsState?> ReadAsync(CancellationToken ct)
    {
        original = null;
        try
        {
            var document = await ReadDocumentAsync(path, null, ct).ConfigureAwait(false);
            var value = Decode(document.Settings);
            original = document;
            var pending = document.Pending;
            if (pending == PreferenceFields.All)
            {
                // Earlier files could mark every known field as "All". Newly introduced defaults
                // must not overwrite choices that already exist on another device.
                foreach (var field in Enum.GetValues<PreferenceFields>())
                    if (field is not (PreferenceFields.All or PreferenceFields.Ambient) && !ContainsField(document.Settings, field))
                        pending &= ~field;
            }
            return ProfileSettingsState.Restore(value, pending) with
            {
                LocalSearches = SearchHistory.Normalize(document.LocalSearches ?? []),
                NextUp = document.NextUp ?? NextUpVisibility.Empty
            };
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static bool ContainsField(JsonObject settings, PreferenceFields field)
    {
        const string ambient = nameof(ProfileSettings.Ambient);
        var name = field.ToString();
        return name.StartsWith(ambient, StringComparison.Ordinal)
            ? settings[ambient] is JsonObject options && options.ContainsKey(name[ambient.Length..])
            : settings.ContainsKey(name);
    }

    public async Task WriteAsync(ProfileSettingsState value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Keep unknown keys from this profile locally. Never transfer them to another profile.
        var fields = original?.Settings.DeepClone().AsObject() ?? new JsonObject();
        ApplyFields(fields, JsonSerializer.SerializeToNode(value.Value, Json)!.AsObject());
        var document = new Document(Version, fields, Pending: value.Pending,
            LocalSearches: value.LocalSearches.Count == 0 ? null : value.LocalSearches,
            NextUp: value.NextUp is { Hidden.Count: 0, Pending.Count: 0 } ? null : value.NextUp) { Other = original?.Other };
        await PublishAsync(path, document, ct).ConfigureAwait(false);
        original = document;
    }

    public Task ExportAsync(string destination, ProfileSettings value, CancellationToken ct)
    {
        if (string.Equals(path, Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase) ||
            !Path.GetExtension(destination).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a separate JSON file.");
        return PublishAsync(destination, new Document(Version, PortableFields(value), PortableFormat), ct);
    }

    public async Task<ProfileSettings> ReadImportAsync(string source, ProfileSettings defaults, CancellationToken ct)
    {
        var document = await ReadDocumentAsync(source, PortableFormat, ct).ConfigureAwait(false);
        return DecodePortable(document.Settings, defaults);
    }

    internal static ProfileSettings DecodePortable(JsonObject incoming, ProfileSettings defaults)
    {
        var fields = PortableFields(defaults);
        if (!ApplyFields(fields, incoming, knownOnly: true)) throw new InvalidDataException("No supported preferences found.");
        return Decode(fields);
    }

    // A partial import overlays only known keys on the draft. For a local save or sync push,
    // overlay the written preferences on that same document to preserve its unknown nested keys.
    internal static bool ApplyFields(JsonObject fields, JsonObject incoming, bool knownOnly = false)
    {
        var recognized = false;
        foreach (var (name, data) in incoming)
        {
            if (knownOnly && !fields.ContainsKey(name)) continue;
            if (fields[name] is JsonObject target && data is JsonObject nested)
            {
                recognized |= ApplyFields(target, nested, knownOnly);
                continue;
            }
            fields[name] = data?.DeepClone();
            recognized = true;
        }
        return recognized;
    }

    // Explicit allowlist, independent of future additions to the on-disk profile.
    internal static JsonObject PortableFields(ProfileSettings value) => new()
    {
        [nameof(value.RotateFeatured)] = value.RotateFeatured,
        [nameof(value.RotationSeconds)] = value.RotationSeconds,
        [nameof(value.ShowContinueWatching)] = value.ShowContinueWatching,
        [nameof(value.StartFullscreen)] = value.StartFullscreen,
        [nameof(value.Sort)] = value.Sort.ToString(),
        [nameof(value.Filter)] = value.Filter.ToString(),
        [nameof(value.ColorTheme)] = value.ColorTheme.ToString(),
        [nameof(value.DesktopNavigation)] = value.DesktopNavigation.ToString(),
        [nameof(value.HomeLayout)] = value.HomeLayout.ToString(),
        [nameof(value.DetailsLayout)] = value.DetailsLayout.ToString(),
        [nameof(value.Ambient)] = new JsonObject
        {
            [nameof(value.Ambient.Enabled)] = value.Ambient.Enabled,
            [nameof(value.Ambient.Intensity)] = value.Ambient.Intensity,
            [nameof(value.Ambient.Motion)] = value.Ambient.Motion,
            [nameof(value.Ambient.Player)] = value.Ambient.Player,
            [nameof(value.Ambient.Home)] = value.Ambient.Home,
            [nameof(value.Ambient.Details)] = value.Ambient.Details,
            [nameof(value.Ambient.Streams)] = value.Ambient.Streams,
            [nameof(value.Ambient.Browse)] = value.Ambient.Browse,
            [nameof(value.Ambient.Other)] = value.Ambient.Other
        },
        [nameof(value.Amoled)] = value.Amoled,
        [nameof(value.RecentSearchesEnabled)] = value.RecentSearchesEnabled,
        [nameof(value.PreferredAudioLanguage)] = value.PreferredAudioLanguage,
        [nameof(value.PreferredSubtitleLanguage)] = value.PreferredSubtitleLanguage,
        [nameof(value.SecondaryAudioLanguage)] = value.SecondaryAudioLanguage,
        [nameof(value.UseForcedSubtitles)] = value.UseForcedSubtitles,
        [nameof(value.SecondarySubtitleLanguage)] = value.SecondarySubtitleLanguage,
        [nameof(value.WatchStyle)] = value.WatchStyle.ToString(),
        [nameof(value.WatchOrder)] = value.WatchOrder.ToString(),
        [nameof(value.WatchAction)] = value.WatchAction.ToString(),
        [nameof(value.PreferFurthestEpisode)] = value.PreferFurthestEpisode,
        [nameof(value.ShowUnairedNextUp)] = value.ShowUnairedNextUp,
        [nameof(value.UseEpisodeThumbnails)] = value.UseEpisodeThumbnails,
        [nameof(value.BlurNextUp)] = value.BlurNextUp,
        [nameof(value.ShowPremieres)] = value.ShowPremieres,
        [nameof(value.ResumePromptOnLaunch)] = value.ResumePromptOnLaunch
    };

    private static ProfileSettings Decode(JsonObject fields)
    {
        try { return fields.Deserialize<ProfileSettings>(Json) ?? throw new InvalidDataException("Missing preferences."); }
        catch (JsonException e) { throw new InvalidDataException("Invalid preferences.", e); }
    }

    private static async Task<Document> ReadDocumentAsync(string source, string? format, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            await using var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                4096, FileOptions.Asynchronous);
            if (file.Length > (format == null ? MaxLocalBytes : MaxPortableBytes))
                throw new InvalidDataException("Saved settings are too large.");
            var data = await JsonSerializer.DeserializeAsync<Document>(file, Json, ct).ConfigureAwait(false);
            return data is { Version: Version } && data.Format == format ? data :
                throw new InvalidDataException("Unsupported settings format.");
        }
        // JsonObject can surface a duplicate property as an ArgumentException.
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Could not read profile settings.", e);
        }
    }

    private static async Task PublishAsync(string destination, Document document, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var pending = $"{destination}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(file, document, Json, ct).ConfigureAwait(false);
                await file.FlushAsync(ct).ConfigureAwait(false);
                if (file.Length > (document.Format == null ? MaxLocalBytes : MaxPortableBytes))
                    throw new InvalidDataException("Saved settings are too large.");
            }
            ct.ThrowIfCancellationRequested();
            File.Move(pending, destination, overwrite: true);
        }
        finally { File.Delete(pending); }
    }
}
