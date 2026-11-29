using System.Buffers.Binary;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.AudioFiles;

/// <summary>
/// FLAC-Decoder (vollständige Spezifikation: CONSTANT/VERBATIM/FIXED/LPC, Rice 4/5 Bit mit Escape,
/// Wasted Bits, Stereo-Dekorrelation, 4–32 Bit). Prüft die CRC-16 jedes Frames.
/// Liefert Stereo (Mono wird verdoppelt, ab 3 Kanälen die ersten beiden).
/// </summary>
public static class FlacReader
{
    public static DecodedAudio Read(byte[] data, long maxFrames = long.MaxValue)
    {
        if (data.Length < 42 || !data.AsSpan(0, 4).SequenceEqual("fLaC"u8))
        {
            throw new InvalidDataException(L.T("Keine FLAC-Datei (Kennung „fLaC“ fehlt)."));
        }

        var pos = 4;
        int rate = 0, channels = 0, bits = 0;
        long total = 0;
        var last = false;
        while (!last)
        {
            if (pos + 4 > data.Length)
            {
                throw new InvalidDataException(L.T("Die FLAC-Datei ist unvollständig (Metadaten)."));
            }

            last = (data[pos] & 0x80) != 0;
            var type = data[pos] & 0x7F;
            var length = (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
            pos += 4;
            if (pos + length > data.Length)
            {
                throw new InvalidDataException(L.T("Die FLAC-Datei ist unvollständig (Metadaten)."));
            }

            if (type == 0)
            {
                var r = new BitReader(data, pos);
                r.Read(16);
                r.Read(16);
                r.Read(24);
                r.Read(24);
                rate = (int)r.Read(20);
                channels = (int)r.Read(3) + 1;
                bits = (int)r.Read(5) + 1;
                total = (long)((r.Read(4) << 32) | r.Read(32));
            }

            pos += length;
        }

        if (rate == 0)
        {
            throw new InvalidDataException(L.T("In der FLAC-Datei fehlt STREAMINFO."));
        }

        var limit = Math.Min(maxFrames, total > 0 ? total : long.MaxValue);
        var output = new List<float>(total > 0 ? (int)Math.Min(Math.Min(total, limit) * 2, int.MaxValue / 2) : 1 << 16);
        var decoded = new int[8][];
        long frames = 0;
        while (pos < data.Length - 2 && frames < limit)
        {
            // Sync suchen (überspringt z. B. ID3-Müll am Ende).
            if (data[pos] != 0xFF || (data[pos + 1] & 0xFC) != 0xF8)
            {
                pos++;
                continue;
            }

            var frameStart = pos;
            var r = new BitReader(data, pos);
            r.Read(14);
            r.Read(1);
            r.Read(1); // Blockstrategie
            var bsCode = (int)r.Read(4);
            var srCode = (int)r.Read(4);
            var chCode = (int)r.Read(4);
            var ssCode = (int)r.Read(3);
            r.Read(1);
            ReadUtf8(ref r);
            var blockSize = bsCode switch
            {
                1 => 192,
                >= 2 and <= 5 => 576 << (bsCode - 2),
                6 => (int)r.Read(8) + 1,
                7 => (int)r.Read(16) + 1,
                >= 8 => 256 << (bsCode - 8),
                _ => throw new InvalidDataException(L.T("Ungültige Blockgröße in der FLAC-Datei.")),
            };
            if (srCode == 12)
            {
                r.Read(8);
            }
            else if (srCode is 13 or 14)
            {
                r.Read(16);
            }

            var frameBits = ssCode switch
            {
                0 => bits,
                1 => 8,
                2 => 12,
                4 => 16,
                5 => 20,
                6 => 24,
                7 => 32,
                _ => throw new InvalidDataException(L.T("Ungültige Bittiefe in der FLAC-Datei.")),
            };
            r.Read(8); // CRC-8 (die CRC-16 am Ende deckt den Kopf mit ab)
            var frameChannels = chCode < 8 ? chCode + 1 : 2;
            for (var c = 0; c < frameChannels; c++)
            {
                if (decoded[c] is null || decoded[c].Length < blockSize)
                {
                    decoded[c] = new int[Math.Max(blockSize, 4096)];
                }

                var sbits = frameBits + ((chCode == 8 && c == 1) || (chCode == 9 && c == 0) || (chCode == 10 && c == 1) ? 1 : 0);
                ReadSubframe(ref r, decoded[c], blockSize, sbits);
            }

            r.AlignToByte();
            var crcPos = r.BytePosition;
            if (crcPos + 2 > data.Length)
            {
                throw new InvalidDataException(L.T("Die FLAC-Datei ist unvollständig (Frame)."));
            }

            var crc = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(crcPos));
            if (Crc.Crc16(data.AsSpan(frameStart, crcPos - frameStart)) != crc)
            {
                throw new InvalidDataException(L.F("Die FLAC-Datei ist beschädigt (Prüfsumme falsch bei Sample {0}).", frames));
            }

            Decorrelate(decoded, blockSize, chCode);
            var scale = 1.0 / ((1L << (frameBits - 1)) - 1);
            var take = (int)Math.Min(blockSize, limit - frames);
            for (var i = 0; i < take; i++)
            {
                var a = (float)(decoded[0][i] * scale);
                output.Add(a);
                output.Add(frameChannels > 1 ? (float)(decoded[1][i] * scale) : a);
            }

            frames += take;
            pos = crcPos + 2;
        }

        return new DecodedAudio([.. output], rate, channels, bits);
    }

