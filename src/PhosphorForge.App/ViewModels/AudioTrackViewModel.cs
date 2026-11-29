using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Audio;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>
/// Importierte Audiodatei (WAV/MP3/FLAC): läuft synchron zur Timeline und wird entweder angeschaut
/// (ersetzt das Signal) oder zum Signal gemischt. Die Originalbytes werden im Projekt gespeichert.
/// </summary>
public sealed partial class AudioTrackViewModel : ObservableObject
{
    private readonly SignalEngine _engine;
    private readonly IUserDialogs _dialogs;
    private readonly ILog _log;

    // Zuletzt entfernte Dateien: Undo-Schnappschüsse enthalten keine Bytes, nur den Dateinamen.
    private readonly Dictionary<string, byte[]> _recent = new(StringComparer.OrdinalIgnoreCase);
    private int _loadVersion;

    public AudioTrackViewModel(SignalEngine engine, IUserDialogs dialogs, ILog log)
    {
        _engine = engine;
        _dialogs = dialogs;
        _log = log;
        SendSettings();
    }

    /// <summary>Originalbytes der Datei (für das Projekt).</summary>
    public byte[]? Data { get; private set; }

    /// <summary>Dekodierte Datei (für den Export).</summary>
    public AudioClip? Clip { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile))]
    private string _fileName = string.Empty;

    [ObservableProperty]
    private string _info = L.T("Keine Audiodatei");

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _enabled = true;

    [ObservableProperty]
    private double _gain = 1;

    /// <summary>true = nur die Datei anschauen, false = zum Signal mischen.</summary>
    [ObservableProperty]
    private bool _replace = true;

    [ObservableProperty]
    private double _offsetSeconds;

    public bool HasFile => FileName.Length > 0;

    partial void OnEnabledChanged(bool value) => Send(EngineParam.TrackEnabled, value ? 1 : 0);

    partial void OnGainChanged(double value) => Send(EngineParam.TrackGain, value);

    partial void OnReplaceChanged(bool value) => Send(EngineParam.TrackReplace, value ? 1 : 0);

    partial void OnOffsetSecondsChanged(double value) => Send(EngineParam.TrackOffset, value);

    [RelayCommand]
    private async Task Import()
    {
        if (_dialogs.OpenFile(L.T("Audiodatei importieren"), AudioFileDecoder.FileFilter) is not { } path)
        {
            return;
        }

        byte[] bytes;
        try
        {
            if (new FileInfo(path).Length > AudioFileDecoder.MaxFileBytes)
            {
                _dialogs.Error(L.T("Die Datei ist größer als 256 MB."), L.T("Audiodatei importieren"));
                return;
            }

            bytes = await File.ReadAllBytesAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.Error(L.F("Die Datei konnte nicht gelesen werden:\n{0}", ex.Message), L.T("Audiodatei importieren"));
            return;
        }

        if (await LoadAsync(Path.GetFileName(path), bytes) is { } error)
        {
            _dialogs.Error(L.F("Die Datei konnte nicht geladen werden:\n{0}", error), L.T("Audiodatei importieren"));
        }
    }

    [RelayCommand]
    private void Remove()
    {
        if (Data is { } d && HasFile)
        {
            _recent[FileName] = d;
            while (_recent.Count > 3)
            {
                _recent.Remove(_recent.Keys.First());
            }
        }

        Clear();
    }

    /// <summary>Datei entfernen (ohne Merken).</summary>
    public void Clear()
    {
        _loadVersion++;
        Data = null;
        Clip = null;
        FileName = string.Empty;
        Info = L.T("Keine Audiodatei");
        IsLoading = false;
        _engine.SetAudioClip(null);
    }

    /// <summary>Einstellungen für das Projekt (null = keine Datei).</summary>
    public AudioTrackSettings? CaptureSettings() => HasFile
        ? new AudioTrackSettings { FileName = FileName, Enabled = Enabled, Gain = Gain, Replace = Replace, OffsetSeconds = OffsetSeconds }
        : null;

    /// <summary>
    /// Stand aus einem Projekt übernehmen. Ohne <paramref name="data"/> (Undo-Schnappschuss) bleibt die
    /// aktuelle Datei, bzw. eine kürzlich entfernte gleichen Namens wird zurückgeholt.
    /// </summary>
    public void Apply(AudioTrackSettings? settings, byte[]? data)
    {
        if (settings is null)
        {
            if (HasFile)
            {
                Remove();
            }

            return;
        }

        Enabled = settings.Enabled;
        Gain = settings.Gain;
        Replace = settings.Replace;
        OffsetSeconds = settings.OffsetSeconds;
        data ??= string.Equals(settings.FileName, FileName, StringComparison.OrdinalIgnoreCase) ? null : _recent.GetValueOrDefault(settings.FileName);
        if (data is not null)
        {
            // Name und Bytes sofort setzen, damit der Projektstand schon jetzt stimmt (kein falscher Undo-Schritt).
            FileName = settings.FileName;
            Data = data;
            _ = LoadAsync(settings.FileName, data).ContinueWith(
                t =>
                {
                    if (t.Result is { } error)
                    {
                        _dialogs.Error(L.F("Die Audiodatei „{0}“ im Projekt konnte nicht geladen werden:\n{1}", settings.FileName, error), L.T("Audiodatei"));
                    }
                },
                TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    /// <summary>Dekodiert im Hintergrund. Rückgabe: Fehlermeldung oder null.</summary>
    private async Task<string?> LoadAsync(string fileName, byte[] bytes)
    {
        var version = ++_loadVersion;
        var previousInfo = Info;
        IsLoading = true;
        Info = L.F("Lade „{0}“ …", fileName);
        try
        {
            var decoded = await Task.Run(() => AudioFileDecoder.Decode(bytes, fileName));
            if (version != _loadVersion)
            {
                return null; // inzwischen etwas anderes geladen
            }

            Data = bytes;
            Clip = new AudioClip(decoded.Interleaved, decoded.SampleRate);
            FileName = fileName;
            var channels = decoded.SourceChannels == 1 ? "Mono" : "Stereo";
            Info = $"{TimeSpan.FromSeconds(decoded.DurationSeconds):m\\:ss} · {decoded.SampleRate / 1000.0:0.#} kHz · {channels}";
            _engine.SetAudioClip(Clip);
            SendSettings();
            _log.Info("Audiodatei geladen: {File} ({Seconds:0.0} s, {Rate} Hz)", fileName, decoded.DurationSeconds, decoded.SampleRate);
            return null;
        }
        catch (InvalidDataException ex)
        {
            _log.Warn("Audiodatei {File} nicht lesbar: {Message}", fileName, ex.Message);
            if (version == _loadVersion)
            {
                Info = previousInfo;
            }

            return ex.Message;
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    private void SendSettings()
    {
        Send(EngineParam.TrackEnabled, Enabled ? 1 : 0);
        Send(EngineParam.TrackGain, Gain);
        Send(EngineParam.TrackReplace, Replace ? 1 : 0);
        Send(EngineParam.TrackOffset, OffsetSeconds);
    }

    private void Send(EngineParam p, double v) => _engine.Commands.TryEnqueue(EngineCommand.Set(p, v));
}
