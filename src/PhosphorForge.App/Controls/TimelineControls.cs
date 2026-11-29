using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PhosphorForge.Core.Timeline;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Controls;

/// <summary>
/// Gemeinsame Basis der Timeline-Ansichten (Lineal, Piano-Roll, Automationsspuren): Zeitachse mit
/// fester Beschriftungsspalte links, Zoom (Strg+Mausrad), waagerechtes Scrollen (Umschalt+Mausrad),
/// Taktraster, Loop-Bereich und Abspielkopf. Alle Ansichten teilen sich Zoom und Scrollposition über Bindungen.
/// </summary>
public abstract class TimelineCanvas : FrameworkElement
{
    public static readonly DependencyProperty PixelsPerBeatProperty = Register(nameof(PixelsPerBeat), 40.0, twoWay: true);
    public static readonly DependencyProperty ScrollBeatsProperty = Register(nameof(ScrollBeats), 0.0, twoWay: true);
    public static readonly DependencyProperty GutterWidthProperty = Register(nameof(GutterWidth), 110.0);
    public static readonly DependencyProperty BeatsPerBarProperty = Register(nameof(BeatsPerBar), 4);
    public static readonly DependencyProperty LengthBeatsProperty = Register(nameof(LengthBeats), 32.0);
    public static readonly DependencyProperty PlayheadProperty = Register(nameof(Playhead), 0.0);
    public static readonly DependencyProperty LoopEnabledProperty = Register(nameof(LoopEnabled), true);
    public static readonly DependencyProperty LoopStartProperty = Register(nameof(LoopStart), 0.0, twoWay: true);
    public static readonly DependencyProperty LoopEndProperty = Register(nameof(LoopEnd), 16.0, twoWay: true);
    public static readonly DependencyProperty SnapProperty = Register(nameof(Snap), 0.25);

    /// <summary>Wird erhöht, wenn sich das Modell geändert hat (löst Neuzeichnen aus).</summary>
    public static readonly DependencyProperty RevisionProperty = Register(nameof(Revision), 0);

    protected static readonly Typeface Face = new("Segoe UI");

    protected Brush Text { get; } = Frozen(Color.FromRgb(215, 221, 227));

    protected Brush Muted { get; } = Frozen(Color.FromRgb(125, 135, 144));

    protected Brush Panel { get; } = Frozen(Color.FromRgb(22, 25, 28));

    protected Brush Header { get; } = Frozen(Color.FromRgb(29, 33, 37));

    protected Pen BarPen { get; } = FrozenPen(Color.FromRgb(58, 64, 72), 1);

    protected Pen BeatPen { get; } = FrozenPen(Color.FromRgb(38, 43, 49), 1);

    protected Pen SubPen { get; } = FrozenPen(Color.FromRgb(30, 34, 39), 1);

    protected Brush Accent => (TryFindResource("AccentBrush") as Brush) ?? Brushes.LimeGreen;

    public double PixelsPerBeat
    {
        get => (double)GetValue(PixelsPerBeatProperty);
        set => SetValue(PixelsPerBeatProperty, value);
    }

    public double ScrollBeats
    {
        get => (double)GetValue(ScrollBeatsProperty);
        set => SetValue(ScrollBeatsProperty, value);
    }

    public double GutterWidth
    {
        get => (double)GetValue(GutterWidthProperty);
        set => SetValue(GutterWidthProperty, value);
    }

    public int BeatsPerBar
    {
        get => (int)GetValue(BeatsPerBarProperty);
        set => SetValue(BeatsPerBarProperty, value);
    }

    public double LengthBeats
    {
        get => (double)GetValue(LengthBeatsProperty);
        set => SetValue(LengthBeatsProperty, value);
    }

    public double Playhead
    {
        get => (double)GetValue(PlayheadProperty);
        set => SetValue(PlayheadProperty, value);
    }

    public bool LoopEnabled
    {
        get => (bool)GetValue(LoopEnabledProperty);
        set => SetValue(LoopEnabledProperty, value);
    }

    public double LoopStart
    {
        get => (double)GetValue(LoopStartProperty);
        set => SetValue(LoopStartProperty, value);
    }

    public double LoopEnd
    {
        get => (double)GetValue(LoopEndProperty);
        set => SetValue(LoopEndProperty, value);
    }

    public double Snap
    {
        get => (double)GetValue(SnapProperty);
        set => SetValue(SnapProperty, value);
    }

    public int Revision
    {
        get => (int)GetValue(RevisionProperty);
        set => SetValue(RevisionProperty, value);
    }

