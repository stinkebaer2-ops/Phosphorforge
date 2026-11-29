using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Rendering.Video;

namespace PhosphorForge.App.ViewModels;

/// <summary>
/// Export-Dialog: Audio (WAV 16/24/32 float, FLAC 16/24) mit freier Samplerate oder Video (MP4 über ffmpeg).
/// Gerendert wird offline im Hintergrund aus einer Kopie des Projekts; die Live-Wiedergabe läuft weiter.
/// </summary>
public sealed partial class ExportViewModel : ObservableObject
{
    public const int MinSampleRate = 8000;
    public const int MaxSampleRate = 384000;
    public const int VideoSampleRate = 48000;

    private readonly ProjectViewModel _project;
    private readonly AudioTrackViewModel _track;
    private readonly SettingsService _settings;
    private readonly IUserDialogs _dialogs;
    private readonly ILog _log;
    private CancellationTokenSource? _cancel;

    public ExportViewModel(ProjectViewModel project, AudioTrackViewModel track, SettingsService settings, IUserDialogs dialogs, ILog log)
    {
        _project = project;
        _track = track;
        _settings = settings;
        _dialogs = dialogs;
        _log = log;
        _ffmpegPath = settings.Current.FfmpegPath;
        UpdateFfmpegStatus();
    }

    public IReadOnlyList<string> AudioFormats { get; } = ["WAV", "FLAC"];

    public IReadOnlyList<string> SampleFormats { get; } = ["16 Bit", "24 Bit", "32 Bit float"];

    public IReadOnlyList<int> SampleRates => AudioExport.SampleRates;

    public IReadOnlyList<string> Resolutions { get; } = [.. VideoExporter.Resolutions.Select(r => r.Name)];

    public IReadOnlyList<int> FrameRates { get; } = [30, 60];

    /// <summary>0 = Audio, 1 = Video.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVideo))]
    private int _modeIndex;

