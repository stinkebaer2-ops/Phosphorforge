using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PhosphorForge.App.Controls;

/// <summary>Argumente für Tastendruck auf der Klick-Klaviatur.</summary>
public sealed class PianoKeyEventArgs(int note, double velocity) : EventArgs
{
    public int Note { get; } = note;

    public double Velocity { get; } = velocity;
}

/// <summary>
/// Klick-Klaviatur: Maus drücken = Note an (Anschlag je nach Höhe: weiter unten = lauter),
/// mit gedrückter Maus über die Tasten ziehen = Glissando, loslassen = Note aus.
/// Zeigt zusätzlich alle aktiven Noten (PC-Tastatur, MIDI) farbig an.
/// </summary>
public sealed class PianoKeyboard : FrameworkElement
{
    public static readonly DependencyProperty FirstNoteProperty = DependencyProperty.Register(
        nameof(FirstNote), typeof(int), typeof(PianoKeyboard),
        new FrameworkPropertyMetadata(36, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OctavesProperty = DependencyProperty.Register(
        nameof(Octaves), typeof(int), typeof(PianoKeyboard),
        new FrameworkPropertyMetadata(5, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Unterste Note der PC-Tastatur – wird als Markierung angezeigt.</summary>
    public static readonly DependencyProperty PcBaseNoteProperty = DependencyProperty.Register(
        nameof(PcBaseNote), typeof(int), typeof(PianoKeyboard),
        new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly bool[] IsBlackInOctave = [false, true, false, true, false, false, true, false, true, false, true, false];
    private static readonly int[] WhiteIndexInOctave = [0, 0, 1, 1, 2, 3, 3, 4, 4, 5, 5, 6];
    private static readonly Typeface LabelFace = new("Segoe UI");

    private readonly bool[] _active = new bool[128];
    private int _mouseNote = -1;

    public event EventHandler<PianoKeyEventArgs>? NotePressed;

    public event EventHandler<PianoKeyEventArgs>? NoteReleased;

    public int FirstNote
    {
        get => (int)GetValue(FirstNoteProperty);
        set => SetValue(FirstNoteProperty, value);
    }

    public int Octaves
    {
        get => (int)GetValue(OctavesProperty);
        set => SetValue(OctavesProperty, value);
    }

    public int PcBaseNote
    {
        get => (int)GetValue(PcBaseNoteProperty);
        set => SetValue(PcBaseNoteProperty, value);
    }

    private int StartNote => FirstNote - (((FirstNote % 12) + 12) % 12); // immer bei einem C beginnen

    private int WhiteKeyCount => (Octaves * 7) + 1;

    /// <summary>Anzeige einer Note setzen (von beliebiger Quelle).</summary>
    public void SetActive(int note, bool active)
    {
        if ((uint)note < 128 && _active[note] != active)
        {
            _active[note] = active;
            InvalidateVisual();
        }
    }

    public void ClearActive()
    {
        Array.Clear(_active);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 10 || h < 10)
        {
            return;
        }

        var accent = (TryFindResource("AccentBrush") as Brush) ?? Brushes.LimeGreen;
        var whiteW = w / WhiteKeyCount;
        var border = new Pen(new SolidColorBrush(Color.FromRgb(40, 44, 52)), 1);
        border.Freeze();
        var white = new SolidColorBrush(Color.FromRgb(222, 226, 230));
        var black = new SolidColorBrush(Color.FromRgb(24, 26, 30));
        var muted = new SolidColorBrush(Color.FromRgb(110, 116, 126));
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        dc.DrawRectangle(black, null, new Rect(0, 0, w, h));
        var start = StartNote;
        var end = start + (Octaves * 12);
        for (var n = start; n <= end; n++)
        {
            if (IsBlack(n))
            {
                continue;
            }

            var r = WhiteRect(n, whiteW, h);
            dc.DrawRectangle(_active[Clamp(n)] ? accent : white, border, r);
            if (n % 12 == 0)
            {
                var label = new FormattedText(NoteName(n), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFace, 9, muted, dpi);
                dc.DrawText(label, new Point(r.X + ((r.Width - label.Width) / 2), h - label.Height - 3));
            }

            if (n == PcBaseNote)
            {
                // Kleiner Strich: hier liegt die Taste „Y“ der PC-Tastatur.
                dc.DrawRectangle(accent, null, new Rect(r.X + 2, 2, r.Width - 4, 3));
            }
        }

        for (var n = start; n <= end; n++)
        {
            if (IsBlack(n))
            {
                dc.DrawRectangle(_active[Clamp(n)] ? accent : black, border, BlackRect(n, whiteW, h));
            }
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (CaptureMouse())
        {
            PressAt(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured && _mouseNote >= 0)
        {
            var p = e.GetPosition(this);
            var note = HitTestNote(p);
            if (note != _mouseNote)
            {
                ReleaseMouseNote();
                if (note >= 0)
                {
                    Press(note, p);
                }
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        ReleaseMouseNote();
    }

    private void PressAt(Point p)
    {
        var note = HitTestNote(p);
        if (note >= 0)
        {
            Press(note, p);
        }
    }

    private void Press(int note, Point p)
    {
        _mouseNote = note;
        var velocity = Math.Clamp(0.3 + (0.7 * p.Y / Math.Max(1, ActualHeight)), 0.05, 1);
        NotePressed?.Invoke(this, new PianoKeyEventArgs(note, velocity));
    }

    private void ReleaseMouseNote()
    {
        if (_mouseNote >= 0)
        {
            var n = _mouseNote;
            _mouseNote = -1;
            NoteReleased?.Invoke(this, new PianoKeyEventArgs(n, 0));
        }
    }

    private int HitTestNote(Point p)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (p.X < 0 || p.Y < 0 || p.X >= w || p.Y >= h)
        {
            return -1;
        }

        var whiteW = w / WhiteKeyCount;
        var start = StartNote;
        var end = start + (Octaves * 12);
        for (var n = start; n <= end; n++)
        {
            if (IsBlack(n) && BlackRect(n, whiteW, h).Contains(p))
            {
                return Clamp(n);
            }
        }

        for (var n = start; n <= end; n++)
        {
            if (!IsBlack(n) && WhiteRect(n, whiteW, h).Contains(p))
            {
                return Clamp(n);
            }
        }

        return -1;
    }

    private Rect WhiteRect(int note, double whiteW, double h) => new(WhiteIndex(note) * whiteW, 0, whiteW, h);

    private Rect BlackRect(int note, double whiteW, double h)
    {
        var bw = whiteW * 0.62;
        var x = (WhiteIndex(note) + 1) * whiteW - (bw / 2);
        return new Rect(x, 0, bw, h * 0.6);
    }

    private int WhiteIndex(int note)
    {
        var rel = note - StartNote;
        var octave = rel / 12;
        return (octave * 7) + WhiteIndexInOctave[rel % 12];
    }

    private static bool IsBlack(int note) => IsBlackInOctave[((note % 12) + 12) % 12];

    private static int Clamp(int note) => Math.Clamp(note, 0, 127);

    /// <summary>Notenname mit C4 = MIDI 60.</summary>
    public static string NoteName(int note) => $"C{(note / 12) - 1}";
}
