using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Audio;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>Transport, Gerätewahl, Master-Sektion und Pegelanzeige.</summary>
public sealed partial class AudioViewModel : ObservableObject, IDisposable
{
    private static readonly AudioDeviceInfo DefaultDeviceEntry = new(string.Empty, L.T("Standardgerät (folgt Windows)"), true);

    private readonly SignalEngine _engine;
    private readonly IAudioOutputService _output;
    private readonly ScopeController _scope;
    private readonly DispatcherTimer _meterTimer;
    private readonly DispatcherTimer _masterTimer;
    private int _lastRate;
    private readonly List<PhosphorForge.Core.Effects.EffectDefinition> _masterEffectModel = [];

    public AudioViewModel(SignalEngine engine, IAudioOutputService output, ScopeController scope)
    {
        _engine = engine;
        _output = output;
        _scope = scope;

        _selectedDevice = DefaultDeviceEntry;
        RefreshDevices();

        _output.StatusChanged += (_, s) => Application.Current?.Dispatcher.BeginInvoke(() => ApplyStatus(s));
        _output.DevicesChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(RefreshDevices);

        _meterTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => UpdateMeters(), Dispatcher.CurrentDispatcher);
        _meterTimer.Start();

        // Master-Effekte: Änderungen kurz entprellen, dann neue Kette bauen (Zustände werden übernommen).
        _masterTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Normal, (_, _) => RebuildMasterEffects(), Dispatcher.CurrentDispatcher);
        _masterTimer.Stop();
        MasterEffects = new EffectChainViewModel(_masterEffectModel, master: true, () => _masterTimer.Start());

        // Startzustand der Engine an die Regler angleichen.
        _engine.SetImmediate(EngineParam.Frequency, _frequency);
        _engine.SetImmediate(EngineParam.ShapeSize, _shapeSize);
        _engine.SetImmediate(EngineParam.MasterVolume, _volume);
    }

    public ObservableCollection<AudioDeviceInfo> Devices { get; } = [];

    /// <summary>Effektkette auf dem Gesamtsignal (nach dem Mischen der Stimmen).</summary>
    public EffectChainViewModel MasterEffects { get; }

    /// <summary>Master-Effekte als Modell (für Speichern in M11).</summary>
    public IReadOnlyList<PhosphorForge.Core.Effects.EffectDefinition> MasterEffectModel => _masterEffectModel;

    public IReadOnlyList<int> SampleRates => AudioFormat.SupportedSampleRates;

    public IReadOnlyList<int> BufferSizes => AudioFormat.SupportedBufferSizes;

    [ObservableProperty]
    private AudioDeviceInfo _selectedDevice;

    [ObservableProperty]
    private bool _exclusive;

    [ObservableProperty]
    private int _sampleRate = AudioFormat.Default.SampleRate;

    [ObservableProperty]
    private int _bufferSize = AudioFormat.Default.BufferSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayButtonText))]
    private bool _isRunning;

    [ObservableProperty]
    private string _statusText = L.T("Audio gestoppt");

    [ObservableProperty]
    private double _frequency = 110;

    [ObservableProperty]
    private double _shapeSize = 0.8;

    [ObservableProperty]
    private double _volume = 0.5;

    [ObservableProperty]
    private bool _swapXY;

    [ObservableProperty]
    private bool _invertX;

    [ObservableProperty]
    private bool _invertY;

    [ObservableProperty]
    private bool _dcBlocker = true;

    [ObservableProperty]
    private bool _limiter = true;

    [ObservableProperty]
    private bool _monoCheck;

    [ObservableProperty]
    private double _peakLeft;

    [ObservableProperty]
    private double _peakRight;

    [ObservableProperty]
    private string _cpuText = "CPU –";

    public string PlayButtonText => IsRunning ? L.T("■ Audio aus") : L.T("▶ Audio an");

    /// <summary>Frequenz-Regler arbeitet logarithmisch (Oktaven), damit tiefe Töne fein einstellbar sind.</summary>
    public double FrequencyOctave
    {
        get => Math.Log2(Frequency);
        set => Frequency = Math.Round(Math.Pow(2, value), 2);
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsRunning || _output.Status.Error is not null)
        {
            _output.Stop();
            _scope.Clear();
        }
        else
        {
            StartOutput();
        }
    }

    [RelayCommand]
    private void RefreshDevices()
    {
        var keepId = SelectedDevice?.Id;
        Devices.Clear();
        Devices.Add(DefaultDeviceEntry);
        foreach (var d in _output.GetOutputDevices())
        {
            Devices.Add(d);
        }

        SelectedDevice = Devices.FirstOrDefault(d => d.Id == keepId) ?? DefaultDeviceEntry;
    }

    public void Dispose()
    {
        _meterTimer.Stop();
        _output.Dispose();
    }

    partial void OnFrequencyChanged(double value)
    {
        Send(EngineParam.Frequency, value);
        OnPropertyChanged(nameof(FrequencyOctave));
    }

    partial void OnShapeSizeChanged(double value) => Send(EngineParam.ShapeSize, value);

    partial void OnVolumeChanged(double value) => Send(EngineParam.MasterVolume, value);

    partial void OnSwapXYChanged(bool value) => Send(EngineParam.SwapXY, value ? 1 : 0);

    partial void OnInvertXChanged(bool value) => Send(EngineParam.InvertX, value ? 1 : 0);

    partial void OnInvertYChanged(bool value) => Send(EngineParam.InvertY, value ? 1 : 0);

    partial void OnDcBlockerChanged(bool value) => Send(EngineParam.DcBlocker, value ? 1 : 0);

    partial void OnLimiterChanged(bool value) => Send(EngineParam.Limiter, value ? 1 : 0);

    partial void OnMonoCheckChanged(bool value) => Send(EngineParam.MonoCheck, value ? 1 : 0);

    // Geräteeinstellungen bei laufender Ausgabe sofort übernehmen.
    partial void OnSelectedDeviceChanged(AudioDeviceInfo value) => RestartIfRunning();

    partial void OnExclusiveChanged(bool value) => RestartIfRunning();

    partial void OnSampleRateChanged(int value) => RestartIfRunning();

    partial void OnBufferSizeChanged(int value) => RestartIfRunning();

    /// <summary>Startet die Ausgabe, falls sie steht (z. B. beim ersten Tastendruck). Nach einem Fehler nicht automatisch.</summary>
    public void EnsureRunning()
    {
        if (!_output.Status.IsRunning && _output.Status.Error is null)
        {
            StartOutput();
        }
    }

    private void RestartIfRunning()
    {
        if (IsRunning)
        {
            StartOutput();
        }
    }

    private void StartOutput()
    {
        var id = string.IsNullOrEmpty(SelectedDevice?.Id) ? null : SelectedDevice!.Id;
        _output.Start(new AudioOutputSettings(id, Exclusive, SampleRate, BufferSize));
    }

    private void Send(EngineParam param, double value)
    {
        // Queue voll ist praktisch ausgeschlossen (4096 Plätze, Audio leert alle paar ms);
        // falls doch, gewinnt die nächste Änderung.
        _engine.Commands.TryEnqueue(EngineCommand.Set(param, value));
    }

    private void RebuildMasterEffects()
    {
        _masterTimer.Stop();
        _engine.SetMasterEffects(PhosphorForge.Core.Effects.EffectChain.Create(_masterEffectModel, _engine.SampleRate, master: true));
    }

    private void ApplyStatus(AudioOutputStatus s)
    {
        var rateChanged = s.IsRunning && s.SampleRate != _lastRate;
        _lastRate = s.IsRunning ? s.SampleRate : _lastRate;
        IsRunning = s.IsRunning;
        if (rateChanged)
        {
            RebuildMasterEffects(); // Filter/Echo hängen von der Samplerate ab
        }

        StatusText = s switch
        {
            { Error: not null } => s.Error,
            { IsRunning: true } => $"{s.DeviceName} · {s.SampleRate / 1000.0:0.#} kHz · {s.LatencyMs:0} ms · {(s.Exclusive ? L.T("Exklusiv") : L.T("Geteilt"))}",
            _ => L.T("Audio gestoppt"),
        };
    }

    private void UpdateMeters()
    {
        var m = _engine.Meters;
        PeakLeft = m.PeakLeft;
        PeakRight = m.PeakRight;
        CpuText = IsRunning ? $"CPU {m.CpuLoad * 100:0}%" + (m.Overloads > 0 ? " · " + L.F("{0} Überlast", m.Overloads) : string.Empty) : "CPU –";
    }
}
