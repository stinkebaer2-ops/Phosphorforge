using System.Runtime.Versioning;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Audio;

/// <summary>
/// WASAPI-Ausgabe (Shared oder Exclusive) für die <see cref="SignalEngine"/>.
/// Robust gegen Gerätewechsel: Fällt das Gerät weg oder ändert sich das Standardgerät,
/// wird die Ausgabe automatisch neu gestartet, ohne dass die App abstürzt.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WasapiOutputService : IAudioOutputService
{
    private static readonly TimeSpan RestartDelay = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private readonly SignalEngine _engine;
    private readonly ILog _log;
    private readonly object _gate = new();
    private readonly MMDeviceEnumerator _enumerator;
    private readonly NotificationClient _notifications;
    private readonly Timer _restartTimer;

    private WasapiOut? _output;
    private MMDevice? _device;
    private AudioOutputSettings? _wanted;
    private int _generation;
    private bool _disposed;

    public WasapiOutputService(SignalEngine engine, ILog log)
    {
        _engine = engine;
        _log = log;
        _enumerator = new MMDeviceEnumerator();
        _notifications = new NotificationClient(this);
        _enumerator.RegisterEndpointNotificationCallback(_notifications);
        _restartTimer = new Timer(_ => RestartFromTimer(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public AudioOutputStatus Status { get; private set; } = AudioOutputStatus.Stopped;

    public event EventHandler<AudioOutputStatus>? StatusChanged;

    public event EventHandler? DevicesChanged;

    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices()
    {
        var result = new List<AudioDeviceInfo>();
        try
        {
            string? defaultId = null;
            if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = def.ID;
            }

            foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (d)
                {
                    result.Add(new AudioDeviceInfo(d.ID, d.FriendlyName, d.ID == defaultId));
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Audio-Geräte konnten nicht aufgelistet werden");
        }

        return result;
    }

    public void Start(AudioOutputSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _wanted = settings;
            StartLocked();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _wanted = null;
            _restartTimer.Change(Timeout.Infinite, Timeout.Infinite);
            StopLocked();
            SetStatus(AudioOutputStatus.Stopped);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _wanted = null;
            _restartTimer.Dispose();
            StopLocked();
            try
            {
                _enumerator.UnregisterEndpointNotificationCallback(_notifications);
            }
            catch (Exception ex)
            {
                _log.Warn("Geräte-Benachrichtigung konnte nicht abgemeldet werden: {Message}", ex.Message);
            }

            _enumerator.Dispose();
        }
    }

    private void StartLocked()
    {
        StopLocked();
        var settings = _wanted!;
        try
        {
            _device = ResolveDevice(settings.DeviceId);
            if (_device is null)
            {
                SetStatus(new AudioOutputStatus(false, null, 0, 0, settings.Exclusive, L.T("Kein Audio-Ausgabegerät gefunden.")));
                ScheduleRestart(RetryDelay);
                return;
            }

            // Shared: mit der Mixer-Samplerate des Geräts arbeiten, damit Windows nicht resampelt
            // (Resampling verschmiert das XY-Bild). Exclusive: gewünschte Rate.
            var rate = settings.Exclusive ? settings.SampleRate : _device.AudioClient.MixFormat.SampleRate;
            var latencyMs = Math.Max(3, (int)Math.Ceiling(settings.BufferSize * 1000.0 / rate));

            _engine.Prepare(rate);
            var provider = new EngineWaveProvider(_engine, rate);
            provider.RenderFailed += ex => _log.Error(ex, "Fehler in der Klang-Engine – Block durch Stille ersetzt");
            var shareMode = settings.Exclusive ? AudioClientShareMode.Exclusive : AudioClientShareMode.Shared;
            var output = new WasapiOut(_device, shareMode, useEventSync: true, latency: latencyMs);
            var generation = ++_generation;
            output.PlaybackStopped += (_, e) => OnPlaybackStopped(generation, e.Exception);
            output.Init(provider);
            output.Play();
            _output = output;

            _log.Info("Audio gestartet: {Device}, {Rate} Hz, {Latency} ms, {Mode}",
                _device.FriendlyName, rate, latencyMs, settings.Exclusive ? "Exclusive" : "Shared");
            SetStatus(new AudioOutputStatus(true, _device.FriendlyName, rate, latencyMs, settings.Exclusive, null));
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Audio-Start fehlgeschlagen");
            StopLocked();
            var message = settings.Exclusive
                ? L.F("Exklusiver Modus mit {0} Hz nicht möglich: {1}", settings.SampleRate, ex.Message)
                : L.F("Audio-Start fehlgeschlagen: {0}", ex.Message);
            SetStatus(new AudioOutputStatus(false, null, 0, 0, settings.Exclusive, message));
        }
    }

    private void StopLocked()
    {
        var output = _output;
        _output = null;
        _generation++; // PlaybackStopped des alten Geräts ignorieren
        if (output is not null)
        {
            try
            {
                output.Stop();
            }
            catch (Exception ex)
            {
                _log.Warn("Fehler beim Stoppen der Ausgabe: {Message}", ex.Message);
            }

            output.Dispose();
        }

        _device?.Dispose();
        _device = null;
    }

    private MMDevice? ResolveDevice(string? id)
    {
        if (id is not null)
        {
            try
            {
                var d = _enumerator.GetDevice(id);
                if (d.State == DeviceState.Active)
                {
                    return d;
                }

                d.Dispose();
            }
            catch (Exception ex)
            {
                _log.Warn("Gewähltes Gerät nicht verfügbar ({Message}), nutze Standardgerät", ex.Message);
            }
        }

        return _enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : null;
    }

    private void OnPlaybackStopped(int generation, Exception? error)
    {
        lock (_gate)
        {
            if (generation != _generation || _wanted is null || _disposed)
            {
                return; // gewollter Stopp oder bereits ersetzt
            }

            _log.Warn("Audio-Ausgabe unerwartet beendet: {Message}", error?.Message ?? "ohne Fehler");
            SetStatus(Status with { IsRunning = false, Error = L.T("Audio-Gerät getrennt. Neustart …") });
            ScheduleRestart(RestartDelay);
        }
    }

    private void ScheduleRestart(TimeSpan delay) => _restartTimer.Change(delay, Timeout.InfiniteTimeSpan);

    private void RestartFromTimer()
    {
        lock (_gate)
        {
            if (_wanted is null || _disposed)
            {
                return;
            }

            _log.Info("Audio-Ausgabe wird neu gestartet");
            StartLocked();
            if (!Status.IsRunning && Status.Error is not null)
            {
                ScheduleRestart(RetryDelay);
            }
        }
    }

    private void OnDevicesChanged(bool defaultChanged)
    {
        DevicesChanged?.Invoke(this, EventArgs.Empty);
        lock (_gate)
        {
            if (_wanted is null || _disposed)
            {
                return;
            }

            // Standardgerät folgt Wechseln; gewähltes Gerät wird bei Wiederkehr wieder genutzt.
            if ((defaultChanged && _wanted.DeviceId is null) || !Status.IsRunning)
            {
                ScheduleRestart(RestartDelay);
            }
        }
    }

    private void SetStatus(AudioOutputStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    /// <summary>Empfängt Geräte-Benachrichtigungen von Windows (auf einem COM-Thread).</summary>
    private sealed class NotificationClient(WasapiOutputService owner) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Post(false);

        public void OnDeviceAdded(string pwstrDeviceId) => Post(false);

        public void OnDeviceRemoved(string deviceId) => Post(false);

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia)
            {
                Post(true);
            }
        }

        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
        {
        }

        // Windows verbietet blockierende Arbeit im Benachrichtigungs-Callback, daher an den Threadpool abgeben.
        private void Post(bool defaultChanged) =>
            ThreadPool.QueueUserWorkItem(static s => s.Owner.OnDevicesChanged(s.DefaultChanged), (Owner: owner, DefaultChanged: defaultChanged), preferLocal: false);
    }
}
