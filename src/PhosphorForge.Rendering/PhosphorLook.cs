namespace PhosphorForge.Rendering;

/// <summary>Farbe eines Phosphor-Looks in linearem RGB (0..1, HDR-fähig).</summary>
public readonly record struct LinearColor(float R, float G, float B)
{
    /// <summary>Erzeugt eine lineare Farbe aus sRGB-Bytes.</summary>
    public static LinearColor FromSrgb(byte r, byte g, byte b) => new(ToLinear(r), ToLinear(g), ToLinear(b));

    private static float ToLinear(byte c)
    {
        var v = c / 255f;
        return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    }
}

/// <summary>Ein benannter Look für den Scope (Strahlfarbe + Kernfarbe für sehr helle Stellen).</summary>
public sealed record PhosphorLook(string Id, string DisplayName, LinearColor Beam, LinearColor Core)
{
    /// <summary>Name in der eingestellten Sprache.</summary>
    public string Title => PhosphorForge.Core.Localization.L.T(DisplayName);

    public static PhosphorLook ClassicGreen { get; } = new("p31", "Klassisch Grün (P31)", LinearColor.FromSrgb(60, 255, 110), LinearColor.FromSrgb(220, 255, 220));
    public static PhosphorLook Amber { get; } = new("amber", "Bernstein", LinearColor.FromSrgb(255, 170, 30), LinearColor.FromSrgb(255, 235, 190));
    public static PhosphorLook Blue { get; } = new("blue", "Blau", LinearColor.FromSrgb(60, 150, 255), LinearColor.FromSrgb(210, 230, 255));
    public static PhosphorLook White { get; } = new("white", "Weiß", LinearColor.FromSrgb(225, 235, 255), LinearColor.FromSrgb(255, 255, 255));
    public static PhosphorLook RetroVector { get; } = new("retro", "Retro-Vektor", LinearColor.FromSrgb(170, 220, 255), LinearColor.FromSrgb(255, 255, 255));
    public static PhosphorLook NeonPink { get; } = new("neon", "Neon-Pink", LinearColor.FromSrgb(255, 50, 190), LinearColor.FromSrgb(255, 215, 245));

    /// <summary>Alle eingebauten Looks in Anzeigereihenfolge.</summary>
    public static IReadOnlyList<PhosphorLook> BuiltIn { get; } = [ClassicGreen, Amber, Blue, White, RetroVector, NeonPink];

    /// <summary>Eigener Look aus einer sRGB-Farbe; der Kern wird Richtung Weiß aufgehellt.</summary>
    public static PhosphorLook Custom(byte r, byte g, byte b) =>
        new("custom", "Eigene Farbe", LinearColor.FromSrgb(r, g, b),
            LinearColor.FromSrgb((byte)(r + ((255 - r) * 3 / 4)), (byte)(g + ((255 - g) * 3 / 4)), (byte)(b + ((255 - b) * 3 / 4))));
}