    private static void Decorrelate(int[][] d, int n, int chCode)
    {
        var a = d[0];
        var b = d[1];
        switch (chCode)
        {
            case 8: // links / Seite
                for (var i = 0; i < n; i++)
                {
                    b[i] = a[i] - b[i];
                }

                break;
            case 9: // Seite / rechts
                for (var i = 0; i < n; i++)
                {
                    a[i] += b[i];
                }

                break;
            case 10: // Mitte / Seite
                for (var i = 0; i < n; i++)
                {
                    var side = b[i];
                    var mid = (a[i] << 1) | (side & 1);
                    a[i] = (mid + side) >> 1;
                    b[i] = (mid - side) >> 1;
                }

                break;
        }
    }

    private static void ReadSubframe(ref BitReader r, int[] x, int n, int bits)
    {
        r.Read(1);
        var type = (int)r.Read(6);
        var wasted = 0;
        if (r.Read(1) == 1)
        {
            wasted = 1;
            while (r.Read(1) == 0)
            {
                wasted++;
            }

            bits -= wasted;
        }

        if (type == 0)
        {
            var v = r.ReadSigned(bits);
            Array.Fill(x, v, 0, n);
        }
        else if (type == 1)
        {
            for (var i = 0; i < n; i++)
            {
                x[i] = r.ReadSigned(bits);
            }
        }
        else if (type is >= 8 and <= 12)
        {
            var order = type & 7;
            for (var i = 0; i < order; i++)
            {
                x[i] = r.ReadSigned(bits);
            }

            ReadResidual(ref r, x, n, order);
            for (var i = order; i < n; i++)
            {
                long p = order switch
                {
                    0 => 0,
                    1 => x[i - 1],
                    2 => (2L * x[i - 1]) - x[i - 2],
                    3 => (3L * x[i - 1]) - (3L * x[i - 2]) + x[i - 3],
                    _ => (4L * x[i - 1]) - (6L * x[i - 2]) + (4L * x[i - 3]) - x[i - 4],
                };
                x[i] = (int)(x[i] + p);
            }
        }
        else if (type >= 32)
        {
            var order = (type & 31) + 1;
            for (var i = 0; i < order; i++)
            {
                x[i] = r.ReadSigned(bits);
            }

            var precision = (int)r.Read(4) + 1;
            if (precision == 16)
            {
                throw new InvalidDataException(L.T("Ungültige LPC-Genauigkeit in der FLAC-Datei."));
            }

            var shift = r.ReadSigned(5);
            Span<int> coefs = stackalloc int[32];
            for (var i = 0; i < order; i++)
            {
                coefs[i] = r.ReadSigned(precision);
            }

            ReadResidual(ref r, x, n, order);
            for (var i = order; i < n; i++)
            {
                long sum = 0;
                for (var j = 0; j < order; j++)
                {
                    sum += (long)coefs[j] * x[i - j - 1];
                }

                x[i] += (int)(shift >= 0 ? sum >> shift : sum << -shift);
            }
        }
        else
        {
            throw new InvalidDataException(L.F("Unbekannter Subframe-Typ {0} in der FLAC-Datei.", type));
        }

        if (wasted > 0)
        {
            for (var i = 0; i < n; i++)
            {
                x[i] <<= wasted;
            }
        }
    }

