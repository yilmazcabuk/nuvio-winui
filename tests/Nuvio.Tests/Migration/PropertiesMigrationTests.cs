using System.Text;
using System.Text.Json;
using Nuvio.Application.Migration;
using Nuvio.Infrastructure.Migration;

namespace Nuvio.Tests.Migration;

public sealed class PropertiesMigrationTests
{
    private const string Player = "nuvio_player_settings.properties";
    private readonly KotlinProfileCodec codec = new();

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void LastDefinitionWinsWithoutTouchingKotlinStringSetsOrLegacySecrets(string newline)
    {
        // DesktopStorage.putStringSet writes a JSON list through Properties.store(OutputStream).
        var prefix = string.Join(newline,
            "# Nuvio desktop preferences",
            "preferred_audio_language_2=tr",
            "api_key=legacy-plaintext-only",
            @"auth_token=enc\:dpapi\:v1\:PROTECTED-SIBLING",
            """stream_auto_play_selected_addons_2=["first\:source","a\=b","caf\u00E9",\""",
            """  "first\:source","comma,inside","\uD83C\uDF0D"]""",
            """stream_auto_play_selected_plugins_2=["a\\\\b","quote\\"inside"]""",
            """auto_skip_segment_types_2=["intro","credits"]""",
            "preferred_audio_language_1=fr", "");
        var key = @" preferred_audio_lan\" + newline + "\t" + @"guage_\u0032 : \u0065n";
        var suffix = newline + """escaped\ \#key\=\: = Café""" + newline + "preferred_audio_language_3=de";
        var bytes = Encoding.Latin1.GetBytes(prefix + key + suffix);
        var copy = new LegacyCopy(2, new Dictionary<string, byte[]> { [Player] = bytes });
        var before = codec.Decode(copy);
        Assert.Equal("en", before.Settings.PreferredAudioLanguage);
        Assert.Same(bytes, codec.Export(copy, before, before).Files[Player]);
        var guest = JsonSerializer.Serialize(before);
        Assert.DoesNotContain("legacy-plaintext-only", guest);
        Assert.DoesNotContain("PROTECTED-SIBLING", guest);
        Assert.DoesNotContain("first:source", guest);

        var changed = before with { Settings = before.Settings with { PreferredAudioLanguage = "es" } };
        var returned = codec.Export(copy, before, changed);
        Assert.Equal(Encoding.Latin1.GetBytes(prefix + "preferred_audio_language_2=es" + suffix),
            returned.Files[Player]);
        Assert.Equal(changed.Settings, codec.Decode(returned).Settings);
        Assert.Equal("fr", codec.Decode(returned with { Slot = 1 }).Settings.PreferredAudioLanguage);
        Assert.Equal("de", codec.Decode(returned with { Slot = 3 }).Settings.PreferredAudioLanguage);
    }
}
