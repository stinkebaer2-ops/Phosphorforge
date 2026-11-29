using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Rendering.Phosphor;
using SkiaSharp;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Rendering.Video;

/// <summary>Einstellungen für den Video-Export.</summary>
public sealed record VideoExportOptions(int Width, int Height, int Fps, int SampleRate, double Seconds, string FfmpegPath)
{
    /// <summary>Qualität von H.264 (CRF, kleiner = besser; 18 ≈ visuell verlustfrei).</summary>
    public int Crf { get; init; } = 18;

    /// <summary>Bitrate der AAC-Tonspur in kbit/s.</summary>
    public int AudioKbps { get; init; } = 320;
}

/// <summary>Findet ffmpeg: eingestellter Pfad, neben dem Programm, im PATH.</summary>
public static class FfmpegLocator
{
    public static string ExecutableName => OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

    public static string? Find(string? configuredPath)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            candidates.Add(Directory.Exists(configuredPath) ? Path.Combine(configuredPath, ExecutableName) : configuredPath);
        }

        candidates.Add(Path.Combine(AppContext.BaseDirectory, ExecutableName));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "ffmpeg", "bin", ExecutableName));
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            candidates.Add(Path.Combine(dir.Trim('"'), ExecutableName));
        }

        return candidates.FirstOrDefault(File.Exists);
    }
}

/// <summary>
/// Rendert ein Projekt als MP4 (H.264 + AAC): erst den Ton offline, dann jedes Bild mit der
/// Phosphor-Simulation (genau die Samples dieses Bildes) und schickt die Bilder roh an ffmpeg.
/// </summary>
public static class VideoExporter
{
    public static readonly IReadOnlyList<(string Name, int Width, int Height)> Resolutions =
    [
        ("1080p (1920 × 1080)", 1920, 1080),
        (L.T("1080 × 1080 (quadratisch)"), 1080, 1080),
        ("1440p (2560 × 1440)", 2560, 1440),
        ("4K (3840 × 2160)", 3840, 2160),
        ("720p (1280 × 720)", 1280, 720),
    ];

    /// <summary>Anteil des Fortschritts für den Ton (der Rest sind die Bilder).</summary>
    private const double AudioShare = 0.15;

    public static void Export(
        ProjectDocument doc,
        AudioClip? clip,
        PhosphorSettings look,
        string path,
        VideoExportOptions options,
        IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Width is < 16 or > 7680 || options.Height is < 16 or > 4320 || options.Width % 2 != 0 || options.Height % 2 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Die Auflösung muss gerade sein und zwischen 16 und 7680 × 4320 liegen.");
        }

        if (options.Fps is < 1 or > 240 || !(options.Seconds > 0) || options.Seconds > 3 * 3600)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (!File.Exists(options.FfmpegPath))
        {
            throw new FileNotFoundException(L.T("ffmpeg wurde nicht gefunden."), options.FfmpegPath);
        }

