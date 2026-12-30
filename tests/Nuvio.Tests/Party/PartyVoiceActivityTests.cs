using System.Buffers.Binary;
using Nuvio.Domain.Party;

namespace Nuvio.Tests.Party;

public sealed class PartyVoiceActivityTests
{
    [Fact]
    public void SilenceOffsetQuietNoiseAndShortClicksDoNotShowSpeaking()
    {
        var activity = new PartyVoiceActivity();
        var silence = new byte[PartyVoiceActivity.FrameBytes];
        var offset = Enumerable.Repeat((byte)65, PartyVoiceActivity.FrameBytes).ToArray();
        var hiss = Tone(100);
        for (int i = 0; i < 10; i++)
        {
            Assert.False(activity.Update(silence));
            Assert.False(activity.Update(offset));
            Assert.False(activity.Update(hiss));
        }
        Assert.False(activity.Update([]));
        Assert.False(activity.Update(Tone(25_000)));
        Assert.False(activity.Update(silence));
        Assert.False(activity.Update(Tone(25_000)));
        Assert.False(activity.Update(Tone(25_000)));
        Assert.False(activity.Speaking);
    }

    [Fact]
    public void ContinuousSpeechAndPausesEmitOnlyTransitions()
    {
        var activity = new PartyVoiceActivity();
        var loud = Tone(short.MaxValue);
        var soft = Tone(250);
        var silence = new byte[PartyVoiceActivity.FrameBytes];
        for (int i = 0; i < 20; i++) Assert.False(activity.Update(soft));
        Assert.False(activity.Update(loud));
        Assert.False(activity.Update(loud));
        Assert.True(activity.Update(loud));
        Assert.True(activity.Speaking);
        for (int i = 0; i < 14; i++) Assert.False(activity.Update(silence));
        for (int i = 0; i < 20; i++) Assert.False(activity.Update(soft));
        for (int i = 0; i < 14; i++) Assert.False(activity.Update(silence));
        Assert.True(activity.Speaking);
        Assert.True(activity.Update(silence));
        Assert.False(activity.Speaking);
        Assert.False(activity.Update(silence));
    }

    private static byte[] Tone(short amplitude)
    {
        var frame = new byte[PartyVoiceActivity.FrameBytes];
        for (int i = 0; i < frame.Length; i += sizeof(short))
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(i), i % 64 < 32 ? amplitude : (short)-amplitude);
        return frame;
    }
}
