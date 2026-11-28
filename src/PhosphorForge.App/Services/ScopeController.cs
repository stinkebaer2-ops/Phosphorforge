using PhosphorForge.Core.Engine;
using PhosphorForge.Rendering;
using SkiaSharp;

namespace PhosphorForge.App.Services;

/// <summary>
/// UI-Seite des Scopes: holt pro Frame die neuen Samples aus der Engine und zeichnet sie.
/// Läuft ausschließlich auf dem UI-Thread.
/// </summary>
public sealed class ScopeController : IDisposable
{
    private const double VisibleSeconds = 1.0 / 30.0; // so viel Signal ist gleichzeitig sichtbar

    private readonly SignalEngine _engine;
    private readonly ScopeHistory _history = new(1 << 16);
    private readonly SimpleScopeRenderer _renderer = new();
    private ScopeSample[] _visible = new ScopeSample[4096];

    public ScopeController(SignalEngine engine) => _engine = engine;

    public SimpleScopeRenderer Renderer => _renderer;

    public void Render(SKCanvas canvas, int width, int height)
    {
        _history.Pull(_engine.ScopeOutput);

        var wanted = Math.Clamp((int)(_engine.SampleRate * VisibleSeconds), 64, _history.Capacity);
        if (_visible.Length < wanted)
        {
            _visible = new ScopeSample[wanted];
        }

        var n = _history.CopyLatest(_visible.AsSpan(0, wanted));
        _renderer.Render(canvas, width, height, _visible.AsSpan(0, n));
    }

    /// <summary>Verwirft alte Samples (z. B. nach dem Stopp), damit kein eingefrorenes Bild stehen bleibt.</summary>
    public void Clear()
    {
        _engine.ScopeOutput.Clear();
        _history.Clear();
    }

    public void Dispose() => _renderer.Dispose();
}
