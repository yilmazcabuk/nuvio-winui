using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Flyleaf.FFmpeg;
using Nuvio.Application.Alignment;
using Nuvio.Domain.Alignment;
using static Flyleaf.FFmpeg.Raw;

namespace Nuvio.Media.Alignment;

internal sealed unsafe partial class MediaReader : IDisposable
{
    private AVFormatContext* input;
    private AVPacket* packet;
    public List<int> TextTracks { get; } = [];

    internal static bool IsTextSubtitle(AVStream* stream)
    {
        var descriptor = avcodec_descriptor_get(stream->codecpar->codec_id);
        return descriptor != null && (descriptor->props & CodecPropFlags.TextSub) != 0;
    }

    public MediaReader(string file)
    {
        AVDictionary* options = null;
        try
        {
            Check(av_dict_set(ref options, "protocol_whitelist", "file", 0));
            Check(av_dict_set(ref options, "format_whitelist",
                "mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,avi,asf,mpeg,mpegts,ogg,wav,flac,aac,mp3,srt,ass,webvtt", 0));
            Check(avformat_open_input(ref input, file, null, ref options));
            Check(avformat_find_stream_info(input, null));
            packet = av_packet_alloc();
            if (packet == null) throw new OutOfMemoryException();
            for (int i = 0; i < input->nb_streams; i++)
            {
                var stream = input->streams[i]->codecpar;
                if (stream->codec_type != AVMediaType.Subtitle) continue;
                if (IsTextSubtitle(input->streams[i])) TextTracks.Add(i);
            }
        }
        catch { Dispose(); throw; }
        finally { av_dict_free(ref options); }
    }

    private long OriginUs => input->start_time == AV_NOPTS_VALUE ? 0 : input->start_time;

    private static int Check(int code) => code >= 0 ? code :
        throw new AlignmentException("Could not decode this local track. Choose a different reference or use manual timing.");

    private sealed class Decoder : IDisposable
    {
        public AVCodecContext* Codec;
        public Decoder(AVStream* stream)
        {
            var decoder = avcodec_find_decoder(stream->codecpar->codec_id);
            if (decoder == null) throw new AlignmentException("This track uses an unsupported codec.");
            Codec = avcodec_alloc_context3(decoder);
            if (Codec == null) throw new OutOfMemoryException();
            try
            {
                Check(avcodec_parameters_to_context(Codec, stream->codecpar));
                Codec->pkt_timebase = stream->time_base;
                Check(avcodec_open2(Codec, decoder, null));
            }
            catch { Dispose(); throw; }
        }
        public void Dispose() => avcodec_free_context(ref Codec);
    }

    private static long ToUs(AVStream* stream, long pts) =>
        av_rescale_q(pts, stream->time_base, new AVRational(1, 1_000_000));

    public Dictionary<int, IReadOnlyList<TimedCue>> ReadCaptions(int[] tracks, bool external, CancellationToken ct)
    {
        var decoders = new Dictionary<int, Decoder>();
        var output = new Dictionary<int, List<TimedCue>>();
        int chars = 0;
        try
        {
            foreach (int index in tracks)
            {
                if (!TextTracks.Contains(index)) continue;
                decoders.Add(index, new Decoder(input->streams[index]));
                output.Add(index, []);
            }
            if (decoders.Count == 0) return [];
            while (av_read_frame(input, packet) >= 0)
            {
                AVSubtitle subtitle = default;
                try
                {
                    ct.ThrowIfCancellationRequested();
                    int index = packet->stream_index;
                    if (!decoders.TryGetValue(index, out var decoder)) continue;
                    int got = 0;
                    if (avcodec_decode_subtitle2(decoder.Codec, &subtitle, &got, packet) < 0 || got == 0) continue;
                    var stream = input->streams[index];
                    long pts = subtitle.pts != AV_NOPTS_VALUE ? subtitle.pts :
                        packet->pts != AV_NOPTS_VALUE ? ToUs(stream, packet->pts) : AV_NOPTS_VALUE;
                    if (pts == AV_NOPTS_VALUE) continue;
                    var baseMs = (pts - (external ? 0 : OriginUs)) / 1000;
                    var start = Math.Max(0, baseMs + subtitle.start_display_time);
                    var end = subtitle.end_display_time is 0 or uint.MaxValue
                        ? start + ToUs(stream, packet->duration) / 1000 : baseMs + subtitle.end_display_time;
                    if (end <= start || end > 7L * 24 * 60 * 60 * 1000) continue;
                    for (int i = 0; i < subtitle.num_rects; i++)
                    {
                        var rect = subtitle.rects[i];
                        var text = rect->type == AVSubtitleType.Ass ? Dialogue(Marshal.PtrToStringUTF8((nint)rect->ass)) :
                            rect->type == AVSubtitleType.Text ? Marshal.PtrToStringUTF8((nint)rect->text) : null;
                        if (string.IsNullOrWhiteSpace(text)) continue;
                        if ((chars += text.Length) > 8 * 1024 * 1024 || output[index].Count >= 20_000)
                            throw new AlignmentException("This track has too many captions to retime.");
                        output[index].Add(new TimedCue(start, end, text.Trim()));
                    }
                }
                finally
                {
                    avsubtitle_free(&subtitle);
                    av_packet_unref(packet);
                }
            }
            return output.ToDictionary(entry => entry.Key, entry =>
                (IReadOnlyList<TimedCue>)entry.Value.OrderBy(cue => cue.StartMs).ToArray());
        }
        finally { foreach (var decoder in decoders.Values) decoder.Dispose(); }
    }

    [GeneratedRegex(@"\{\\[^}]*\}", RegexOptions.NonBacktracking)]
    private static partial Regex AssStyles();

    private static string? Dialogue(string? ass)
    {
        if (ass == null) return null;
        var fields = ass.Split(',', 9);
        if (fields.Length != 9 || fields[8].Contains(@"{\p1", StringComparison.OrdinalIgnoreCase)) return null;
        return AssStyles().Replace(fields[8], "").Replace(@"\N", "\n").Replace(@"\n", "\n").Replace(@"\h", " ");
    }

    public void Dispose()
    {
        if (packet != null) av_packet_free(ref packet);
        if (input != null) avformat_close_input(ref input);
    }
}