    protected double BeatToX(double beat) => GutterWidth + ((beat - ScrollBeats) * PixelsPerBeat);

    protected double XToBeat(double x) => ScrollBeats + ((x - GutterWidth) / Math.Max(PixelsPerBeat, 1e-6));

    protected double SnapBeat(double beat) => Snap > 0 ? Math.Round(beat / Snap) * Snap : beat;

    protected double SnapFloor(double beat) => Snap > 0 ? Math.Floor(beat / Snap) * Snap : beat;

    protected FormattedText Label(string text, double size, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Hintergrund, Taktraster, Loop-Bereich und Ende des Stücks im Inhaltsbereich.</summary>
    protected void DrawGrid(DrawingContext dc, double top, double height)
    {
        var w = ActualWidth;
        dc.PushClip(new RectangleGeometry(new Rect(GutterWidth, top, Math.Max(0, w - GutterWidth), height)));
        dc.DrawRectangle(Panel, null, new Rect(GutterWidth, top, Math.Max(0, w - GutterWidth), height));
        if (LoopEnabled && LoopEnd > LoopStart)
        {
            var lx0 = BeatToX(LoopStart);
            var lx1 = BeatToX(LoopEnd);
            dc.DrawRectangle(LoopFill, null, new Rect(lx0, top, Math.Max(0, lx1 - lx0), height));
        }

        var endX = BeatToX(LengthBeats);
        if (endX < w)
        {
            dc.DrawRectangle(PastEnd, null, new Rect(Math.Max(endX, GutterWidth), top, w - Math.Max(endX, GutterWidth), height));
        }

        var first = Math.Floor(XToBeat(GutterWidth) / Math.Max(Snap, 1e-3)) * Math.Max(Snap, 1e-3);
        var last = XToBeat(w);
        var showSub = Snap > 0 && Snap * PixelsPerBeat >= 6;
        var step = showSub ? Snap : 1.0;
        for (var b = Math.Max(0, first); b <= last; b += step)
        {
            var x = Math.Round(BeatToX(b)) + 0.5;
            var isBeat = Math.Abs(b - Math.Round(b)) < 1e-9;
            var isBar = isBeat && BeatsPerBar > 0 && ((long)Math.Round(b) % BeatsPerBar) == 0;
            var pen = isBar ? BarPen : isBeat ? BeatPen : SubPen;
            dc.DrawLine(pen, new Point(x, top), new Point(x, top + height));
        }

        dc.Pop();
    }

    protected void DrawPlayhead(DrawingContext dc, double top, double height)
    {
        var x = BeatToX(Playhead);
        if (x >= GutterWidth && x <= ActualWidth)
        {
            dc.DrawLine(new Pen(Accent, 1.5), new Point(x, top), new Point(x, top + height));
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            // Zoom um die Mausposition.
            var x = e.GetPosition(this).X;
            var beatAtMouse = XToBeat(x);
            var ppb = Math.Clamp(PixelsPerBeat * (e.Delta > 0 ? 1.2 : 1 / 1.2), 4, 400);
            PixelsPerBeat = ppb;
            ScrollBeats = Math.Max(0, beatAtMouse - ((x - GutterWidth) / ppb));
            e.Handled = true;
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            ScrollBeats = Math.Max(0, ScrollBeats - (e.Delta / 120.0 * 40 / PixelsPerBeat));
            e.Handled = true;
        }

        base.OnMouseWheel(e);
    }

    private static DependencyProperty Register<T>(string name, T defaultValue, bool twoWay = false) =>
        DependencyProperty.Register(name, typeof(T), typeof(TimelineCanvas), new FrameworkPropertyMetadata(
            defaultValue,
            FrameworkPropertyMetadataOptions.AffectsRender | (twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : 0)));

    protected static readonly Brush LoopFill = FrozenArgb(18, 60, 255, 110);
    protected static readonly Brush PastEnd = FrozenArgb(120, 0, 0, 0);
    protected static readonly Brush LoopBar = FrozenArgb(70, 60, 255, 110);

    private static Brush FrozenArgb(byte a, byte r, byte g, byte b) => Frozen(Color.FromArgb(a, r, g, b));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Color c, double w)
    {
        var p = new Pen(Frozen(c), w);
        p.Freeze();
        return p;
    }
}

/// <summary>Lineal: Taktnummern, Klick = Abspielkopf setzen, Umschalt+Ziehen = Loop-Bereich festlegen.</summary>
public sealed class TimelineRuler : TimelineCanvas
{
    private double _loopAnchor = double.NaN;

