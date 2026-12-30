using System.Buffers.Binary;

namespace Nuvio.Domain.Party;

/// <summary>Tracks microphone activity for one uninterrupted recording. Never gates audio delivery.</summary>
public sealed class PartyVoiceActivity
{
    // Windows peers use 20 ms of 16 kHz mono signed PCM16 per frame.
    private const int Samples = 320;
    public const int FrameBytes = Samples * sizeof(short);
    private int consecutive;

    public bool Speaking { get; private set; }

    /// <returns>True only when the speaking indicator needs to change.</returns>
    public bool Update(ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length != FrameBytes) return false;
        long sum = 0, squares = 0;
        for (int i = 0; i < FrameBytes; i += sizeof(short))
        {
            int sample = BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]);
            sum += sample;
            squares += sample * sample;
        }

        // Compare RMS after removing DC offset. Start near -40 dBFS and hold down to -45 dBFS.
        long threshold = Speaking ? 180 : 330;
        bool active = Samples * squares - sum * sum >= threshold * threshold * Samples * Samples;
        if (active == Speaking)
        {
            consecutive = 0;
            return false;
        }
        // Ignore short clicks and keep the indicator stable across brief pauses between words.
        if (++consecutive < (Speaking ? 15 : 3)) return false;
        consecutive = 0;
        Speaking = active;
        return true;
    }
}
