using System.Buffers.Binary;
using System.Text;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.AudioFiles;

/// <summary>Sampleformat beim Export.</summary>
public enum SampleFormat
{
    /// <summary>16 Bit Ganzzahl.</summary>
    Pcm16,

    /// <summary>24 Bit Ganzzahl.</summary>
    Pcm24,

    /// <summary>32 Bit Gleitkomma (verlustfrei gegenüber der Engine).</summary>
    Float32,
}

/// <summary>Umrechnung float ↔ Ganzzahl, überall gleich (bit-genau testbar).</summary>
public static class SampleConvert
{
    public static int BitsPerSample(SampleFormat f) => f switch
    {
        SampleFormat.Pcm16 => 16,
        SampleFormat.Pcm24 => 24,
        _ => 32,
    };

    /// <summary>float (−1..1) → vorzeichenbehaftete Ganzzahl mit <paramref name="bits"/> Bit, gerundet und begrenzt.</summary>
    public static int ToInt(float v, int bits)
    {
        var max = (1 << (bits - 1)) - 1;
        if (!float.IsFinite(v))
        {
            return 0;
        }

        var s = Math.Round(Math.Clamp(v, -1f, 1f) * (double)max, MidpointRounding.AwayFromZero);
        return (int)s;
    }

    public static float FromInt(int v, int bits) => v / (float)((1 << (bits - 1)) - 1);
}

/// <summary>
/// Schreibt eine WAV-Datei (Stereo oder Mono) blockweise. Die Längenfelder werden beim
/// <see cref="Dispose"/> nachgetragen – der Stream muss dafür positionierbar sein.
/// </summary>
public sealed class WavWriter : IDisposable
{
    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly long _start;
    private readonly int _bytesPerSample;
    private readonly byte[] _buffer = new byte[16384];
    private long _dataBytes;
    private bool _finished;

    public WavWriter(Stream stream, int sampleRate, SampleFormat format, int channels = 2, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek || !stream.CanWrite)
        {
            throw new ArgumentException("Der Stream muss beschreibbar und positionierbar sein.", nameof(stream));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        _stream = stream;
        _leaveOpen = leaveOpen;
        _start = stream.Position;
        SampleRate = sampleRate;
        Format = format;
        Channels = channels;
        _bytesPerSample = SampleConvert.BitsPerSample(format) / 8;
        WriteHeader(0);
    }

    public int SampleRate { get; }

    public SampleFormat Format { get; }

    public int Channels { get; }

    public long FramesWritten => _dataBytes / (_bytesPerSample * Channels);

    /// <summary>Interleaved-Samples anhängen (Länge = Vielfaches der Kanalzahl).</summary>
    public void Write(ReadOnlySpan<float> interleaved)
    {
        ObjectDisposedException.ThrowIf(_finished, this);
        var perChunk = _buffer.Length / _bytesPerSample;
        while (interleaved.Length > 0)
        {
            var n = Math.Min(perChunk, interleaved.Length);
            var o = 0;
            for (var i = 0; i < n; i++)
            {
                var v = interleaved[i];
                switch (Format)
                {
                    case SampleFormat.Pcm16:
                        BinaryPrimitives.WriteInt16LittleEndian(_buffer.AsSpan(o), (short)SampleConvert.ToInt(v, 16));
                        break;
                    case SampleFormat.Pcm24:
                        var s = SampleConvert.ToInt(v, 24);
                        _buffer[o] = (byte)s;
                        _buffer[o + 1] = (byte)(s >> 8);
                        _buffer[o + 2] = (byte)(s >> 16);
                        break;
                    default:
                        BinaryPrimitives.WriteSingleLittleEndian(_buffer.AsSpan(o), float.IsFinite(v) ? v : 0f);
                        break;
                }

                o += _bytesPerSample;
            }

            _stream.Write(_buffer, 0, o);
            _dataBytes += o;
            interleaved = interleaved[n..];
        }

        if (_dataBytes > uint.MaxValue - 100)
        {
            throw new IOException(L.T("Die WAV-Datei würde größer als 4 GB werden."));
        }
    }

    public void Dispose()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        if (_dataBytes % 2 == 1)
        {
            _stream.WriteByte(0); // Chunks sind auf gerade Längen ausgerichtet
        }

        var end = _stream.Position;
        _stream.Position = _start;
        WriteHeader(_dataBytes);
        _stream.Position = end;
        _stream.Flush();
        if (!_leaveOpen)
        {
            _stream.Dispose();
        }
    }

    private void WriteHeader(long dataBytes)
    {
        var isFloat = Format == SampleFormat.Float32;
        var fmtSize = isFloat ? 18 : 16;
        var factSize = isFloat ? 12 : 0;
        var header = new byte[12 + 8 + fmtSize + factSize + 8];
        var span = header.AsSpan();
        Encoding.ASCII.GetBytes("RIFF", span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(header.Length - 8 + dataBytes + (dataBytes % 2)));
        Encoding.ASCII.GetBytes("WAVE", span[8..]);
        Encoding.ASCII.GetBytes("fmt ", span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)fmtSize);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], (ushort)(isFloat ? 3 : 1));
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(SampleRate * Channels * _bytesPerSample));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(Channels * _bytesPerSample));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], (ushort)(_bytesPerSample * 8));
        var p = 36;
        if (isFloat)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(span[36..], 0); // cbSize
            Encoding.ASCII.GetBytes("fact", span[38..]);
            BinaryPrimitives.WriteUInt32LittleEndian(span[42..], 4);
            BinaryPrimitives.WriteUInt32LittleEndian(span[46..], (uint)(dataBytes / (Channels * _bytesPerSample)));
            p = 50;
        }

        Encoding.ASCII.GetBytes("data", span[p..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(p + 4)..], (uint)dataBytes);
        _stream.Write(header);
    }
}