    public event EventHandler<double>? SeekRequested;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Header, null, new Rect(0, 0, w, h));
        dc.DrawText(Label(L.T("Takt"), 10, Muted), new Point(8, (h - 12) / 2));
        dc.PushClip(new RectangleGeometry(new Rect(GutterWidth, 0, Math.Max(0, w - GutterWidth), h)));
        if (LoopEnabled && LoopEnd > LoopStart)
        {
            var x0 = BeatToX(LoopStart);
            var x1 = BeatToX(LoopEnd);
            dc.DrawRectangle(LoopBar, null, new Rect(x0, h - 6, Math.Max(0, x1 - x0), 6));
        }

        var bpb = Math.Max(1, BeatsPerBar);
        var barPx = bpb * PixelsPerBeat;
        var every = barPx < 30 ? (int)Math.Ceiling(30 / barPx) : 1;
        var firstBar = Math.Max(0, (int)Math.Floor(XToBeat(GutterWidth) / bpb));
        for (var bar = firstBar; bar * bpb <= XToBeat(w); bar++)
        {
            var x = BeatToX(bar * bpb);
            dc.DrawLine(BarPen, new Point(x, h * 0.4), new Point(x, h));
            if (bar % every == 0)
            {
                dc.DrawText(Label((bar + 1).ToString(CultureInfo.InvariantCulture), 10, Text), new Point(x + 3, 1));
            }
        }

        dc.Pop();
        DrawPlayhead(dc, 0, h);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var x = e.GetPosition(this).X;
        if (x < GutterWidth)
        {
            return;
        }

        var beat = Math.Max(0, SnapBeat(XToBeat(x)));
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && CaptureMouse())
        {
            _loopAnchor = beat;
        }
        else
        {
            SeekRequested?.Invoke(this, beat);
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured && !double.IsNaN(_loopAnchor))
        {
            var beat = Math.Max(0, SnapBeat(XToBeat(e.GetPosition(this).X)));
            if (Math.Abs(beat - _loopAnchor) >= Math.Max(Snap, 0.0625))
            {
                LoopStart = Math.Min(beat, _loopAnchor);
                LoopEnd = Math.Max(beat, _loopAnchor);
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _loopAnchor = double.NaN;
        ReleaseMouseCapture();
    }
}

