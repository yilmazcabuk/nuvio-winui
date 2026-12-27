using Flyleaf.FFmpeg;
using Nuvio.Application.Alignment;
using static Flyleaf.FFmpeg.Raw;

namespace Nuvio.Media.Alignment;

internal sealed unsafe partial class MediaReader
{
    private const int Rate = 16_000;

    public AudioSample ReadAudio(int index, long startMs, CancellationToken ct)
    {
        if (index < 0 || index >= input->nb_streams || input->streams[index]->codecpar->codec_type != AVMediaType.Audio)
            throw new AlignmentException("Select an embedded audio track.");
        var stream = input->streams[index];
        using var decoder = new Decoder(stream);
        if (startMs > 0) Check(av_seek_frame(input, -1, OriginUs + startMs * 1000, SeekFlags.Backward));
        var samples = new float[120 * Rate];
        var frame = av_frame_alloc();
        if (frame == null) throw new OutOfMemoryException();
        SwrContext* converter = null;
        int used = 0;
        int inputRate = 0, channels = 0, format = 0;
        float[] output = [];
        try
        {
            while (used < samples.Length)
            {
                ct.ThrowIfCancellationRequested();
                int status = av_read_frame(input, packet);
                try
                {
                    if (status >= 0 && packet->stream_index != index) continue;
                    if (avcodec_send_packet(decoder.Codec, status >= 0 ? packet : null) < 0) break;
                    while (avcodec_receive_frame(decoder.Codec, frame) >= 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        var pts = frame->best_effort_timestamp;
                        if (pts == AV_NOPTS_VALUE) continue;
                        if (converter == null)
                        {
                            inputRate = frame->sample_rate;
                            channels = frame->ch_layout.nb_channels;
                            format = frame->format;
                            var layout = frame->ch_layout;
                            if (layout.order == AVChannelOrder.Unspec) av_channel_layout_default(&layout, channels);
                            var mono = AV_CHANNEL_LAYOUT_MONO;
                            Check(swr_alloc_set_opts2(ref converter, &mono, AVSampleFormat.Flt, Rate,
                                &layout, (AVSampleFormat)format, inputRate, 0, null));
                            Check(swr_init(converter));
                        }
                        if (frame->sample_rate != inputRate || frame->ch_layout.nb_channels != channels || frame->format != format)
                            throw new AlignmentException("The audio format changes inside this sample.");
                        var position = (ToUs(stream, pts) - OriginUs - startMs * 1000) * Rate / 1_000_000
                            - swr_get_delay(converter, Rate);
                        if (position >= samples.Length) return new(startMs, samples);
                        var capacity = Check(swr_get_out_samples(converter, frame->nb_samples));
                        if (capacity > 10 * Rate) throw new AlignmentException("Unexpected audio frame size.");
                        if (capacity > output.Length) output = new float[capacity];
                        fixed (float* pointer = output)
                        {
                            byte* bytes = (byte*)pointer;
                            int length = Check(swr_convert(converter, &bytes, capacity, frame->extended_data, frame->nb_samples));
                            if (position + length <= 0) continue;
                            int from = (int)Math.Max(0, -position);
                            int to = (int)Math.Max(0, position);
                            int copy = Math.Min(samples.Length - to, length - from);
                            output.AsSpan(from, copy).CopyTo(samples.AsSpan(to));
                            used = Math.Max(used, to + copy);
                        }
                    }
                }
                finally { av_packet_unref(packet); }
                if (status < 0) break;
            }
            return new(startMs, used == samples.Length ? samples : samples[..used]);
        }
        finally
        {
            if (converter != null) swr_free(ref converter);
            av_frame_free(ref frame);
        }
    }
}
