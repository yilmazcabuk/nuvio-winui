using Nuvio.Domain.Party;

namespace Nuvio.Application.Party;

public sealed record VoiceMember(Guid MemberId, string DisplayName, bool Muted, bool Deafened, bool Speaking);
public sealed record VoicePacket(Guid Sender, byte[]? Audio = null, VoiceMember[]? Members = null);

public interface IPartyVoiceRemote
{
    Task<IVoiceChannel> ConnectVoiceAsync(Guid room, Guid seat, CancellationToken ct);
}

public interface IVoiceChannel : IDisposable
{
    Task StateAsync(bool muted, bool deafened, bool speaking, CancellationToken ct);
    Task SendAsync(byte[] pcm, CancellationToken ct);
    Task<VoicePacket> ReceiveAsync(CancellationToken ct);
}

public interface IPartyAudio : IDisposable
{
    const int FrameBytes = PartyVoiceActivity.FrameBytes;
    IAsyncEnumerable<byte[]> CaptureAsync(CancellationToken ct);
    void Play(Guid member, byte[] pcm);
    void Silence();
}

public sealed partial class PartySession
{
    public bool VoiceAvailable => remote is IPartyVoiceRemote && remote.VoiceEnabled && audio != null;
    public PartyVoice? Voice { get; private set; }
    private int voiceGeneration;

    public Task JoinVoiceAsync()
    {
        StopVoice();
        var generation = voiceGeneration;
        return RunAsync(ct => ConnectVoiceAsync(generation, ct));
    }

    private async Task ConnectVoiceAsync(int generation, CancellationToken ct)
    {
        if (generation != voiceGeneration) return;
        if (!Connected || !VoiceAvailable || !IsCompanion && player == null ||
            Snapshot?.MemberId is not Guid seat || audio == null ||
            remote is not IPartyVoiceRemote server) throw new PartyException("Voice is unavailable.");
        var room = RoomId;
        var channel = await server.ConnectVoiceAsync(room, seat, ct);
        try
        {
            guard(ct);
            if (generation != voiceGeneration || ct.IsCancellationRequested)
            {
                channel.Dispose();
                return;
            }
            Voice = new(channel, audio(), guard, id => Snapshot?.Members.Any(m => m.Id == id) == true && id != seat);
        }
        catch
        {
            channel.Dispose();
            throw;
        }
    }

    public void StopVoice()
    {
        voiceGeneration++;
        Voice?.Dispose();
        Voice = null;
    }
}

/// <summary>Join muted. Deafen stops capture, and un-deafening never unmutes the microphone.</summary>
public sealed class PartyVoice : IDisposable
{
    private readonly IVoiceChannel channel;
    private readonly IPartyAudio audio;
    private readonly Action<CancellationToken> guard;
    private readonly Func<Guid, bool> allowed;
    private readonly CancellationTokenSource life = new();
    private readonly SemaphoreSlim sender = new(1, 1);
    private readonly Lock output = new();
    private CancellationTokenSource? microphone;
    private Task recording = Task.CompletedTask;
    private volatile bool muted = true;
    private volatile bool deafened;
    private volatile VoiceMember[] members = [];
    private int stopped;
    public bool Connected => !life.IsCancellationRequested;
    public bool Muted => muted;
    public bool Deafened => deafened;
    public VoiceMember[] Members => members;

    internal PartyVoice(IVoiceChannel channel, IPartyAudio audio, Action<CancellationToken> guard, Func<Guid, bool> allowed)
    {
        this.channel = channel;
        this.audio = audio;
        this.guard = guard;
        this.allowed = allowed;
        _ = ListenAsync();
    }

    public async Task SetStateAsync(bool mute, bool deafen)
    {
        if (!Connected) throw new PartyException("Rejoin voice chat.");
        var ct = life.Token;
        try
        {
            muted = true;
            microphone?.Cancel();
            lock (output)
            {
                deafened = deafen;
                if (deafen) audio.Silence();
            }
            await recording;
            microphone?.Dispose();
            microphone = null;
            await sender.WaitAsync(ct);
            try
            {
                guard(ct);
                await channel.StateAsync(mute || deafen, deafen, false, ct);
                guard(ct);
                if (!mute && !deafen)
                {
                    muted = false;
                    microphone = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    recording = RecordAsync(microphone.Token);
                }
            }
            finally { sender.Release(); }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Dispose();
            throw new PartyException("Voice disconnected. Check your microphone or connection.");
        }
    }

    private async Task RecordAsync(CancellationToken ct)
    {
        var activity = new PartyVoiceActivity();
        try
        {
            await foreach (var pcm in audio.CaptureAsync(ct).ConfigureAwait(false))
            {
                if (pcm.Length != IPartyAudio.FrameBytes) continue;
                await sender.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    guard(ct);
                    if (muted || deafened) continue;
                    if (activity.Update(pcm))
                    {
                        await channel.StateAsync(false, false, activity.Speaking, life.Token).ConfigureAwait(false);
                        guard(ct);
                    }
                    if (!muted && !deafened) await channel.SendAsync(pcm, life.Token).ConfigureAwait(false);
                }
                finally { sender.Release(); }
            }
            if (!ct.IsCancellationRequested) Dispose();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { Dispose(); }
    }

    private async Task ListenAsync()
    {
        try
        {
            var ct = life.Token;
            while (!ct.IsCancellationRequested)
            {
                var packet = await channel.ReceiveAsync(ct).ConfigureAwait(false);
                guard(ct);
                if (packet.Members != null) members = packet.Members;
                if (packet.Audio is { Length: IPartyAudio.FrameBytes } bytes && allowed(packet.Sender))
                    lock (output)
                    {
                        if (!deafened && !ct.IsCancellationRequested) audio.Play(packet.Sender, bytes);
                    }
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Dispose(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        muted = true;
        life.Cancel();
        channel.Dispose();
        lock (output) audio.Dispose();
    }
}