/// <summary>
/// Piano-Roll: Klick ins Leere = Note setzen (und gleich verschieben), Note ziehen = verschieben,
/// rechten Rand ziehen = Länge, Rechtsklick = löschen. Mausrad = Tonhöhen scrollen.
/// </summary>
public sealed class PianoRollControl : TimelineCanvas
{
    public static readonly DependencyProperty NotesProperty = DependencyProperty.Register(
        nameof(Notes), typeof(IList<NoteEvent>), typeof(PianoRollControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double RowHeight = 9;
    private static readonly bool[] Black = [false, true, false, true, false, false, true, false, true, false, true, false];

    private int _topNote = 84;
    private NoteEvent? _drag;
    private bool _resize;
    private double _grabOffset;
    private double _lastLength = 1;

    /// <summary>Notenliste wurde geändert (Sequenz neu bauen).</summary>
    public event EventHandler? Edited;

    /// <summary>Kurz anspielen (beim Setzen und beim Ändern der Tonhöhe).</summary>
    public event EventHandler<int>? Preview;

    public IList<NoteEvent>? Notes
    {
        get => (IList<NoteEvent>?)GetValue(NotesProperty);
        set => SetValue(NotesProperty, value);
    }

    private int RowToNote(double y) => _topNote - (int)Math.Floor(y / RowHeight);

    private double NoteToY(int note) => (_topNote - note) * RowHeight;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        DrawGrid(dc, 0, h);

        // Zeilen: schwarze Tasten dunkler, C-Zeilen mit Linie.
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        var rows = (int)Math.Ceiling(h / RowHeight);
        for (var r = 0; r <= rows; r++)
        {
            var note = _topNote - r;
            if (note < 0 || note > 127)
            {
                continue;
            }

            var y = r * RowHeight;
            var black = Black[note % 12];
            dc.DrawRectangle(black ? RowBlack : RowWhite, null, new Rect(GutterWidth, y, Math.Max(0, w - GutterWidth), RowHeight));
            dc.DrawRectangle(black ? KeyBlack : KeyWhite, null, new Rect(GutterWidth - 30, y, 30, RowHeight));
            if (note % 12 == 0)
            {
                dc.DrawLine(BarPen, new Point(GutterWidth, y + RowHeight), new Point(w, y + RowHeight));
                dc.DrawText(Label($"C{(note / 12) - 1}", 9, Muted), new Point(GutterWidth - 58, y - 1));
            }
        }

        dc.DrawText(Label(L.T("Noten"), 10, Text), new Point(8, 4));

        // Noten.
        if (Notes is { } notes)
        {
            dc.PushClip(new RectangleGeometry(new Rect(GutterWidth, 0, Math.Max(0, w - GutterWidth), h)));
            var accent = Accent;
            foreach (var n in notes)
            {
                var x0 = BeatToX(n.Start);
                var x1 = BeatToX(n.End);
                var y = NoteToY(n.Note);
                if (x1 < GutterWidth || x0 > w || y < -RowHeight || y > h)
                {
                    continue;
                }

                var r = new Rect(x0, y + 1, Math.Max(3, x1 - x0 - 1), RowHeight - 2);
                dc.DrawRectangle(accent, null, r);
                dc.DrawRectangle(Shade[Math.Clamp((int)((1 - n.Velocity) * 10), 0, 10)], null, r); // leiser = dunkler
            }

            dc.Pop();
        }

        dc.Pop();
        DrawPlayhead(dc, 0, h);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!e.Handled)
        {
            _topNote = Math.Clamp(_topNote + (e.Delta > 0 ? 3 : -3), 12, 127);
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        if (Notes is not { } notes || p.X < GutterWidth || !CaptureMouse())
        {
            return;
        }

        var hit = HitTest(p);
        if (hit is null)
        {
            var note = Math.Clamp(RowToNote(p.Y), 0, 127);
            hit = new NoteEvent { Start = Math.Max(0, SnapFloor(XToBeat(p.X))), Length = _lastLength, Note = note, Velocity = 0.8 };
            notes.Add(hit);
            Preview?.Invoke(this, note);
            _resize = false;
            _grabOffset = 0;
            Changed();
        }
        else
        {
            _resize = BeatToX(hit.End) - p.X < 6;
            _grabOffset = XToBeat(p.X) - hit.Start;
        }

        _drag = hit;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (_drag is null || !IsMouseCaptured)
        {
            Cursor = Notes is not null && HitTest(p) is { } n && BeatToX(n.End) - p.X < 6 ? Cursors.SizeWE : null;
            return;
        }

        if (_resize)
        {
            var end = Math.Max(_drag.Start + Math.Max(Snap, 1.0 / 64), SnapBeat(XToBeat(p.X)));
            _drag.Length = end - _drag.Start;
            _lastLength = _drag.Length;
        }
        else
        {
            _drag.Start = Math.Max(0, SnapBeat(XToBeat(p.X) - _grabOffset));
            var note = Math.Clamp(RowToNote(p.Y), 0, 127);
            if (note != _drag.Note)
            {
                _drag.Note = note;
                Preview?.Invoke(this, note);
            }
        }

        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is not null)
        {
            _drag = null;
            Changed();
        }

        ReleaseMouseCapture();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (Notes is { } notes && HitTest(e.GetPosition(this)) is { } hit)
        {
            notes.Remove(hit);
            Changed();
            e.Handled = true;
        }
    }

    private NoteEvent? HitTest(Point p)
    {
        if (Notes is not { } notes)
        {
            return null;
        }

        var note = RowToNote(p.Y);
        var beat = XToBeat(p.X);
        for (var i = notes.Count - 1; i >= 0; i--)
        {
            var n = notes[i];
            if (n.Note == note && beat >= n.Start && beat <= n.End)
            {
                return n;
            }
        }

        return null;
    }

    private void Changed()
    {
        InvalidateVisual();
        Edited?.Invoke(this, EventArgs.Empty);
    }

    private static readonly Brush RowBlack = Argb(60, 0, 0, 0);
    private static readonly Brush RowWhite = Argb(6, 255, 255, 255);
    private static readonly Brush KeyBlack = Argb(255, 30, 32, 36);
    private static readonly Brush KeyWhite = Argb(255, 200, 205, 210);

    // Abdunklung nach Anschlagstärke in 11 Stufen (leiser = dunkler).
    private static readonly Brush[] Shade = [.. Enumerable.Range(0, 11).Select(i => Argb((byte)(i * 0.1 * 0.6 * 255), 0, 0, 0))];

