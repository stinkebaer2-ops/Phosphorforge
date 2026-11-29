using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PhosphorForge.App.Services;
using PhosphorForge.Rendering;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>Regler für den Scope-Look. Schreibt direkt in die Renderer-Einstellungen (UI-Thread).</summary>
public sealed partial class ScopeViewModel : ObservableObject
{
    private readonly ScopeController _scope;
    private readonly DispatcherTimer _statsTimer;

    public ScopeViewModel(ScopeController scope)
    {
        _scope = scope;
        Looks = [.. PhosphorLook.BuiltIn, CustomLookEntry];
        _selectedLook = PhosphorLook.ClassicGreen;
        _statsTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => UpdateStats(), Dispatcher.CurrentDispatcher);
        _statsTimer.Start();
        ApplyAccent(_selectedLook);
    }

    /// <summary>Platzhalter-Eintrag „Eigene Farbe“ in der Look-Liste.</summary>
    public static PhosphorLook CustomLookEntry { get; } = PhosphorLook.Custom(255, 140, 60);

    public IReadOnlyList<PhosphorLook> Looks { get; }

    /// <summary>Wird von der View gesetzt, um die Bildrate des Scopes anzuzeigen.</summary>
    public Func<double>? FpsSource { get; set; }

    [ObservableProperty]
    private PhosphorLook _selectedLook;

    [ObservableProperty]
    private string _customColor = "#FF8C3C";

    [ObservableProperty]
    private bool _usePhosphor = true;

    [ObservableProperty]
    private double _intensity = 1.0;

    [ObservableProperty]
    private double _beamWidth = 2.2;

    [ObservableProperty]
    private double _glow = 0.8;

    [ObservableProperty]
    private double _persistenceMs = 60;

    [ObservableProperty]
    private double _zoom = 1.0;

    [ObservableProperty]
    private bool _showGrid = true;

    [ObservableProperty]
    private bool _crt;

    [ObservableProperty]
    private double _curvature = 0.35;

    [ObservableProperty]
    private double _noise = 0.25;

    [ObservableProperty]
    private bool _autoQuality = true;

    [ObservableProperty]
    private double _resolutionScale = 1.0;

    [ObservableProperty]
    private string _statsText = string.Empty;

    public bool IsCustomLook => ReferenceEquals(SelectedLook, CustomLookEntry) || SelectedLook.Id == "custom";

    /// <summary>Nachleuchten logarithmisch regeln (5 ms … 3 s).</summary>
    public double PersistenceLog
    {
        get => Math.Log10(PersistenceMs);
        set => PersistenceMs = Math.Round(Math.Pow(10, value));
    }

    partial void OnSelectedLookChanged(PhosphorLook value)
    {
        OnPropertyChanged(nameof(IsCustomLook));
        var look = IsCustomLook ? ParseCustom() ?? value : value;
        _scope.Settings.Look = look;
        ApplyAccent(look);
    }

    partial void OnCustomColorChanged(string value)
    {
        if (IsCustomLook && ParseCustom() is { } look)
        {
            _scope.Settings.Look = look;
            ApplyAccent(look);
        }
    }

    partial void OnUsePhosphorChanged(bool value) => _scope.UsePhosphor = value;

    partial void OnIntensityChanged(double value) => _scope.Settings.Intensity = (float)value;

    partial void OnBeamWidthChanged(double value) => _scope.Settings.BeamWidth = (float)value;

    partial void OnGlowChanged(double value) => _scope.Settings.Glow = (float)value;

    partial void OnPersistenceMsChanged(double value)
    {
        _scope.Settings.PersistenceMs = (float)value;
        OnPropertyChanged(nameof(PersistenceLog));
    }

    partial void OnZoomChanged(double value) => _scope.Settings.Zoom = (float)value;

    partial void OnShowGridChanged(bool value) => _scope.Settings.ShowGrid = value;

    partial void OnCrtChanged(bool value) => _scope.Settings.Crt = value;

    partial void OnCurvatureChanged(double value) => _scope.Settings.Curvature = (float)value;

    partial void OnNoiseChanged(double value) => _scope.Settings.Noise = (float)value;

    partial void OnAutoQualityChanged(bool value) => _scope.Settings.AutoQuality = value;

    partial void OnResolutionScaleChanged(double value) => _scope.Settings.ResolutionScale = (float)value;

    private PhosphorLook? ParseCustom()
    {
        var s = CustomColor.Trim().TrimStart('#');
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return PhosphorLook.Custom((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        return null;
    }

    /// <summary>Akzentfarbe der Oberfläche folgt der Scope-Farbe.</summary>
    private static void ApplyAccent(PhosphorLook look)
    {
        if (Application.Current is null)
        {
            return;
        }

        var c = SimpleScopeRenderer.ToSkColor(look.Beam);
        var brush = new SolidColorBrush(Color.FromRgb(c.Red, c.Green, c.Blue));
        brush.Freeze();
        Application.Current.Resources["AccentBrush"] = brush;
    }

    private void UpdateStats()
    {
        var fps = FpsSource?.Invoke() ?? 0;
        StatsText = UsePhosphor
            ? L.F("{0:0} FPS · {1:0.0} ms/Frame · Auflösung {2:0}%", fps, _scope.FrameMilliseconds, _scope.InternalScale * 100)
            : L.F("{0:0} FPS · einfacher Modus", fps);
    }
}
