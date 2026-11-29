using System.Security.Cryptography;

namespace PhosphorForge.Core.AudioFiles;

/// <summary>
/// Verlustfreier FLAC-Encoder (16 oder 24 Bit, Stereo). Feste Blockgröße 4096, Prädiktoren fester
/// Ordnung 0–4 mit Rice-Kodierung in Partitionen, Stereo-Dekorrelation (links/rechts, links/Seite,
/// rechts/Seite, Mitte/Seite – je Block die kleinste). STREAMINFO samt MD5 wird beim Beenden
/// nachgetragen, der Stream muss also positionierbar sein.
/// </summary>
public sealed class FlacEncoder : IDisposable
{
    public const int BlockSize = 4096;
    private const int MaxPartitionOrder = 8;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly long _streamInfoPos;
    private readonly int _bits;
    private readonly int[][] _block = [new int[BlockSize], new int[BlockSize]];
    private readonly int[] _mid = new int[BlockSize];
    private readonly int[] _side = new int[BlockSize];
    private readonly long[] _residual = new long[BlockSize];
    private readonly IncrementalHash _md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
    private readonly byte[] _md5Buffer = new byte[BlockSize * 2 * 3];
    private readonly BitWriter _w = new();
    private int _fill;
    private long _frameNumber;
    private long _totalFrames;
    private int _minFrameBytes = int.MaxValue;
    private int _maxFrameBytes;
    private bool _finished;

    public FlacEncoder(Stream stream, int sampleRate, int bitsPerSample, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek || !stream.CanWrite)
        {
            throw new ArgumentException("Der Stream muss beschreibbar und positionierbar sein.", nameof(stream));
        }

        if (bitsPerSample is not (16 or 24))
        {
            throw new ArgumentOutOfRangeException(nameof(bitsPerSample), "FLAC-Export unterstützt 16 und 24 Bit.");
        }

