using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace PhosphorForge.App.Controls;

/// <summary>
/// Zeichenfläche für SkiaSharp in WPF: Skia rendert direkt in den Backbuffer einer WriteableBitmap
/// (pixelgenau, DPI-bewusst). Bei <see cref="IsAnimating"/> wird synchron zum Bildschirm-Refresh
/// (CompositionTarget.Rendering) neu gezeichnet.
/// </summary>
public class SkiaHost : FrameworkElement
{
    public static readonly DependencyProperty IsAnimatingProperty = DependencyProperty.Register(
        nameof(IsAnimating), typeof(bool), typeof(SkiaHost), new PropertyMetadata(false, OnIsAnimatingChanged));

    private WriteableBitmap? _bitmap;
    private bool _subscribed;
    private TimeSpan _lastRenderTime;

    public SkiaHost()
    {
        Loaded += (_, _) => UpdateSubscription();
        Unloaded += (_, _) => Unsubscribe();
    }

    /// <summary>Wird pro Frame mit Canvas und Pixelgröße aufgerufen.</summary>
    public event EventHandler<SkiaPaintEventArgs>? PaintSurface;

    public bool IsAnimating
    {
        get => (bool)GetValue(IsAnimatingProperty);
        set => SetValue(IsAnimatingProperty, value);
    }

    /// <summary>Gemessene Bildrate (geglättet).</summary>
    public double FramesPerSecond { get; private set; }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var w = (int)Math.Max(1, Math.Round(ActualWidth * dpi.DpiScaleX));
        var h = (int)Math.Max(1, Math.Round(ActualHeight * dpi.DpiScaleY));

        if (_bitmap is null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
        {
            _bitmap = new WriteableBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
        }

        _bitmap.Lock();
        try
        {
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info, _bitmap.BackBuffer, _bitmap.BackBufferStride))
            {
                PaintSurface?.Invoke(this, new SkiaPaintEventArgs(surface.Canvas, w, h));
                surface.Canvas.Flush();
            }

            _bitmap.AddDirtyRect(new Int32Rect(0, 0, w, h));
        }
        finally
        {
            _bitmap.Unlock();
        }

        drawingContext.DrawImage(_bitmap, new Rect(0, 0, ActualWidth, ActualHeight));
    }

    private static void OnIsAnimatingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SkiaHost)d).UpdateSubscription();

    private void UpdateSubscription()
    {
        if (IsAnimating && IsLoaded)
        {
            if (!_subscribed)
            {
                CompositionTarget.Rendering += OnCompositionRendering;
                _subscribed = true;
            }
        }
        else
        {
            Unsubscribe();
            InvalidateVisual();
        }
    }

    private void Unsubscribe()
    {
        if (_subscribed)
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            _subscribed = false;
        }
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        // Rendering kann mehrfach pro Frame feuern; nur bei neuem Frame-Zeitstempel zeichnen.
        if (e is RenderingEventArgs args)
        {
            if (args.RenderingTime == _lastRenderTime)
            {
                return;
            }

            var dt = (args.RenderingTime - _lastRenderTime).TotalSeconds;
            if (dt > 0 && dt < 1)
            {
                FramesPerSecond += ((1 / dt) - FramesPerSecond) * 0.05;
            }

            _lastRenderTime = args.RenderingTime;
        }

        InvalidateVisual();
    }
}

public sealed class SkiaPaintEventArgs(SKCanvas canvas, int width, int height) : EventArgs
{
    public SKCanvas Canvas { get; } = canvas;

    public int Width { get; } = width;

    public int Height { get; } = height;
}