    private static void ReadResidual(ref BitReader r, int[] x, int n, int order)
    {
        var method = (int)r.Read(2);
        if (method > 1)
        {
            throw new InvalidDataException(L.T("Unbekannte Residuen-Kodierung in der FLAC-Datei."));
        }

        var paramBits = method == 0 ? 4 : 5;
        var escape = (1 << paramBits) - 1;
        var partitionOrder = (int)r.Read(4);
        var parts = 1 << partitionOrder;
        var size = n >> partitionOrder;
        var i = order;
        for (var k = 0; k < parts; k++)
        {
            var count = k == 0 ? size - order : size;
            if (count < 0 || i + count > n)
            {
                throw new InvalidDataException(L.T("Ungültige Partitionierung in der FLAC-Datei."));
            }

            var param = (int)r.Read(paramBits);
            if (param == escape)
            {
                var rawBits = (int)r.Read(5);
                for (var j = 0; j < count; j++)
                {
                    x[i++] = rawBits == 0 ? 0 : r.ReadSigned(rawBits);
                }
            }
            else
            {
                for (var j = 0; j < count; j++)
                {
                    var q = r.ReadUnary();
                    var u = (q << param) | (param > 0 ? r.Read(param) : 0);
                    x[i++] = (int)((long)(u >> 1) ^ -(long)(u & 1));
                }
            }
        }
    }

    private static void ReadUtf8(ref BitReader r)
    {
        var first = (int)r.Read(8);
        var extra = first switch
        {
            < 0x80 => 0,
            >= 0xC0 and < 0xE0 => 1,
            >= 0xE0 and < 0xF0 => 2,
            >= 0xF0 and < 0xF8 => 3,
            >= 0xF8 and < 0xFC => 4,
            >= 0xFC and < 0xFE => 5,
            0xFE => 6,
            _ => throw new InvalidDataException(L.T("Ungültige Frame-Nummer in der FLAC-Datei.")),
        };
        for (var i = 0; i < extra; i++)
        {
            r.Read(8);
        }
    }

    /// <summary>Bitweises Lesen, MSB zuerst.</summary>
    private struct BitReader(byte[] data, int bytePosition)
    {
        private readonly byte[] _data = data;
        private long _bit = (long)bytePosition * 8;

        public readonly int BytePosition => (int)(_bit >> 3);

        public ulong Read(int bits)
        {
            ulong v = 0;
            for (var i = 0; i < bits; i++)
            {
                var index = (int)(_bit >> 3);
                if (index >= _data.Length)
                {
                    throw new InvalidDataException(L.T("Die FLAC-Datei ist unvollständig."));
                }

                v = (v << 1) | (uint)((_data[index] >> (7 - (int)(_bit & 7))) & 1);
                _bit++;
            }

            return v;
        }

        public int ReadSigned(int bits)
        {
            if (bits == 0)
            {
                return 0;
            }

            var v = (long)Read(bits);
            return (int)((v << (64 - bits)) >> (64 - bits));
        }

        public ulong ReadUnary()
        {
            ulong zeros = 0;
            while (Read(1) == 0)
            {
                zeros++;
                if (zeros > 1UL << 24)
                {
                    throw new InvalidDataException(L.T("Die FLAC-Datei ist beschädigt (Rice-Kodierung)."));
                }
            }

            return zeros;
        }

        public void AlignToByte() => _bit = (_bit + 7) & ~7L;
    }
}
