using System.Runtime.InteropServices;
using PhosphorForge.Audio;
using PhosphorForge.Core.Engine;

namespace PhosphorForge.Tests.Audio;

public class EngineWaveProviderTests
{
    [Fact]
    public void Format_is_stereo_ieee_float_at_engine_rate()
    {
        var provider = new EngineWaveProvider(new SignalEngine(96000), 96000);
        provider.WaveFormat.Channels.Should().Be(2);
        provider.WaveFormat.SampleRate.Should().Be(96000);
        provider.WaveFormat.Encoding.Should().Be(NAudio.Wave.WaveFormatEncoding.IeeeFloat);
    }

    [Fact]
    public void Read_writes_engine_samples_into_byte_buffer_at_offset()
    {
        var engine = new SignalEngine();
        engine.SetScene(CircleScene.Instance);
        engine.SetImmediate(EngineParam.ShapeSize, 1);
        engine.SetImmediate(EngineParam.MasterVolume, 0.5);
        engine.SetImmediate(EngineParam.Oversampling, 1);
        engine.SetImmediate(EngineParam.DcBlocker, false);
        var provider = new EngineWaveProvider(engine, 48000);

        var buffer = new byte[8 + (8 * 64) + 3];
        provider.Read(buffer, 8, (8 * 64) + 3).Should().Be((8 * 64) + 3);

        buffer.AsSpan(0, 8).ToArray().Should().OnlyContain(b => b == 0, "Bereich vor dem Offset bleibt unberührt");
        var floats = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(8, 8 * 64));
        floats[0].Should().BeApproximately(0.5f, 1e-5f); // Kreis bei Phase 0: (r, 0)
        floats[1].Should().BeApproximately(0f, 1e-5f);
        buffer.AsSpan(8 + (8 * 64), 3).ToArray().Should().OnlyContain(b => b == 0, "angebrochene Frames werden mit Stille gefüllt");
    }
}