        // 1) Ton offline rendern (im Speicher: wird für die Bilder gebraucht).
        var rate = options.SampleRate;
        var totalFrames = (long)Math.Round(options.Seconds * rate);
        if (totalFrames * 2 > int.MaxValue / 2)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Das Video ist zu lang.");
        }

        var audio = new float[totalFrames * 2];
        var renderer = new ProjectRenderer(doc, rate, clip);
        var offset = 0;
        renderer.RenderTo(
            options.Seconds,
            s =>
            {
                s.CopyTo(audio.AsSpan(offset));
                offset += s.Length;
            },
            new ScaledProgress(progress, 0, AudioShare),
            cancel);

        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var tempWav = Path.Combine(Path.GetTempPath(), $"phosphorforge-{Guid.NewGuid():N}.wav");
        var tempOut = Path.Combine(dir, $".{Path.GetFileNameWithoutExtension(path)}.{Guid.NewGuid():N}.tmp.mp4");
        try
        {
            using (var fs = File.Create(tempWav))
            using (var wav = new WavWriter(fs, rate, SampleFormat.Float32, leaveOpen: true))
            {
                wav.Write(audio);
            }

            EncodeVideo(audio, rate, look, tempWav, tempOut, options, progress, cancel);
            File.Move(tempOut, path, overwrite: true);
            progress?.Report(1);
        }
        finally
        {
            TryDelete(tempWav);
            TryDelete(tempOut);
        }
    }

    private static void EncodeVideo(float[] audio, int rate, PhosphorSettings look, string wavPath, string outPath, VideoExportOptions o, IProgress<double>? progress, CancellationToken cancel)
    {
        var psi = new ProcessStartInfo(o.FfmpegPath)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[]
        {
            "-hide_banner", "-loglevel", "error", "-y",
            "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{o.Width}x{o.Height}", "-r", o.Fps.ToString(CultureInfo.InvariantCulture), "-i", "-",
            "-i", wavPath,
            "-map", "0:v", "-map", "1:a",
            "-c:v", "libx264", "-preset", "medium", "-crf", o.Crf.ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", $"{o.AudioKbps}k",
            "-shortest", "-movflags", "+faststart",
            outPath,
        })
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi) ?? throw new IOException("ffmpeg konnte nicht gestartet werden.");
        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (errors)
                {
                    errors.AppendLine(e.Data);
                }
            }
        };
        process.OutputDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        var settings = Clone(look);
        settings.AutoQuality = false;
        settings.ResolutionScale = 1f;
        settings.MaxInternalPixels = o.Width * o.Height;
        using var phosphor = new PhosphorRenderer();
        CopyInto(settings, phosphor.Settings);
        using var bitmap = new SKBitmap(new SKImageInfo(o.Width, o.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        var samples = MemoryMarshal.Cast<float, ScopeSample>(audio.AsSpan());
        var frames = (int)Math.Ceiling(samples.Length * (double)o.Fps / rate);
        var stdin = process.StandardInput.BaseStream;
        try
        {
            for (var f = 0; f < frames; f++)
            {
                cancel.ThrowIfCancellationRequested();
                var a = (int)Math.Min(samples.Length, Math.Round(f * (double)rate / o.Fps));
                var b = (int)Math.Min(samples.Length, Math.Round((f + 1) * (double)rate / o.Fps));
                phosphor.RenderFrame(canvas, o.Width, o.Height, samples[a..b], rate, 1.0 / o.Fps);
                canvas.Flush();
                stdin.Write(bitmap.GetPixelSpan());
                progress?.Report(AudioShare + ((1 - AudioShare) * (f + 1) / frames * 0.98));
            }

            stdin.Close();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            TryKill(process);
            if (ex is OperationCanceledException)
            {
                throw;
            }

            throw new IOException(L.F("ffmpeg hat die Verbindung beendet:\n{0}", Tail(errors)), ex);
        }

        while (!process.WaitForExit(200))
        {
            if (cancel.IsCancellationRequested)
            {
                TryKill(process);
                cancel.ThrowIfCancellationRequested();
            }
        }

        process.WaitForExit();
        if (process.ExitCode != 0 || !File.Exists(outPath))
        {
            throw new IOException(L.F("ffmpeg ist mit Code {0} beendet worden:\n{1}", process.ExitCode, Tail(errors)));
        }
    }

    private static PhosphorSettings Clone(PhosphorSettings s)
    {
        var c = new PhosphorSettings();
        CopyInto(s, c);
        return c;
    }

    private static void CopyInto(PhosphorSettings from, PhosphorSettings to)
    {
        to.Look = from.Look;
        to.Intensity = from.Intensity;
        to.BeamWidth = from.BeamWidth;
        to.PersistenceMs = from.PersistenceMs;
        to.Glow = from.Glow;
        to.Zoom = from.Zoom;
        to.ShowGrid = from.ShowGrid;
        to.Crt = from.Crt;
        to.Curvature = from.Curvature;
        to.Noise = from.Noise;
        to.AutoQuality = from.AutoQuality;
        to.FrameBudgetMs = from.FrameBudgetMs;
        to.ResolutionScale = from.ResolutionScale;
        to.MaxInternalPixels = from.MaxInternalPixels;
    }

    private static string Tail(StringBuilder sb)
    {
        lock (sb)
        {
            var lines = sb.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return string.Join('\n', lines.TakeLast(8));
        }
    }

    private static void TryKill(Process p)
    {
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(2000);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class ScaledProgress(IProgress<double>? inner, double from, double share) : IProgress<double>
    {
        public void Report(double value) => inner?.Report(from + (share * value));
    }
}

/// <summary>Überträgt die Look-Einstellungen eines Projekts auf Phosphor-Einstellungen.</summary>
public static class LookMapper
{
    public static PhosphorLook Resolve(string lookId, string customColor) =>
        PhosphorLook.BuiltIn.FirstOrDefault(l => l.Id == lookId)
        ?? (lookId == "custom" && TryParseColor(customColor, out var r, out var g, out var b) ? PhosphorLook.Custom(r, g, b) : PhosphorLook.ClassicGreen);

    public static PhosphorSettings ToSettings(LookSettings look)
    {
        ArgumentNullException.ThrowIfNull(look);
        return new PhosphorSettings
        {
            Look = Resolve(look.LookId, look.CustomColor),
            Intensity = (float)look.Intensity,
            BeamWidth = (float)look.BeamWidth,
            Glow = (float)look.Glow,
            PersistenceMs = (float)look.PersistenceMs,
            Zoom = (float)look.Zoom,
            ShowGrid = look.ShowGrid,
            Crt = look.Crt,
            Curvature = (float)look.Curvature,
            Noise = (float)look.Noise,
        };
    }

    public static bool TryParseColor(string? text, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        var s = (text ?? string.Empty).Trim().TrimStart('#');
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return false;
        }

        r = (byte)(rgb >> 16);
        g = (byte)(rgb >> 8);
        b = (byte)rgb;
        return true;
    }
}
