using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Rendering;

/// <summary>Dateiformat beim Audio-Export.</summary>
public enum AudioExportFormat
{
    Wav,
    Flac,
}

/// <summary>Einstellungen für den Audio-Export.</summary>
public sealed record AudioExportOptions(AudioExportFormat Format, SampleFormat SampleFormat, int SampleRate, double Seconds)
{
    /// <summary>FLAC kennt kein Gleitkomma: dann 24 Bit.</summary>
    public int FlacBits => SampleFormat == SampleFormat.Pcm16 ? 16 : 24;
}

/// <summary>Offline-Export eines Projekts als WAV oder FLAC.</summary>
public static class AudioExport
{
    public static readonly IReadOnlyList<int> SampleRates = [44100, 48000, 88200, 96000, 176400, 192000];

    /// <summary>
    /// Rendert das Projekt und schreibt die Datei. Geschrieben wird in eine Zwischendatei, die erst am
    /// Ende umbenannt wird; bei Abbruch oder Fehler bleibt keine halbe Datei liegen.
    /// </summary>
    public static void Export(ProjectDocument doc, AudioClip? clip, string path, AudioExportOptions options, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!(options.Seconds > 0) || options.Seconds > 6 * 3600)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Die Länge muss zwischen 0 und 6 Stunden liegen.");
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var renderer = new ProjectRenderer(doc, options.SampleRate, clip);
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            {
                if (options.Format == AudioExportFormat.Flac)
                {
                    using var enc = new FlacEncoder(fs, options.SampleRate, options.FlacBits, leaveOpen: true);
                    renderer.RenderTo(options.Seconds, s => enc.Write(s), progress, cancel);
                }
                else
                {
                    using var wav = new WavWriter(fs, options.SampleRate, options.SampleFormat, leaveOpen: true);
                    renderer.RenderTo(options.Seconds, s => wav.Write(s), progress, cancel);
                }
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}

/// <summary>Dekodieren von Audiodateien, die ohne Betriebssystem-Hilfe gehen (WAV, FLAC).</summary>
public static class BuiltInAudioDecoder
{
    /// <summary>Höchstlänge importierter Dateien (Speicher: ~23 MB pro Minute bei 48 kHz).</summary>
    public const double MaxSeconds = 20 * 60;

    public static bool CanDecode(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() is ".wav" or ".wave" or ".flac";

    public static DecodedAudio Decode(byte[] data, string fileName)
    {
        // Höchstlänge über eine großzügige Rate begrenzen; genauer prüft der Aufrufer anhand der echten Rate.
        var maxFrames = (long)(MaxSeconds * 192000);
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".flac" => FlacReader.Read(data, maxFrames),
            ".wav" or ".wave" => WavReader.Read(data, maxFrames),
            _ => throw new InvalidDataException(L.F("„{0}“ kann ohne Systemdecoder nicht gelesen werden.", Path.GetExtension(fileName))),
        };
    }
}
