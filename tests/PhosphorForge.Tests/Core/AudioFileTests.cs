using System.Buffers.Binary;
using System.Text;
using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Engine;

namespace PhosphorForge.Tests.Core;

public class AudioFileTests
{
    /// <summary>Testsignal: Lissajous plus Rauschen, Werte bis an die Grenzen (auch ±1 und darüber).</summary>
    private static float[] TestSignal(int frames, int seed = 1)
    {
        var rnd = new Random(seed);
        var s = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var t = i / 48000.0;
            s[2 * i] = (float)((0.7 * Math.Sin(2 * Math.PI * 220 * t)) + (0.05 * (rnd.NextDouble() - 0.5)));
            s[(2 * i) + 1] = (float)((0.7 * Math.Cos(2 * Math.PI * 330 * t)) + (0.05 * (rnd.NextDouble() - 0.5)));
        }

        s[0] = 1f;
        s[1] = -1f;
        s[2] = 1.5f;   // wird begrenzt
        s[3] = float.NaN; // wird zu 0
        return s;
    }

    [Fact]
    public void Wav_16_bit_header_and_samples_are_bit_exact()
    {
        var ms = new MemoryStream();
        using (var w = new WavWriter(ms, 44100, SampleFormat.Pcm16, leaveOpen: true))
        {
            w.Write([0f, 0f, 1f, -1f, 0.5f, -0.25f]);
        }

        var b = ms.ToArray();
        b.Length.Should().Be(44 + 12);
        Encoding.ASCII.GetString(b, 0, 4).Should().Be("RIFF");
        BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)).Should().Be((uint)(b.Length - 8));
        Encoding.ASCII.GetString(b, 8, 8).Should().Be("WAVEfmt ");
        BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16)).Should().Be(16);
        BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(20)).Should().Be(1);      // PCM
        BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(22)).Should().Be(2);      // Stereo
        BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(24)).Should().Be(44100);
        BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(28)).Should().Be(44100 * 4);
        BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(32)).Should().Be(4);
        BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(34)).Should().Be(16);
        Encoding.ASCII.GetString(b, 36, 4).Should().Be("data");
        BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(40)).Should().Be(12);
        short S(int i) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(44 + (2 * i)));
        new[] { S(0), S(1), S(2), S(3), S(4), S(5) }.Should().Equal(0, 0, 32767, -32767, 16384, -8192);
    }

    [Fact]
    public void Wav_24_bit_and_float_round_trip()
    {
        var signal = TestSignal(3000);
        foreach (var format in new[] { SampleFormat.Pcm24, SampleFormat.Float32 })
        {
            var ms = new MemoryStream();
            using (var w = new WavWriter(ms, 96000, format, leaveOpen: true))
            {
                w.Write(signal);
                w.FramesWritten.Should().Be(3000);
            }

            var back = WavReader.Read(ms.ToArray());
            back.SampleRate.Should().Be(96000);
            back.Frames.Should().Be(3000);
            back.SourceBits.Should().Be(format == SampleFormat.Pcm24 ? 24 : 32);
            for (var i = 4; i < signal.Length; i++)
            {
                back.Interleaved[i].Should().BeApproximately(signal[i], format == SampleFormat.Float32 ? 0f : 2e-7f);
            }

            back.Interleaved[2].Should().Be(format == SampleFormat.Float32 ? 1.5f : 1f); // Ganzzahl begrenzt, Gleitkomma nicht
            back.Interleaved[3].Should().Be(0f);  // NaN → 0
        }
    }

    [Fact]
    public void Wav_float_has_fact_chunk_and_odd_data_is_padded()
    {
        var ms = new MemoryStream();
        using (var w = new WavWriter(ms, 48000, SampleFormat.Float32, channels: 1, leaveOpen: true))
        {
            w.Write([0.25f, -0.5f, 1f]);
        }

        var b = ms.ToArray();
        BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(20)).Should().Be(3); // IEEE float
        Encoding.ASCII.GetString(b, 38, 4).Should().Be("fact");
        BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(46)).Should().Be(3);
        var mono = WavReader.Read(b);
        mono.SourceChannels.Should().Be(1);
        mono.Interleaved.Should().Equal(0.25f, 0.25f, -0.5f, -0.5f, 1f, 1f); // Mono wird verdoppelt

        var odd = new MemoryStream();
        using (var w = new WavWriter(odd, 8000, SampleFormat.Pcm24, channels: 1, leaveOpen: true))
        {
            w.Write([0.1f]);
        }

        (odd.Length % 2).Should().Be(0);
        WavReader.Read(odd.ToArray()).Frames.Should().Be(1);
    }

    [Fact]
    public void Wav_reader_rejects_garbage()
    {
        var notWav = () => WavReader.Read(Encoding.ASCII.GetBytes("hello world, not a wav"));
        notWav.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData(16, 10000)]
    [InlineData(24, 10000)]
    [InlineData(16, 4096)]
    [InlineData(24, 3)]
    public void Flac_round_trip_is_lossless(int bits, int frames)
    {
        var signal = TestSignal(frames);
        var ms = new MemoryStream();
        using (var enc = new FlacEncoder(ms, 48000, bits, leaveOpen: true))
        {
            enc.Write(signal.AsSpan(0, Math.Min(signal.Length, 2 * 777)));
            enc.Write(signal.AsSpan(Math.Min(signal.Length, 2 * 777)));
        }

        var back = FlacReader.Read(ms.ToArray());
        back.SampleRate.Should().Be(48000);
        back.SourceBits.Should().Be(bits);
        back.Frames.Should().Be(frames);
        for (var i = 0; i < signal.Length; i++)
        {
            var expected = SampleConvert.ToInt(signal[i], bits);
            var actual = (int)Math.Round(back.Interleaved[i] * (double)((1 << (bits - 1)) - 1));
            actual.Should().Be(expected, $"Sample {i}");
        }
    }

    [Fact]
    public void Flac_handles_silence_and_correlated_channels()
    {
        // Stille (CONSTANT), identische Kanäle (Seitenkanal = 0) und große Sprünge (VERBATIM-Fall).
        var frames = 9000;
        var s = new float[frames * 2];
        var rnd = new Random(5);
        for (var i = 4096; i < frames; i++)
        {
            var v = i < 8192 ? (float)Math.Sin(i * 0.01) : (float)((rnd.NextDouble() * 2) - 1);
            s[2 * i] = v;
            s[(2 * i) + 1] = i < 8192 ? v : -v;
        }

        var ms = new MemoryStream();
        using (var enc = new FlacEncoder(ms, 44100, 16, leaveOpen: true))
        {
            enc.Write(s);
        }

        var back = FlacReader.Read(ms.ToArray());
        for (var i = 0; i < s.Length; i++)
        {
            ((int)Math.Round(back.Interleaved[i] * 32767.0)).Should().Be(SampleConvert.ToInt(s[i], 16));
        }

        ms.Length.Should().BeLessThan(9000 * 4); // kleiner als unkomprimiert
    }

    [Fact]
    public void Flac_detects_corruption()
    {
        var ms = new MemoryStream();
        using (var enc = new FlacEncoder(ms, 48000, 16, leaveOpen: true))
        {
            enc.Write(TestSignal(5000));
        }

        var bytes = ms.ToArray();
        bytes[^40] ^= 0x10;
        var act = () => FlacReader.Read(bytes);
        act.Should().Throw<InvalidDataException>();
        var notFlac = () => FlacReader.Read(new byte[100]);
        notFlac.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Audio_clip_interpolates_and_is_silent_outside()
    {
        var clip = new AudioClip([0f, 0f, 1f, -1f, 0f, 0f, -1f, 1f], 4);
        clip.DurationSeconds.Should().Be(1);
        clip.Sample(0.25, out var x, out var y);
        x.Should().Be(1f);
        y.Should().Be(-1f);
        clip.Sample(0.125, out x, out _);
        x.Should().BeInRange(0.4f, 0.7f);
        clip.Sample(-0.1, out x, out y);
        (x, y).Should().Be((0f, 0f));
        clip.Sample(5, out x, out _);
        x.Should().Be(0f);
        clip.Sample(double.NaN, out x, out _);
        x.Should().Be(0f);
    }
}
