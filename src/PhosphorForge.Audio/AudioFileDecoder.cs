using NAudio.Wave;
using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Audio;

/// <summary>
/// Dekodiert importierte Audiodateien: WAV und FLAC mit eigenen Decodern (überall), MP3/M4A/AAC/WMA
/// über Windows Media Foundation. Ergebnis immer Stereo float in Original-Samplerate.
/// </summary>
public static class AudioFileDecoder
{
    public static string FileFilter => L.T("Audiodateien (*.wav;*.flac;*.mp3;*.m4a)|*.wav;*.flac;*.mp3;*.m4a;*.aac;*.wma|Alle Dateien (*.*)|*.*");

    /// <summary>Größte importierbare Datei.</summary>
    public const long MaxFileBytes = 256L * 1024 * 1024;

    public static DecodedAudio Decode(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        DecodedAudio result;
        if (BuiltInAudioDecoder.CanDecode(fileName))
        {
            try
            {
                result = BuiltInAudioDecoder.Decode(data, fileName);
            }
            catch (InvalidDataException) when (OperatingSystem.IsWindows() && fileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                // Seltene WAV-Varianten (z. B. ADPCM) kann Media Foundation oft noch lesen.
                result = DecodeWithMediaFoundation(data, fileName);
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            result = DecodeWithMediaFoundation(data, fileName);
        }
        else
        {
            throw new InvalidDataException(L.F("„{0}“-Dateien können nur unter Windows gelesen werden.", Path.GetExtension(fileName)));
        }

        if (result.DurationSeconds > BuiltInAudioDecoder.MaxSeconds)
        {
            throw new InvalidDataException(L.F("Die Datei ist länger als {0:0} Minuten.", BuiltInAudioDecoder.MaxSeconds / 60));
        }

        if (result.Frames == 0)
        {
            throw new InvalidDataException(L.T("Die Datei enthält keine Audiodaten."));
        }

        return result;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static DecodedAudio DecodeWithMediaFoundation(byte[] data, string fileName)
    {
        // Media Foundation liest aus Dateien; die Bytes stammen evtl. aus einem Projekt, daher Zwischendatei.
        var temp = Path.Combine(Path.GetTempPath(), $"phosphorforge-import-{Guid.NewGuid():N}{Path.GetExtension(fileName)}");
        try
        {
            File.WriteAllBytes(temp, data);
            using var reader = new MediaFoundationReader(temp);
            var provider = reader.ToSampleProvider();
            var channels = provider.WaveFormat.Channels;
            var rate = provider.WaveFormat.SampleRate;
            var maxFrames = (long)(BuiltInAudioDecoder.MaxSeconds * rate);
            var output = new List<float>((int)Math.Min(reader.Length / Math.Max(1, reader.WaveFormat.BlockAlign) * 2, 1 << 26));
            var buffer = new float[channels * 4096];
            long frames = 0;
            int n;
            while ((n = provider.Read(buffer, 0, buffer.Length)) > 0 && frames < maxFrames)
            {
                for (var i = 0; i + channels <= n; i += channels)
                {
                    var l = buffer[i];
                    output.Add(l);
                    output.Add(channels > 1 ? buffer[i + 1] : l);
                    frames++;
                }
            }

            return new DecodedAudio([.. output], rate, channels, reader.WaveFormat.BitsPerSample);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException(L.F("Die Datei konnte nicht dekodiert werden ({0}).", ex.Message), ex);
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