        if (sampleRate is < 1 or > 655350)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        _stream = stream;
        _leaveOpen = leaveOpen;
        SampleRate = sampleRate;
        _bits = bitsPerSample;
        _stream.Write("fLaC"u8);
        _streamInfoPos = _stream.Position;
        WriteStreamInfo(); // Platzhalter
    }

    public int SampleRate { get; }

    public int BitsPerSample => _bits;

    public long FramesWritten => _totalFrames + _fill;

    /// <summary>Stereo-Samples (interleaved, −1..1) anhängen.</summary>
    public void Write(ReadOnlySpan<float> interleaved)
    {
        ObjectDisposedException.ThrowIf(_finished, this);
        for (var i = 0; i + 1 < interleaved.Length; i += 2)
        {
            _block[0][_fill] = SampleConvert.ToInt(interleaved[i], _bits);
            _block[1][_fill] = SampleConvert.ToInt(interleaved[i + 1], _bits);
            if (++_fill == BlockSize)
            {
                EncodeBlock();
            }
        }
    }

    public void Dispose()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        if (_fill > 0)
        {
            EncodeBlock();
        }

        var end = _stream.Position;
        _stream.Position = _streamInfoPos;
        WriteStreamInfo();
        _stream.Position = end;
        _stream.Flush();
        _md5.Dispose();
        if (!_leaveOpen)
        {
            _stream.Dispose();
        }
    }

    private void WriteStreamInfo()
    {
        var w = new BitWriter();
        w.Write(0x80 | 0, 8);        // letzter Metadatenblock, Typ STREAMINFO
        w.Write(34, 24);
        w.Write(BlockSize, 16);       // min. Blockgröße (der letzte Block darf kleiner sein)
        w.Write(BlockSize, 16);
        w.Write(_finished && _minFrameBytes != int.MaxValue ? _minFrameBytes : 0, 24);
        w.Write(_finished ? _maxFrameBytes : 0, 24);
        w.Write(SampleRate, 20);
        w.Write(2 - 1, 3);
        w.Write(_bits - 1, 5);
        w.Write((ulong)_totalFrames >> 32, 4);
        w.Write((uint)_totalFrames, 32);
        var md5 = _finished ? _md5.GetHashAndReset() : new byte[16];
        foreach (var b in md5)
        {
            w.Write(b, 8);
        }

        _stream.Write(w.ToArray());
    }

    private void EncodeBlock()
    {
        var n = _fill;
        var l = _block[0];
        var r = _block[1];
        UpdateMd5(n);

        // Seiten- und Mittelkanal (Seite braucht ein Bit mehr).
        for (var i = 0; i < n; i++)
        {
            _side[i] = l[i] - r[i];
            _mid[i] = (l[i] + r[i]) >> 1;
        }

        var costL = EstimateChannel(l, n, _bits);
        var costR = EstimateChannel(r, n, _bits);
        var costS = EstimateChannel(_side, n, _bits + 1);
        var costM = EstimateChannel(_mid, n, _bits);
        var options = new (long Cost, int Assignment)[]
        {
            (costL + costR, 1),
            (costL + costS, 8),
            (costR + costS, 9),
            (costM + costS, 10),
        };
        var best = options.MinBy(o => o.Cost).Assignment;

        var w = _w;
        w.Reset();
        w.Write(0x3FFE, 14);
        w.Write(0, 1);                // reserviert
        w.Write(0, 1);                // feste Blockgröße
        w.Write(7, 4);                // Blockgröße: 16 Bit (n − 1) am Ende des Kopfs
        w.Write(0, 4);                // Samplerate aus STREAMINFO
        w.Write(best, 4);
        w.Write(0, 3);                // Bittiefe aus STREAMINFO
        w.Write(0, 1);
        WriteUtf8(w, _frameNumber);
        w.Write(n - 1, 16);
        w.Write(Crc.Crc8(w.Bytes, w.ByteCount), 8);

        switch (best)
        {
            case 1:
                WriteSubframe(w, l, n, _bits);
                WriteSubframe(w, r, n, _bits);
                break;
            case 8:
                WriteSubframe(w, l, n, _bits);
                WriteSubframe(w, _side, n, _bits + 1);
                break;
            case 9:
                WriteSubframe(w, _side, n, _bits + 1);
                WriteSubframe(w, r, n, _bits);
                break;
            default:
                WriteSubframe(w, _mid, n, _bits);
                WriteSubframe(w, _side, n, _bits + 1);
                break;
        }

        w.AlignToByte();
        w.Write(Crc.Crc16(w.Bytes, w.ByteCount), 16);
        _stream.Write(w.Bytes, 0, w.ByteCount);
        _minFrameBytes = Math.Min(_minFrameBytes, w.ByteCount);
        _maxFrameBytes = Math.Max(_maxFrameBytes, w.ByteCount);
        _frameNumber++;
        _totalFrames += n;
        _fill = 0;
    }

    private void UpdateMd5(int n)
    {
        // MD5 über die unkodierten Samples: little-endian, vorzeichenbehaftet, Bytes pro Sample = Bittiefe/8.
        var bytes = _bits / 8;
        var o = 0;
        for (var i = 0; i < n; i++)
        {
            for (var c = 0; c < 2; c++)
            {
                var v = _block[c][i];
                _md5Buffer[o++] = (byte)v;
                _md5Buffer[o++] = (byte)(v >> 8);
                if (bytes == 3)
                {
                    _md5Buffer[o++] = (byte)(v >> 16);
                }
            }
        }

        _md5.AppendData(_md5Buffer, 0, o);
    }

    // ---------- Subframes ----------
    private long EstimateChannel(int[] x, int n, int bits)
    {
        if (IsConstant(x, n))
        {
            return bits;
        }

        var best = (long)n * bits; // wörtlich
        for (var order = 0; order <= Math.Min(4, n - 1); order++)
        {
            ComputeResidual(x, n, order);
            var (cost, _) = BestPartitioning(n, order);
            best = Math.Min(best, (order * (long)bits) + cost + 6);
        }

        return best;
    }

    private void WriteSubframe(BitWriter w, int[] x, int n, int bits)
    {
        if (IsConstant(x, n))
        {
            w.Write(0, 1);
            w.Write(0b000000, 6);
            w.Write(0, 1);
            w.WriteSigned(x[0], bits);
            return;
        }

        var bestOrder = -1;
        var bestCost = (long)n * bits;
        var bestPartition = 0;
        for (var order = 0; order <= Math.Min(4, n - 1); order++)
        {
            ComputeResidual(x, n, order);
            var (cost, partitionOrder) = BestPartitioning(n, order);
            var total = (order * (long)bits) + cost + 6;
            if (total < bestCost)
            {
                bestCost = total;
                bestOrder = order;
                bestPartition = partitionOrder;
            }
        }

        if (bestOrder < 0)
        {
            w.Write(0, 1);
            w.Write(0b000001, 6);
            w.Write(0, 1);
            for (var i = 0; i < n; i++)
            {
                w.WriteSigned(x[i], bits);
            }

            return;
        }

        ComputeResidual(x, n, bestOrder);
        w.Write(0, 1);
        w.Write(0b001000 | bestOrder, 6);
        w.Write(0, 1);
        for (var i = 0; i < bestOrder; i++)
        {
            w.WriteSigned(x[i], bits);
        }

        WriteResidual(w, n, bestOrder, bestPartition);
    }

    private static bool IsConstant(int[] x, int n)
    {
        for (var i = 1; i < n; i++)
        {
            if (x[i] != x[0])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Residuen der festen Prädiktoren (FLAC-Spezifikation) ab Index <paramref name="order"/>.</summary>
    private void ComputeResidual(int[] x, int n, int order)
    {
        var e = _residual;
        for (var i = order; i < n; i++)
        {
            e[i] = order switch
            {
                0 => x[i],
                1 => (long)x[i] - x[i - 1],
                2 => (long)x[i] - (2L * x[i - 1]) + x[i - 2],
                3 => (long)x[i] - (3L * x[i - 1]) + (3L * x[i - 2]) - x[i - 3],
                _ => (long)x[i] - (4L * x[i - 1]) + (6L * x[i - 2]) - (4L * x[i - 3]) + x[i - 4],
            };
        }
    }

    private static ulong Fold(long v) => (ulong)((v << 1) ^ (v >> 63));

    /// <summary>Beste Partitionsordnung für die aktuellen Residuen (geschätzte Bits).</summary>
    private (long Cost, int PartitionOrder) BestPartitioning(int n, int order)
    {
        var best = long.MaxValue;
        var bestOrder = 0;
        for (var p = 0; p <= MaxPartitionOrder; p++)
        {
            var parts = 1 << p;
            if (n % parts != 0 || (n >> p) <= order)
            {
                break;
            }

            long cost = 4 + 2; // Partitionsordnung + Kodiermethode
            for (var k = 0; k < parts; k++)
            {
                var (start, end) = PartitionRange(n, order, p, k);
                cost += 5 + RiceCost(start, end, out _);
            }

            if (cost < best)
            {
                best = cost;
                bestOrder = p;
            }
        }

        return (best, bestOrder);
    }

    private static (int Start, int End) PartitionRange(int n, int order, int partitionOrder, int k)
    {
        var size = n >> partitionOrder;
        var start = k == 0 ? order : k * size;
        return (start, (k + 1) * size);
    }

    /// <summary>Bits für die Partition mit dem besten Rice-Parameter (0–30; 15+ über 5-Bit-Kodierung).</summary>
    private long RiceCost(int start, int end, out int parameter)
    {
        var count = end - start;
        if (count <= 0)
        {
            parameter = 0;
            return 0;
        }

        ulong sum = 0;
        for (var i = start; i < end; i++)
        {
            sum += Fold(_residual[i]);
        }

        var mean = sum / (ulong)count;
        var guess = mean == 0 ? 0 : Math.Min(30, 63 - System.Numerics.BitOperations.LeadingZeroCount(mean));
        var bestBits = long.MaxValue;
        parameter = 0;
        for (var k = Math.Max(0, guess - 1); k <= Math.Min(30, guess + 1); k++)
        {
            long bits = (long)count * (k + 1);
            for (var i = start; i < end; i++)
            {
                bits += (long)(Fold(_residual[i]) >> k);
            }

            if (bits < bestBits)
            {
                bestBits = bits;
                parameter = k;
            }
        }

        return bestBits;
    }

    private void WriteResidual(BitWriter w, int n, int order, int partitionOrder)
    {
        // Kodiermethode 01 (5-Bit-Parameter) – erlaubt Parameter bis 30, nötig bei 24 Bit + Seitenkanal.
        w.Write(0b01, 2);
        w.Write(partitionOrder, 4);
        var parts = 1 << partitionOrder;
        for (var k = 0; k < parts; k++)
        {
            var (start, end) = PartitionRange(n, order, partitionOrder, k);
            RiceCost(start, end, out var param);
            w.Write(param, 5);
            for (var i = start; i < end; i++)
            {
                var u = Fold(_residual[i]);
                w.WriteUnary(u >> param);
                if (param > 0)
                {
                    w.Write(u & ((1UL << param) - 1), param);
                }
            }
        }
    }

    private static void WriteUtf8(BitWriter w, long value)
    {
        var v = (ulong)value;
        if (v < 0x80)
        {
            w.Write(v, 8);
            return;
        }

        var bytes = v < 0x800 ? 2 : v < 0x10000 ? 3 : v < 0x200000 ? 4 : v < 0x4000000 ? 5 : v < 0x80000000 ? 6 : 7;
        var shift = (bytes - 1) * 6;
        var lead = bytes == 7 ? 0xFEUL : (0xFF00UL >> bytes) & 0xFF;
        w.Write(lead | (v >> shift), 8);
        for (shift -= 6; shift >= 0; shift -= 6)
        {
            w.Write(0x80 | ((v >> shift) & 0x3F), 8);
        }
    }
}

/// <summary>Bitweises Schreiben, MSB zuerst (wie FLAC).</summary>
internal sealed class BitWriter
{
    private byte[] _bytes = new byte[1 << 16];
    private int _count;
    private ulong _acc;
    private int _accBits;

    /// <summary>Puffer; gültig sind die ersten <see cref="ByteCount"/> Bytes (nur volle Bytes).</summary>
    public byte[] Bytes => _bytes;

    public int ByteCount => _count;

    public void Reset()
    {
        _count = 0;
        _acc = 0;
        _accBits = 0;
    }

    public void Write(ulong value, int bits)
    {
        if (bits == 0)
        {
            return;
        }

        if (bits > 32)
        {
            Write(value >> 32, bits - 32);
            bits = 32;
        }

        value &= bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;
        _acc = (_acc << bits) | value;
        _accBits += bits;
        while (_accBits >= 8)
        {
            _accBits -= 8;
            Put((byte)(_acc >> _accBits));
        }

        _acc &= (1UL << _accBits) - 1;
    }

    public void Write(long value, int bits) => Write((ulong)value, bits);

    public void Write(int value, int bits) => Write((ulong)(uint)value, bits);

    public void WriteSigned(int value, int bits) => Write((ulong)(long)value, bits);

    public void WriteUnary(ulong zeros)
    {
        while (zeros >= 32)
        {
            Write(0UL, 32);
            zeros -= 32;
        }

        Write(1UL, (int)zeros + 1);
    }

    public void AlignToByte()
    {
        if (_accBits > 0)
        {
            Write(0UL, 8 - _accBits);
        }
    }

    public byte[] ToArray()
    {
        AlignToByte();
        return _bytes.AsSpan(0, _count).ToArray();
    }

    private void Put(byte b)
    {
        if (_count == _bytes.Length)
        {
            Array.Resize(ref _bytes, _bytes.Length * 2);
        }

        _bytes[_count++] = b;
    }
}

/// <summary>Prüfsummen von FLAC (CRC-8 Polynom 0x07, CRC-16 Polynom 0x8005).</summary>
public static class Crc
{
    private static readonly byte[] Table8 = BuildTable8();
    private static readonly ushort[] Table16 = BuildTable16();

    public static byte Crc8(byte[] data, int count)
    {
        byte crc = 0;
        for (var i = 0; i < count; i++)
        {
            crc = Table8[crc ^ data[i]];
        }

        return crc;
    }

    public static ushort Crc16(byte[] data, int count) => Crc16(data.AsSpan(0, count));

    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (var b in data)
        {
            crc = (ushort)((crc << 8) ^ Table16[(crc >> 8) ^ b]);
        }

        return crc;
    }

    public static byte Crc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        foreach (var b in data)
        {
            crc = Table8[crc ^ b];
        }

        return crc;
    }

    private static byte[] BuildTable8()
    {
        var t = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var c = (byte)i;
            for (var b = 0; b < 8; b++)
            {
                c = (byte)((c & 0x80) != 0 ? (c << 1) ^ 0x07 : c << 1);
            }

            t[i] = c;
        }

        return t;
    }

    private static ushort[] BuildTable16()
    {
        var t = new ushort[256];
        for (var i = 0; i < 256; i++)
        {
            var c = (ushort)(i << 8);
            for (var b = 0; b < 8; b++)
            {
                c = (ushort)((c & 0x8000) != 0 ? (c << 1) ^ 0x8005 : c << 1);
            }

            t[i] = c;
        }

        return t;
    }
}
