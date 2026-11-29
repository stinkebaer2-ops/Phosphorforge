using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Core.Localization;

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

    public string ButtonText => IsRecording ? L.T("■ Aufnahme") : L.T("● Aufnahme");

    [RelayCommand]
    private void Toggle()
    {
        if (IsRecording)
        {
            Stop();
            return;
        }

        var name = L.F("Aufnahme {0:yyyy-MM-dd HH-mm-ss}.wav", DateTime.Now);
        if (_dialogs.SaveFile(L.T("Aufnahme speichern unter"), L.T("WAV-Datei (*.wav)|*.wav"), name) is not { } path)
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
            _dialogs.Error(L.F("Die Aufnahme konnte nicht gestartet werden:\n{0}", ex.Message), L.T("Aufnahme"));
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
        StatusText = rec.Error is null ? L.F("Gespeichert: {0} ({1:m\\:ss})", file, rec.Elapsed) : L.T("Aufnahme abgebrochen");
        _log.Info("Aufnahme beendet: {Path}, {Seconds:0.0} s, {Dropped} verlorene Frames", rec.Path, rec.Elapsed.TotalSeconds, rec.DroppedFrames);
        if (rec.Error is { } error)
        {
            _dialogs.Error(L.F("Beim Schreiben der Aufnahme ist ein Fehler aufgetreten:\n{0}\n\nDer Teil bis dahin ist in „{1}“ gespeichert.", error, file), L.T("Aufnahme"));
        }
        else if (rec.DroppedFrames > 0)
        {
            _dialogs.Info(L.F("Die Festplatte kam nicht hinterher: {0} Samples fehlen in der Aufnahme.", rec.DroppedFrames), L.T("Aufnahme"));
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
            _dialogs.Info(L.T("Die Samplerate des Audiogeräts hat sich geändert – die Aufnahme wurde beendet."), L.T("Aufnahme"));
            return;
        }

        StatusText = $"● {rec.Elapsed:m\\:ss}";
    }
}
