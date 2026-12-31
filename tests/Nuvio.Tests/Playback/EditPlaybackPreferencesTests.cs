using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Playback;

public sealed class EditPlaybackPreferencesTests
{
    private sealed class Store : IPlaybackPreferenceStore
    {
        internal Dictionary<string, PlayerTrackPreferences> Tracks { get; } = [];
        internal Dictionary<(PlaybackDelay, string), int> Delays { get; } = [];
        internal float? Brightness;
        internal int Writes;
        public PlayerTrackPreferences? LoadTracks(string contentId) => Tracks.GetValueOrDefault(contentId);
        public void SaveTracks(string contentId, PlayerTrackPreferences preferences)
        {
            Writes++;
            Tracks[contentId] = preferences;
        }
        public int? LoadDelay(PlaybackDelay scope, string key) =>
            Delays.TryGetValue((scope, key), out int value) ? value : null;
        public void SaveDelay(PlaybackDelay scope, string key, int delayMs) => Delays[(scope, key)] = delayMs;
        public float? LoadBrightness() => Brightness;
        public void SaveBrightness(float level) => Brightness = level;
    }

    [Fact]
    public void ContentChoicesMergeAcrossLayersAndExplicitOffDiffersFromAutomatic()
    {
        var store = new Store();
        var edit = new EditPlaybackPreferences(store);
        edit.SelectInternalSubtitle(" ", null);
        edit.SelectAudio("", new(9, "ignored", null));
        edit.SelectAudio("movie", new(0, "German", "deu"));
        Assert.False(edit.TryResolveSubtitle("movie", [], out _));
        edit.SelectInternalSubtitle("movie", null);
        edit.SelectInternalSubtitle("movie", new(2, "Spanish", "es"), secondary: true);
        edit.SelectInternalSubtitle("movie", new(2, "Spanish", "es"), secondary: true);
        Assert.Equal(3, store.Writes);
        Assert.Equal("movie", Assert.Single(store.Tracks).Key);
        Assert.Equal(0, edit.Tracks("movie")?.Audio?.Id);
        Assert.True(edit.TryResolveSubtitle("movie", [], out var disabled));
        Assert.Null(disabled);
        Assert.True(edit.TryResolveSubtitle("movie", [new(3, "Spanish", "spa")], out var alternate, secondary: true));
        Assert.Equal(3, alternate);
        Assert.Null(edit.Tracks("movie "));
        Assert.Null(edit.Tracks("MOVIE"));
        edit.SelectAudio("movie", null);
        Assert.Null(edit.Tracks("movie")?.Audio);
        Assert.NotNull(edit.Tracks("movie")?.Secondary);
    }

    [Fact]
    public void PositionalTrackReuseCannotSubstituteAChangedLanguageOrForcedFlag()
    {
        var edit = new EditPlaybackPreferences(new Store());
        edit.SelectAudio("show", new(1, "Original", "eng"));
        Assert.Equal(5, edit.ResolveAudio("show",
            [new(1, "Original", "fra"), new(3, "Commentary", "eng"), new(5, "Original", "en")]));
        Assert.Null(edit.ResolveAudio("show", [new(1, "Original", "fr")]));
        edit.SelectInternalSubtitle("show", new(3, "English", "en", IsForced: true));
        PlaybackTrack[] different = [new(3, "English", "en"), new(4, "French", "fra", IsForced: true)];
        Assert.False(edit.TryResolveSubtitle("show", different, out _));
        Assert.True(edit.TryResolveSubtitle("show", [.. different, new(7, "English forced", "eng")], out int? id));
        Assert.Equal(7, id);
        edit.SelectInternalSubtitle("show", new(3, "English", "en"));
        Assert.False(edit.TryResolveSubtitle("show", [new(3, "English forced", "en")], out _));
    }

    [Fact]
    public void ChangingEpisodesRespectsRoleAndDefaultBeforeStreamOrder()
    {
        var store = new Store();
        var editor = new EditPlaybackPreferences(store);
        var first = new PlaybackPreferences(editor, new(2, "show", "one", "Show", 1, 1));
        var next = new PlaybackPreferences(editor, new(2, "show", "two", "Show", 1, 2));
        first.AudioSelected(new(1, "Original", "eng"));
        PlaybackTrack[] choices = [
            new(1, "Original commentary", "eng"),
            new(2, "Original", "eng") { Role = TrackRole.AudioDescription },
            new(3, "Stereo", "eng"),
            new(4, "Main", "en") { IsDefault = true }];
        Assert.Equal(4, next.PreferredAudio(choices));
        Assert.Equal(4, next.PreferredAudio(choices.Reverse().ToArray()));
        Assert.Null(next.PreferredAudio(choices[..2]));
        first.AudioSelected(choices[1]);
        Assert.Equal(2, next.PreferredAudio(choices));
        first.AudioSelected(choices[0]);
        Assert.Equal(9, next.PreferredAudio([choices[3], new(9, "Director's commentary", "en")]));
        Assert.Null(next.PreferredAudio(choices[1..]));
    }