/// <summary>Ergebnis des Dekodierens: Stereo interleaved (Mono wird verdoppelt) in Original-Samplerate.</summary>
public sealed record DecodedAudio(float[] Interleaved, int SampleRate, int SourceChannels, int SourceBits)
{
    public int Frames => Interleaved.Length / 2;

    public double DurationSeconds => (double)Frames / SampleRate;
}

/// <summary>Liest WAV-Dateien (PCM 8/16/24/32 Bit, Float 32/64, auch WAVE_FORMAT_EXTENSIBLE).</summary>
public static class WavReader
{
    public static DecodedAudio Read(byte[] data, long maxFrames = long.MaxValue)
    {
        var s = data.AsSpan();
        if (s.Length < 12 || !s[..4].SequenceEqual("RIFF"u8) || !s[8..12].SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException(L.T("Keine WAV-Datei (RIFF/WAVE fehlt)."));
        }

        int format = 0, channels = 0, rate = 0, bits = 0, blockAlign = 0;
        ReadOnlySpan<byte> pcm = default;
        var pos = 12;
        var haveFmt = false;
        var haveData = false;
        while (pos + 8 <= s.Length)
        {
            var id = s.Slice(pos, 4);
            var size = (long)BinaryPrimitives.ReadUInt32LittleEndian(s[(pos + 4)..]);
            var body = pos + 8;
            var avail = (int)Math.Min(size, s.Length - body);
            if (id.SequenceEqual("fmt "u8) && avail >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(s[body..]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(s[(body + 2)..]);
                rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[(body + 4)..]);
                blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(s[(body + 12)..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(s[(body + 14)..]);
                if (format == 0xFFFE && avail >= 26)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(s[(body + 24)..]); // Subformat-GUID beginnt mit dem Formatcode
                }

                haveFmt = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                pcm = s.Slice(body, avail);
                haveData = true;
            }

            pos = body + (int)Math.Min(size + (size % 2), int.MaxValue - body);
            if (haveFmt && haveData)
            {
                break;
            }
        }

        if (!haveFmt || !haveData)
        {
            throw new InvalidDataException(L.T("Die WAV-Datei ist unvollständig (fmt- oder data-Block fehlt)."));
        }

        if (channels < 1 || rate < 1 || blockAlign < 1)
        {
            throw new InvalidDataException(L.T("Die WAV-Datei hat ungültige Formatangaben."));
        }

        var isFloat = format == 3;
        if (!(format == 1 && bits is 8 or 16 or 24 or 32) && !(isFloat && bits is 32 or 64))
        {
            throw new InvalidDataException(L.F("Dieses WAV-Format wird nicht unterstützt (Format {0}, {1} Bit).", format, bits));
        }

        var bytesPer = bits / 8;
        var frames = Math.Min(pcm.Length / blockAlign, maxFrames);
        if (frames > int.MaxValue / 2)
        {
            throw new InvalidDataException(L.T("Die WAV-Datei ist zu lang."));
        }

        var result = new float[frames * 2];
        for (var f = 0; f < frames; f++)
        {
            var frame = pcm.Slice(f * blockAlign, blockAlign);
            var l = ReadSample(frame, 0, bytesPer, isFloat);
            var r = channels > 1 ? ReadSample(frame, bytesPer, bytesPer, isFloat) : l;
            result[2 * f] = l;
            result[(2 * f) + 1] = r;
        }

        return new DecodedAudio(result, rate, channels, bits);
    }

    private static float ReadSample(ReadOnlySpan<byte> frame, int offset, int bytes, bool isFloat)
    {
        var b = frame[offset..];
        if (isFloat)
        {
            var v = bytes == 4 ? BinaryPrimitives.ReadSingleLittleEndian(b) : (float)BinaryPrimitives.ReadDoubleLittleEndian(b);
            return float.IsFinite(v) ? v : 0f;
        }

        return bytes switch
        {
            1 => (b[0] - 128) / 127f,
            2 => SampleConvert.FromInt(BinaryPrimitives.ReadInt16LittleEndian(b), 16),
            3 => SampleConvert.FromInt((b[0] | (b[1] << 8) | (b[2] << 16)) << 8 >> 8, 24),
            _ => (float)(BinaryPrimitives.ReadInt32LittleEndian(b) / 2147483647.0),
        };
    }
}
