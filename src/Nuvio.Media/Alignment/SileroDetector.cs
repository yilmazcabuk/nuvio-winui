using System.Numerics;

namespace Nuvio.Media.Alignment;

// Silero VAD v5, 16 kHz branch. See Assets/audio_sync_NOTICE.md.
// A detector owns one sequence's recurrent state. Never share it across clips or seeks.
internal sealed class SileroDetector
{
    private const int Frame = 512;
    private const int Window = 256;
    private static readonly float[] Hann = Enumerable.Range(0, Window)
        .Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Window))).ToArray();
    private static readonly Complex[] Twiddle = Enumerable.Range(0, Window / 2)
        .Select(i => Complex.FromPolarCoordinates(1, -2 * Math.PI * i / Window)).ToArray();
    private readonly float[][] weights;
    private readonly float[] padded = new float[640];
    private readonly Complex[] spectrum = new Complex[Window];
    private readonly float[] magnitude = new float[129 * 4];
    private readonly float[] e0 = new float[128 * 4], e1 = new float[64 * 2], e2 = new float[64], e3 = new float[128];
    private readonly float[] hidden = new float[128], cell = new float[128], gates = new float[512];
    private readonly float[] column = new float[129 * 3];

    public SileroDetector(byte[] model)
    {
        using var reader = new BinaryReader(new MemoryStream(model, writable: false));
        int[] sizes = [128 * 129 * 3, 128, 64 * 128 * 3, 64, 64 * 64 * 3, 64, 128 * 64 * 3, 128,
            512 * 128, 512 * 128, 512, 512, 128, 1];
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("NSVAD16\0"u8) || reader.ReadInt32() != sizes.Length)
            throw new InvalidDataException();
        weights = new float[sizes.Length][];
        for (int t = 0; t < sizes.Length; t++)
        {
            if (reader.ReadInt32() != sizes[t]) throw new InvalidDataException();
            var tensor = weights[t] = new float[sizes[t]];
            for (int i = 0; i < tensor.Length; i++) tensor[i] = (float)reader.ReadHalf();
        }
    }

    public IReadOnlyList<long> Detect(ReadOnlySpan<float> samples, long origin, CancellationToken ct)
    {
        var result = new List<long>();
        int speaking = 0, quiet = 0;
        for (int offset = 0; offset + Frame <= samples.Length; offset += Frame)
        {
            ct.ThrowIfCancellationRequested();
            var probability = Process(samples.Slice(offset, Frame));
            if (probability >= 0.5)
            {
                quiet = 0;
                // Three consecutive positive frames avoid reacting to single-frame clicks.
                if (++speaking == 3) result.Add(origin + offset / 16 - 64);
            }
            else if (speaking < 3 || probability < .35 && ++quiet >= 10) speaking = 0;
        }
        return result;
    }

    private float Process(ReadOnlySpan<float> samples)
    {
        padded.AsSpan(512, 64).CopyTo(padded);
        samples.CopyTo(padded.AsSpan(64));
        for (int i = 0; i < 64; i++) padded[576 + i] = padded[574 - i];
        for (int frame = 0; frame < 4; frame++)
        {
            for (int i = 0; i < Window; i++) spectrum[i] = new Complex(padded[128 * frame + i] * Hann[i], 0);
            Transform(spectrum);
            for (int bin = 0; bin < 129; bin++) magnitude[bin * 4 + frame] = (float)spectrum[bin].Magnitude;
        }
        Convolve(magnitude, 4, 1, 0, e0);
        Convolve(e0, 4, 2, 2, e1);
        Convolve(e1, 2, 2, 4, e2);
        Convolve(e2, 1, 1, 6, e3);

        for (int g = 0; g < gates.Length; g++)
            gates[g] = weights[10][g] + weights[11][g] + Dot(weights[8], g * 128, e3) + Dot(weights[9], g * 128, hidden);
        float logit = weights[13][0];
        for (int i = 0; i < 128; i++)
        {
            cell[i] = Sigmoid(gates[128 + i]) * cell[i] + Sigmoid(gates[i]) * MathF.Tanh(gates[256 + i]);
            hidden[i] = Sigmoid(gates[384 + i]) * MathF.Tanh(cell[i]);
            logit += weights[12][i] * MathF.Max(0, hidden[i]);
        }
        return Sigmoid(logit);
    }

    private static float Sigmoid(float value) => 1 / (1 + MathF.Exp(-value));

    private void Convolve(float[] input, int length, int stride, int index, float[] output)
    {
        var bias = weights[index + 1];
        int outputLength = output.Length / bias.Length;
        var features = column.AsSpan(0, input.Length / length * 3);
        for (int t = 0; t < outputLength; t++)
        {
            int center = t * stride;
            for (int row = 0, j = 0; row < input.Length; row += length)
            {
                features[j++] = center == 0 ? 0 : input[row + center - 1];
                features[j++] = input[row + center];
                features[j++] = center + 1 == length ? 0 : input[row + center + 1];
            }
            for (int i = 0; i < bias.Length; i++)
                output[i * outputLength + t] = MathF.Max(0, bias[i] + Dot(weights[index], i * features.Length, features));
        }
    }

    private static float Dot(float[] matrix, int offset, ReadOnlySpan<float> vector)
    {
        var sum = Vector<float>.Zero;
        int i = 0;
        for (; i + Vector<float>.Count <= vector.Length; i += Vector<float>.Count)
            sum += new Vector<float>(matrix, offset + i) * new Vector<float>(vector[i..]);
        float value = Vector.Sum(sum);
        for (; i < vector.Length; i++) value += matrix[offset + i] * vector[i];
        return value;
    }

    private static void Transform(Complex[] frame)
    {
        for (int i = 1, j = 0; i < Window; i++)
        {
            int bit = Window >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i < j) (frame[i], frame[j]) = (frame[j], frame[i]);
        }
        for (int length = 2; length <= Window; length *= 2)
        {
            int half = length / 2;
            for (int start = 0; start < Window; start += length)
                for (int j = 0; j < half; j++)
                {
                    var index = start + j;
                    var odd = Twiddle[j * Window / length] * frame[index + half];
                    frame[index + half] = frame[index] - odd;
                    frame[index] += odd;
                }
        }
    }
}
