using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Nuvio.Application.Party;

namespace Nuvio.Windows.Party;

/// <summary>Short WinMM queues. The microphone handle exists only inside the explicit unmuted capture loop.</summary>
public sealed class PartyAudio : IPartyAudio
{
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, WaveDevice> outputs = [];
    private bool closed;

    public async IAsyncEnumerable<byte[]> CaptureAsync([EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var input = new WaveDevice(input: true);
        while (!ct.IsCancellationRequested)
        {
            if (input.Read() is { } frame) yield return frame;
            else await Task.Delay(5, ct).ConfigureAwait(false);
        }
    }

    public void Play(Guid member, byte[] pcm)
    {
        if (pcm.Length != IPartyAudio.FrameBytes) return;
        lock (gate)
        {
            if (closed) return;
            if (!outputs.TryGetValue(member, out var device))
            {
                if (outputs.Count >= 6) return;
                outputs[member] = device = new WaveDevice(input: false);
            }
            device.Write(pcm);
        }
    }

    public void Silence()
    {
        lock (gate)
        {
            foreach (var device in outputs.Values) device.Dispose();
            outputs.Clear();
        }
    }

    public void Dispose()
    {
        lock (gate) closed = true;
        Silence();
    }

    private sealed class WaveDevice : IDisposable
    {
        private const int Mapper = -1;
        private const int Block = IPartyAudio.FrameBytes;
        private const int Done = 1;
        private static readonly int HeaderSize = Marshal.SizeOf<Header>();
        private readonly bool input;
        private readonly List<nint> buffers = [];
        private nint handle;
        private int next;

        public WaveDevice(bool input)
        {
            this.input = input;
            var format = new Format { Code = 1, Channels = 1, Rate = 16000, Bytes = 32000, Align = 2, Bits = 16 };
            Check(input ? waveInOpen(out handle, Mapper, ref format, 0, 0, 0)
                : waveOutOpen(out handle, Mapper, ref format, 0, 0, 0));
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    var pointer = Marshal.AllocHGlobal(HeaderSize + Block);
                    Marshal.StructureToPtr(new Header { Data = pointer + HeaderSize, Length = Block }, pointer, false);
                    var code = input ? waveInPrepareHeader(handle, pointer, HeaderSize)
                        : waveOutPrepareHeader(handle, pointer, HeaderSize);
                    if (code != 0) Marshal.FreeHGlobal(pointer);
                    Check(code);
                    buffers.Add(pointer);
                    if (input) Check(waveInAddBuffer(handle, pointer, HeaderSize));
                }
                if (input) Check(waveInStart(handle));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public byte[]? Read()
        {
            var pointer = buffers[next];
            var header = Marshal.PtrToStructure<Header>(pointer);
            if ((header.Flags & Done) == 0) return null;
            var frame = new byte[Block];
            Marshal.Copy(header.Data, frame, 0, Math.Clamp(header.Recorded, 0, Block));
            Check(waveInAddBuffer(handle, pointer, HeaderSize));
            next = (next + 1) % buffers.Count;
            return frame;
        }

        public void Write(byte[] frame)
        {
            const int queued = 16;
            var pointer = buffers[next];
            var header = Marshal.PtrToStructure<Header>(pointer);
            if ((header.Flags & queued) != 0) return; // Prefer a dropped packet over growing latency.
            Marshal.Copy(frame, 0, header.Data, Block);
            Check(waveOutWrite(handle, pointer, HeaderSize));
            next = (next + 1) % buffers.Count;
        }

        private static void Check(int code)
        {
            if (code != 0) throw new PartyException("The Windows audio device is unavailable.");
        }

        public void Dispose()
        {
            if (handle == 0) return;
            if (input) waveInReset(handle);
            else waveOutReset(handle);
            foreach (var pointer in buffers)
            {
                // Never free a buffer still owned by the Windows audio driver.
                var result = input ? waveInUnprepareHeader(handle, pointer, HeaderSize)
                    : waveOutUnprepareHeader(handle, pointer, HeaderSize);
                if (result == 0) Marshal.FreeHGlobal(pointer);
            }
            if (input) waveInClose(handle);
            else waveOutClose(handle);
            handle = 0;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Format
        {
            public ushort Code, Channels;
            public int Rate, Bytes;
            public ushort Align, Bits, Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public nint Data;
            public int Length, Recorded;
            public nuint User;
            public int Flags, Loops;
            public nint Next, Reserved;
        }

        [DllImport("winmm")] private static extern int waveInOpen(out nint h, int id, ref Format f, nint cb, nint data, int flags);
        [DllImport("winmm")] private static extern int waveInPrepareHeader(nint h, nint p, int size);
        [DllImport("winmm")] private static extern int waveInUnprepareHeader(nint h, nint p, int size);
        [DllImport("winmm")] private static extern int waveInAddBuffer(nint h, nint p, int size);
        [DllImport("winmm")] private static extern int waveInStart(nint h);
        [DllImport("winmm")] private static extern int waveInReset(nint h);
        [DllImport("winmm")] private static extern int waveInClose(nint h);
        [DllImport("winmm")] private static extern int waveOutOpen(out nint h, int id, ref Format f, nint cb, nint data, int flags);
        [DllImport("winmm")] private static extern int waveOutPrepareHeader(nint h, nint p, int size);
        [DllImport("winmm")] private static extern int waveOutUnprepareHeader(nint h, nint p, int size);
        [DllImport("winmm")] private static extern int waveOutWrite(nint h, nint p, int size);
        [DllImport("winmm")] private static extern int waveOutReset(nint h);
        [DllImport("winmm")] private static extern int waveOutClose(nint h);
    }
}
