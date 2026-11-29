using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Rendering;

namespace PhosphorForge.App.ViewModels;

/// <summary>Echtzeit-Aufnahme des Ausgangs (ohne Metronom) als WAV, 32 Bit float.</summary>
public sealed partial class RecordingViewModel : ObservableObject
{
    private readonly SignalEngine _engine;
    private readonly AudioViewModel _audio;
    private readonly IUserDialogs _dialogs;
    private readonly ILog _log;
    private readonly DispatcherTimer _timer;
    private LiveRecorder? _recorder;

    public RecordingViewModel(SignalEngine engine, AudioViewModel audio, IUserDialogs dialogs, ILog log)
    {
        _engine = engine;
        _audio = audio;
        _dialogs = dialogs;
        _log = log;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Update(), Dispatcher.CurrentDispatcher);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private bool _isRecording;

    [ObservableProperty]
    private string _statusText = string.Empty;

    public string ButtonText => IsRecording ? "■ Aufnahme" : "● Aufnahme";

    [RelayCommand]
    private void Toggle()
    {
        if (IsRecording)
        {
            Stop();
            return;
        }

        var name = $"Aufnahme {DateTime.Now:yyyy-MM-dd HH-mm-ss}.wav";
        if (_dialogs.SaveFile("Aufnahme speichern unter", "WAV-Datei (*.wav)|*.wav", name) is not { } path)
        {
            return;
        }

        _audio.EnsureRunning();
        try
        {
            _recorder = new LiveRecorder(_engine, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.Error($"Die Aufnahme konnte nicht gestartet werden:\n{ex.Message}", "Aufnahme");
            return;
        }

        IsRecording = true;
        StatusText = "● 0:00";
        _timer.Start();
        _log.Info("Aufnahme gestartet: {Path} ({Rate} Hz)", path, _recorder.SampleRate);
    }

    /// <summary>Aufnahme beenden (auch beim Schließen des Programms).</summary>
    public void Stop()
    {
        if (_recorder is not { } rec)
        {
            return;
        }

        _timer.Stop();
        rec.Stop();
        _recorder = null;
        IsRecording = false;
        var file = Path.GetFileName(rec.Path);
        StatusText = rec.Error is null ? $"Gespeichert: {file} ({rec.Elapsed:m\\:ss})" : "Aufnahme abgebrochen";
        _log.Info("Aufnahme beendet: {Path}, {Seconds:0.0} s, {Dropped} verlorene Frames", rec.Path, rec.Elapsed.TotalSeconds, rec.DroppedFrames);
        if (rec.Error is { } error)
        {
            _dialogs.Error($"Beim Schreiben der Aufnahme ist ein Fehler aufgetreten:\n{error}\n\nDer Teil bis dahin ist in „{file}“ gespeichert.", "Aufnahme");
        }
        else if (rec.DroppedFrames > 0)
        {
            _dialogs.Info($"Die Festplatte kam nicht hinterher: {rec.DroppedFrames} Samples fehlen in der Aufnahme.", "Aufnahme");
        }
    }

    private void Update()
    {
        if (_recorder is not { } rec)
        {
            return;
        }

        if (rec.Error is not null)
        {
            Stop();
            return;
        }

        if (_engine.SampleRate != rec.SampleRate)
        {
            Stop();
            _dialogs.Info("Die Samplerate des Audiogeräts hat sich geändert – die Aufnahme wurde beendet.", "Aufnahme");
            return;
        }

        StatusText = $"● {rec.Elapsed:m\\:ss}";
    }
}
