using System.Diagnostics;
using PhosphorForge.Core.Engine;
using PhosphorForge.Rendering;
using PhosphorForge.Rendering.Phosphor;
using SkiaSharp;

namespace PhosphorForge.App.Services;

/// <summary>
/// UI-Seite des Scopes: holt pro Frame die neuen Samples aus der Engine und zeichnet sie entweder
/// mit der Phosphor-Simulation oder dem einfachen, schnellen Linien-Renderer.
/// Läuft ausschließlich auf dem UI-Thread.
/// </summary>
public sealed class ScopeController : IDisposable
{
    private const double MaxFrameSeconds = 0.1;
    private const double SimpleVisibleSeconds = 1.0 / 30.0;

    private readonly SignalEngine _engine;
    private readonly ScopeHistory _history = new(1 << 16);
    private readonly SimpleScopeRenderer _simple = new();
    private readonly PhosphorRenderer _phosphor = new();
    private ScopeSample[] _newSamples = new ScopeSample[8192];
    private ScopeSample[] _visible = new ScopeSample[4096];
    private long _lastTimestamp;

    public ScopeController(SignalEngine engine) => _engine = engine;

    public PhosphorSettings Settings => _phosphor.Settings;

    /// <summary>true = Phosphor-Simulation, false = einfacher Linien-Scope.</summary>
    public bool UsePhosphor { get; set; } = true;

    /// <summary>Gemessene Rechenzeit des letzten Phosphor-Frames (geglättet).</summary>
    public double FrameMilliseconds => _phosphor.FrameMilliseconds;

    /// <summary>Aktuelle interne Auflösung relativ zum Bildschirm.</summary>
    public float InternalScale => _phosphor.InternalScale;

    /// <summary>
    /// Rechnet eine Position auf der Scope-Fläche (gleiche Einheit wie width/height) in
    /// Signal-Koordinaten um: Mitte = 0, Rand des Rasters = ±1, Y nach oben.
    /// </summary>
    public System.Numerics.Vector2 ToSignal(double x, double y, double width, double height)
    {
        var size = Math.Min(width, height) * 0.46 * Settings.Zoom;
        if (size <= 0)
        {
            return System.Numerics.Vector2.Zero;
        }

        return new System.Numerics.Vector2((float)((x - (width * 0.5)) / size), (float)(((height * 0.5) - y) / size));
    }

    public void Render(SKCanvas canvas, int width, int height)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = _lastTimestamp == 0 ? 1.0 / 60.0 : Math.Min(MaxFrameSeconds, Stopwatch.GetElapsedTime(_lastTimestamp, now).TotalSeconds);
        _lastTimestamp = now;

        var n = ReadNewSamples();
        _history.Append(_newSamples.AsSpan(0, n));

        if (UsePhosphor)
        {
            _phosphor.RenderFrame(canvas, width, height, _newSamples.AsSpan(0, n), _engine.SampleRate, elapsed);
            if (n == 0)
            {
                _phosphor.Simulator.BreakBeam();
            }
        }
        else
        {
            _simple.Look = Settings.Look;
            _simple.Zoom = Settings.Zoom;
            _simple.ShowGrid = Settings.ShowGrid;
            _simple.BeamWidth = Math.Max(1f, Settings.BeamWidth * 0.7f);
            var wanted = Math.Clamp((int)(_engine.SampleRate * SimpleVisibleSeconds), 64, _history.Capacity);
            if (_visible.Length < wanted)
            {
                _visible = new ScopeSample[wanted];
            }

            var count = _history.CopyLatest(_visible.AsSpan(0, wanted));
            _simple.Render(canvas, width, height, _visible.AsSpan(0, count));
        }
    }

    /// <summary>Verwirft alte Samples (z. B. nach dem Stopp); das Phosphorbild klingt natürlich aus.</summary>
    public void Clear()
    {
        _engine.ScopeOutput.Clear();
        _history.Clear();
        _phosphor.Simulator.BreakBeam();
    }

    public void Dispose()
    {
        _simple.Dispose();
        _phosphor.Dispose();
    }

    private int ReadNewSamples()
    {
        var available = _engine.ScopeOutput.Count;
        if (available > _newSamples.Length)
        {
            _newSamples = new ScopeSample[Math.Min((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)available), _engine.ScopeOutput.Capacity)];
        }

        return _engine.ScopeOutput.Read(_newSamples);
    }
}
