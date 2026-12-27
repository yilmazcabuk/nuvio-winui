using System.Text.Json.Nodes;
using Nuvio.Application.Migration;
using Nuvio.Domain.Settings;

namespace Nuvio.Infrastructure.Migration;

public sealed partial class KotlinProfileCodec
{
    private static readonly string[] WatchingFields =
    [
        "isVisible", "style", "sort_mode", "click_action", "upNextFromFurthestEpisode",
        "show_unaired_next_up", "use_episode_thumbnails_in_cw", "blur_continue_watching_next_up",
        "show_premieres_in_cw", "showResumePromptOnLaunch"
    ];

    private static ProfileSettings ReadWatching(JsonObject? values)
    {
        if (values == null) return new();
        var defaults = new ProfileSettings();
        bool Flag(string key, bool fallback) => values.ContainsKey(key) ? Required<bool>(values, key) : fallback;
        string? Token(string key) => values.ContainsKey(key) ? Required<string>(values, key) : null;

        // Unknown enum tokens are kept in the original JSON unless that exact setting is edited.
        return defaults with
        {
            ShowContinueWatching = Flag("isVisible", defaults.ShowContinueWatching),
            PreferFurthestEpisode = Flag("upNextFromFurthestEpisode", defaults.PreferFurthestEpisode),
            ShowUnairedNextUp = Flag("show_unaired_next_up", defaults.ShowUnairedNextUp),
            UseEpisodeThumbnails = Flag("use_episode_thumbnails_in_cw", defaults.UseEpisodeThumbnails),
            BlurNextUp = Flag("blur_continue_watching_next_up", defaults.BlurNextUp),
            ShowPremieres = Flag("show_premieres_in_cw", defaults.ShowPremieres),
            ResumePromptOnLaunch = Flag("showResumePromptOnLaunch", defaults.ResumePromptOnLaunch),
            WatchStyle = Token("style") switch
            {
                "Wide" => ContinueWatchingStyle.Wide,
                "Poster" => ContinueWatchingStyle.Poster,
                _ => defaults.WatchStyle
            },
            WatchOrder = Token("sort_mode") switch
            {
                "STREAMING_STYLE" => ContinueWatchingOrder.Streaming,
                "SPLIT_UPCOMING" => ContinueWatchingOrder.SplitUpcoming,
                _ => defaults.WatchOrder
            },
            WatchAction = Token("click_action") switch
            {
                "DETAILS" => ContinueWatchingAction.Details,
                "DETAILS_FOR_UPCOMING" => ContinueWatchingAction.DetailsForUpcoming,
                _ => defaults.WatchAction
            }
        };
    }

    private void PatchWatching(Dictionary<string, byte[]> files, LegacyCopy original, ProfileSettings before,
        ProfileSettings current)
    {
        // Kotlin dismissals are series IDs. WinUI keys identify individual episodes. Preserve
        // the exact dismissal array, including historical suffixes, instead of guessing a mapping.
        JsonObject? values = null;
        void Update(string name, JsonNode value)
        {
            values ??= Payload(original, Watching) ?? new JsonObject();
            values[name] = value;
        }

        if (before.ShowContinueWatching != current.ShowContinueWatching)
            Update("isVisible", current.ShowContinueWatching);
        if (before.PreferFurthestEpisode != current.PreferFurthestEpisode)
            Update("upNextFromFurthestEpisode", current.PreferFurthestEpisode);
        if (before.ShowUnairedNextUp != current.ShowUnairedNextUp)
            Update("show_unaired_next_up", current.ShowUnairedNextUp);
        if (before.UseEpisodeThumbnails != current.UseEpisodeThumbnails)
            Update("use_episode_thumbnails_in_cw", current.UseEpisodeThumbnails);
        if (before.BlurNextUp != current.BlurNextUp)
            Update("blur_continue_watching_next_up", current.BlurNextUp);
        if (before.ShowPremieres != current.ShowPremieres)
            Update("show_premieres_in_cw", current.ShowPremieres);
        if (before.ResumePromptOnLaunch != current.ResumePromptOnLaunch)
            Update("showResumePromptOnLaunch", current.ResumePromptOnLaunch);
        if (before.WatchStyle != current.WatchStyle)
            Update("style", current.WatchStyle.ToString());
        if (before.WatchOrder != current.WatchOrder)
            Update("sort_mode", current.WatchOrder switch
            {
                ContinueWatchingOrder.Streaming => "STREAMING_STYLE",
                ContinueWatchingOrder.SplitUpcoming => "SPLIT_UPCOMING",
                _ => "DEFAULT"
            });
        if (before.WatchAction != current.WatchAction)
            Update("click_action", current.WatchAction switch
            {
                ContinueWatchingAction.Details => "DETAILS",
                ContinueWatchingAction.DetailsForUpcoming => "DETAILS_FOR_UPCOMING",
                _ => "STREAM"
            });
        if (values != null)
            files[Watching] = Patch(files.GetValueOrDefault(Watching) ?? [], Key(Watching, original.Slot), values);
    }
}