    [Fact]
    public void AutomaticLanguageNeverPrefersCommentaryOverMainAudio()
    {
        PlaybackTrack[] available = [
            new(1, "English", "en") { Role = TrackRole.Commentary, IsDefault = true },
            new(2, "Director Commentary", "eng"),
            new(3, "Audio Description", "eng"),
            new(4, "Stereo", "fr"),
            new(5, "Main", "es") ];
        Assert.Equal(5, EditPlaybackPreferences.AutomaticAudio(new("en", "none", "es"), "en", available));
        Assert.Equal(4, EditPlaybackPreferences.AutomaticAudio(null, "en", available));
        Assert.Equal(3, EditPlaybackPreferences.AutomaticAudio(null, "en", available[..3]));
        Assert.Null(EditPlaybackPreferences.AutomaticAudio(null, "en", available[3..]));
        Assert.Equal(7, EditPlaybackPreferences.AutomaticAudio(new("en", "none"), "en",
            [.. available, new(6, "Original", "en"), new(7, "Main", "en") { IsDefault = true }]));
    }

    [Fact]
    public void RestoringTheSecondLineSkipsUnsupportedTracksAndKeepsAccessibilityChoices()
    {
        var edit = new EditPlaybackPreferences(new Store());
        edit.SelectInternalSubtitle("show", new(3, "English SDH", "eng"), secondary: true);
        PlaybackTrack[] tracks = [
            new(3, "English SDH", "eng") { SupportsSecondLine = false },
            new(4, "English", "en"),
            new(5, "English", "en") { Role = TrackRole.HearingImpaired } ];
        Assert.True(edit.TryResolveSubtitle("show", tracks, out var selected, secondary: true));
        Assert.Equal(5, selected);
        Assert.False(edit.TryResolveSubtitle("show", tracks[..2], out _, secondary: true));
    }

    [Fact]
    public void SidecarsRequireAVisibleMatchingFileAndNeverPersistArbitraryPaths()
    {
        var edit = new EditPlaybackPreferences(new Store());
        edit.SelectInternalSubtitle("film", new(-1, "Film.de", "de", IsExternal: true));
        Assert.False(edit.TryResolveSubtitle("film", [new(-1, "Other.de", "de", true)], out _));
        Assert.False(edit.TryResolveSubtitle("film", [new(3, "Film.de", "de")], out _));
        Assert.True(edit.TryResolveSubtitle("film", [new(-7, "Film.de", "deu", true)], out var id));
        Assert.Equal(-7, id);
        edit.SelectInternalSubtitle("film", new(-2, @"C:\private\file.srt", "de", true));
        Assert.Null(edit.Tracks("film")?.Primary?.Track?.Label);
        edit.SelectAudio("film", new(-2, "https://private.invalid/file.mp3", "en", true));
        Assert.Null(edit.Tracks("film")?.Audio?.Label);
        Assert.Null(edit.ResolveAudio("film", [new(-2, "Different", "en", true)]));
    }

    [Fact]
    public void TransientAudioIsNotStoredAndDelayKeysAreIndependent()
    {
        var store = new Store();
        var edit = new EditPlaybackPreferences(store);
        Assert.Equal(50, edit.SetAudioDelay(null, 50));
        Assert.Equal(-60_000, edit.SetAudioDelay(" ", int.MinValue));
        Assert.Empty(store.Delays);
        edit.SetAudioDelay("headset", int.MaxValue);
        edit.SetSubtitleDelay("episode", int.MinValue);
        edit.SetSubtitleDelay("episode", 200, secondary: true);
        Assert.Equal(60_000, edit.AudioDelay("headset"));
        Assert.Equal(0, edit.AudioDelay("speaker"));
        Assert.Equal(0, edit.AudioDelay("episode"));
        Assert.Equal(-60_000, edit.SubtitleDelay("episode"));
        Assert.Equal(200, edit.SubtitleDelay("episode", secondary: true));
        Assert.Equal(0, edit.SubtitleDelay("other"));
        Assert.Equal(0, edit.SubtitleDelay("headset"));
    }

    [Fact]
    public void OnlyAnAppliedFiniteBrightnessIsRemembered()
    {
        var store = new Store { Brightness = float.NaN };
        var edit = new EditPlaybackPreferences(store);
        Assert.Null(edit.Brightness());
        Assert.Null(edit.SetBrightness(float.NaN, _ => throw new Exception("Invalid input reached the renderer.")));
        Assert.Equal(.9f, edit.SetBrightness(2f, requested => { Assert.Equal(1f, requested); return .9f; }));
        Assert.Null(edit.SetBrightness(-1, requested => { Assert.Equal(0, requested); return null; }));
        Assert.Null(edit.SetBrightness(.1f, _ => float.PositiveInfinity));
        Assert.Equal(.9f, edit.Brightness());
    }
}