    private static Brush Argb(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Eine Automationsspur: Klick = Punkt setzen, Punkt ziehen = verschieben, Rechtsklick = löschen,
/// Doppelklick auf einen Punkt = Kurvenform wechseln (linear → weich → Stufe).
/// </summary>
public sealed class AutomationLaneControl : TimelineCanvas
{
    public static readonly DependencyProperty LaneProperty = DependencyProperty.Register(
        nameof(Lane), typeof(AutomationLane), typeof(AutomationLaneControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(AutomationLaneControl), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double PointRadius = 4;
    private AutomationPoint? _drag;

    public event EventHandler? Edited;

    public AutomationLane? Lane
    {
        get => (AutomationLane?)GetValue(LaneProperty);
        set => SetValue(LaneProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    private double ValueToY(double v) => 4 + ((1 - v) * (ActualHeight - 8));

    private double YToValue(double y) => Math.Clamp(1 - ((y - 4) / Math.Max(1, ActualHeight - 8)), 0, 1);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        DrawGrid(dc, 0, h);
        dc.DrawLine(BeatPen, new Point(0, h - 0.5), new Point(w, h - 0.5));
        if (Lane is not { } lane)
        {
            return;
        }

        var accent = Accent;
        dc.PushClip(new RectangleGeometry(new Rect(GutterWidth, 0, Math.Max(0, w - GutterWidth), h)));
        if (lane.Points.Count > 0)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                var first = true;
                for (var x = GutterWidth; x <= w; x += 2)
                {
                    var v = lane.Evaluate(XToBeat(x)) ?? 0;
                    var pt = new Point(x, ValueToY(v));
                    if (first)
                    {
                        ctx.BeginFigure(pt, false, false);
                        first = false;
                    }
                    else
                    {
                        ctx.LineTo(pt, true, false);
                    }
                }
            }

            geo.Freeze();
            dc.DrawGeometry(null, new Pen(accent, lane.Enabled ? 1.5 : 0.7), geo);
            foreach (var p in lane.Points)
            {
                var c = new Point(BeatToX(p.Beat), ValueToY(p.Value));
                if (p.Curve == AutomationCurve.Step)
                {
                    dc.DrawRectangle(accent, null, new Rect(c.X - PointRadius, c.Y - PointRadius, PointRadius * 2, PointRadius * 2));
                }
                else
                {
                    dc.DrawEllipse(p.Curve == AutomationCurve.Ease ? Panel : accent, new Pen(accent, 1.5), c, PointRadius, PointRadius);
                }
            }
        }
        else
        {
            dc.DrawText(Label(L.T("Klicken, um Punkte zu setzen"), 10, Muted), new Point(GutterWidth + 8, (h - 12) / 2));
        }

        dc.Pop();
        dc.DrawText(Label(Title, 10, Text), new Point(8, 4));
        DrawPlayhead(dc, 0, h);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        if (Lane is not { } lane || p.X < GutterWidth)
        {
            return;
        }

        var hit = HitTest(p);
        if (e.ClickCount == 2 && hit is not null)
        {
            hit.Curve = hit.Curve switch
            {
                AutomationCurve.Linear => AutomationCurve.Ease,
                AutomationCurve.Ease => AutomationCurve.Step,
                _ => AutomationCurve.Linear,
            };
            Changed();
            e.Handled = true;
            return;
        }

        if (hit is null)
        {
            hit = new AutomationPoint { Beat = Math.Max(0, SnapBeat(XToBeat(p.X))), Value = YToValue(p.Y) };
            lane.Points.Add(hit);
            lane.Sort();
            Changed();
        }

        if (CaptureMouse())
        {
            _drag = hit;
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag is null || !IsMouseCaptured || Lane is not { } lane)
        {
            return;
        }

        var p = e.GetPosition(this);
        _drag.Beat = Math.Max(0, SnapBeat(XToBeat(p.X)));
        _drag.Value = YToValue(p.Y);
        lane.Sort();
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is not null)
        {
            _drag = null;
            Changed();
        }

        ReleaseMouseCapture();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (Lane is { } lane && HitTest(e.GetPosition(this)) is { } hit)
        {
            lane.Points.Remove(hit);
            Changed();
            e.Handled = true;
        }
    }

    private AutomationPoint? HitTest(Point p)
    {
        if (Lane is not { } lane)
        {
            return null;
        }

        foreach (var pt in lane.Points)
        {
            var c = new Point(BeatToX(pt.Beat), ValueToY(pt.Value));
            if ((c - p).Length <= PointRadius + 3)
            {
                return pt;
            }
        }

        return null;
    }

    private void Changed()
    {
        InvalidateVisual();
        Edited?.Invoke(this, EventArgs.Empty);
    }
}
