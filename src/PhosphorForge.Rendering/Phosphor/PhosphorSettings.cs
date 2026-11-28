namespace PhosphorForge.Rendering.Phosphor;

/// <summary>Einstellungen des Phosphor-Scopes. Werte werden pro Frame gelesen (nur UI-Thread).</summary>
public sealed class PhosphorSettings
{
    /// <summary>Strahl-Look (Farbe).</summary>
    public PhosphorLook Look { get; set; } = PhosphorLook.ClassicGreen;

    /// <summary>Helligkeit des Strahls (0.05 … 8, Standard 1).</summary>
    public float Intensity { get; set; } = 1f;

    /// <summary>Strahlbreite in Bildschirmpixeln (bei Zoom 1, ca. 0.5 … 8).</summary>
    public float BeamWidth { get; set; } = 2.2f;

    /// <summary>Nachleuchtzeit in Millisekunden (Zeit bis auf ~37 % abgeklungen, 5 … 3000).</summary>
    public float PersistenceMs { get; set; } = 60f;

    /// <summary>Stärke des Glows/Bloom (0 … 3).</summary>
    public float Glow { get; set; } = 0.8f;

    /// <summary>Zoom (1 = ±1 füllt die kürzere Seite fast ganz).</summary>
    public float Zoom { get; set; } = 1f;

    public bool ShowGrid { get; set; } = true;

    /// <summary>Optionaler CRT-Look (Krümmung, Vignette, Scanlines, Rauschen).</summary>
    public bool Crt { get; set; }

    /// <summary>Bildschirmkrümmung beim CRT-Look (0 … 1).</summary>
    public float Curvature { get; set; } = 0.35f;

    /// <summary>Bildrauschen beim CRT-Look (0 … 1).</summary>
    public float Noise { get; set; } = 0.25f;

    /// <summary>Senkt die interne Auflösung automatisch, wenn ein Frame länger als <see cref="FrameBudgetMs"/> dauert.</summary>
    public bool AutoQuality { get; set; } = true;

    /// <summary>Zeitbudget pro Frame für die automatische Qualitätsanpassung.</summary>
    public float FrameBudgetMs { get; set; } = 11f;

    /// <summary>Interne Auflösung relativ zum Bildschirm (0.25 … 1). Kleiner = schneller.</summary>
    public float ResolutionScale { get; set; } = 1f;

    /// <summary>Obergrenze der internen Pixelzahl (schützt vor zu großen Puffern auf 4K-Bildschirmen).</summary>
    public int MaxInternalPixels { get; set; } = 1_600_000;
}