    public bool IsVideo => ModeIndex == 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormatHint))]
    private int _audioFormatIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormatHint))]
    private int _sampleFormatIndex = 1;

    /// <summary>Samplerate als Text: Liste oder frei eingegeben.</summary>
    [ObservableProperty]
    private string _sampleRateText = "48000";

    [ObservableProperty]
    private double _seconds = 10;

    [ObservableProperty]
    private int _resolutionIndex;

    [ObservableProperty]
    private int _fps = 60;

    [ObservableProperty]
    private string _ffmpegPath;

    [ObservableProperty]
    private string _ffmpegStatus = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand), nameof(CancelCommand))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _statusText = string.Empty;

    public string FormatHint => AudioFormatIndex == 1 && SampleFormatIndex == 2
        ? "FLAC kennt kein Float – es wird mit 24 Bit gespeichert."
        : string.Empty;

    /// <summary>Wird beim Öffnen des Dialogs aufgerufen: Länge aus Timeline bzw. Audiodatei vorschlagen.</summary>
    public void Prepare()
    {
        if (!IsBusy)
        {
            Seconds = Math.Round(ProjectRenderer.DefaultDurationSeconds(_project.CaptureCopy(), _track.Clip), 2);
            Progress = 0;
            StatusText = string.Empty;
            UpdateFfmpegStatus();
        }
    }

    partial void OnFfmpegPathChanged(string value)
    {
        _settings.Current.FfmpegPath = value.Trim();
        _settings.Save();
        UpdateFfmpegStatus();
    }

    private void UpdateFfmpegStatus() =>
        FfmpegStatus = FfmpegLocator.Find(FfmpegPath) is { } found
            ? $"ffmpeg gefunden: {found}"
            : "ffmpeg nicht gefunden. Für den Video-Export ffmpeg herunterladen (z. B. von ffmpeg.org) und hier den Pfad zu ffmpeg.exe angeben oder es in den PATH legen.";

    [RelayCommand]
    private void BrowseFfmpeg()
    {
        if (_dialogs.OpenFile("ffmpeg.exe auswählen", "ffmpeg (ffmpeg.exe)|ffmpeg.exe|Programme (*.exe)|*.exe") is { } path)
        {
            FfmpegPath = path;
        }
    }

    /// <summary>Prüft die Eingaben. Rückgabe: Fehlermeldung oder null.</summary>
    public string? Validate(out int sampleRate)
    {
        sampleRate = VideoSampleRate;
        if (!(Seconds > 0) || Seconds > 6 * 3600 || (IsVideo && Seconds > 3 * 3600))
        {
            return IsVideo ? "Die Länge muss zwischen 0 und 3 Stunden liegen." : "Die Länge muss zwischen 0 und 6 Stunden liegen.";
        }

        if (!IsVideo
            && (!int.TryParse(SampleRateText.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out sampleRate)
                || sampleRate is < MinSampleRate or > MaxSampleRate))
        {
            return $"Die Samplerate muss eine ganze Zahl zwischen {MinSampleRate} und {MaxSampleRate} Hz sein.";
        }

        return null;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task Export()
    {
        if (Validate(out var rate) is { } problem)
        {
            _dialogs.Error(problem, "Exportieren");
            return;
        }

        string? ffmpeg = null;
        if (IsVideo && (ffmpeg = FfmpegLocator.Find(FfmpegPath)) is null)
        {
            _dialogs.Error(
                "Für den Video-Export wird ffmpeg benötigt, es wurde aber nicht gefunden.\n\n"
                + "1. ffmpeg für Windows herunterladen (z. B. über ffmpeg.org → Download → Windows builds).\n"
                + "2. Das Archiv entpacken.\n"
                + "3. Hier im Export-Dialog über „Durchsuchen…“ die Datei bin\\ffmpeg.exe auswählen.\n\n"
                + "Alternativ ffmpeg.exe neben PhosphorForge.exe legen oder in den PATH aufnehmen.",
                "ffmpeg fehlt");
            return;
        }

        var ext = IsVideo ? "mp4" : AudioFormatIndex == 1 ? "flac" : "wav";
        var filter = IsVideo ? "MP4-Video (*.mp4)|*.mp4" : AudioFormatIndex == 1 ? "FLAC-Datei (*.flac)|*.flac" : "WAV-Datei (*.wav)|*.wav";
        if (_dialogs.SaveFile("Exportieren", filter, $"{_project.Name}.{ext}") is not { } path)
        {
            return;
        }

        var doc = _project.CaptureCopy();
        var clip = _track.Clip;
        var seconds = Seconds;
        var sampleFormat = SampleFormatIndex switch { 0 => SampleFormat.Pcm16, 2 => SampleFormat.Float32, _ => SampleFormat.Pcm24 };
        var audioFormat = AudioFormatIndex == 1 ? AudioExportFormat.Flac : AudioExportFormat.Wav;
        var resolution = VideoExporter.Resolutions[Math.Clamp(ResolutionIndex, 0, VideoExporter.Resolutions.Count - 1)];
        var fps = Fps;
        var isVideo = IsVideo;

        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        var progress = new Progress<double>(p => Progress = p);
        IsBusy = true;
        Progress = 0;
        StatusText = isVideo ? "Video wird gerendert …" : "Audio wird gerendert …";
        var started = DateTime.UtcNow;
        try
        {
            await Task.Run(
                () =>
                {
                    if (isVideo)
                    {
                        var look = LookMapper.ToSettings(doc.Look);
                        var options = new VideoExportOptions(resolution.Width, resolution.Height, fps, rate, seconds, ffmpeg!);
                        VideoExporter.Export(doc, clip, look, path, options, progress, token);
                    }
                    else
                    {
                        AudioExport.Export(doc, clip, path, new AudioExportOptions(audioFormat, sampleFormat, rate, seconds), progress, token);
                    }
                },
                token);

            var took = DateTime.UtcNow - started;
            Progress = 1;
            StatusText = $"Fertig: {Path.GetFileName(path)} ({took.TotalSeconds:0.0} s)";
            _log.Info("Export fertig: {Path} ({Seconds:0.0} s Material in {Took:0.0} s)", path, seconds, took.TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            Progress = 0;
            StatusText = "Export abgebrochen.";
            _log.Info("Export abgebrochen: {Path}", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException or InvalidDataException)
        {
            Progress = 0;
            StatusText = "Export fehlgeschlagen.";
            _log.Warn("Export fehlgeschlagen ({Path}): {Message}", path, ex.Message);
            _dialogs.Error($"Der Export ist fehlgeschlagen:\n{ex.Message}", "Exportieren");
        }
        finally
        {
            IsBusy = false;
            _cancel.Dispose();
            _cancel = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel() => _cancel?.Cancel();

    /// <summary>Beim Schließen des Programms: laufenden Export abbrechen.</summary>
    public void CancelRunning() => _cancel?.Cancel();
}
