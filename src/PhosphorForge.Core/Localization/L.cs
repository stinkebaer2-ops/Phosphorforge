using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;

namespace PhosphorForge.Core.Localization;

/// <summary>
/// Übersetzung der Oberfläche. Deutsch ist die Ausgangssprache und zugleich der Schlüssel; für Englisch
/// liegt eine Tabelle Deutsch → Englisch als eingebettete Ressource bei. Fehlt ein Eintrag, bleibt der
/// deutsche Text stehen. Die Sprache wird beim Start gesetzt (Wechsel wirkt nach Neustart).
/// </summary>
public static class L
{
    public const string German = "de";
    public const string English = "en";
    private const string ResourceName = "PhosphorForge.Localization.English.json";

    private static readonly Lazy<FrozenDictionary<string, string>> EnglishTable = new(LoadEnglish);
    private static FrozenDictionary<string, string>? _active;

    /// <summary>Aktuelle Sprache ("de" oder "en").</summary>
    public static string Language { get; private set; } = German;

    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = [(German, "Deutsch"), (English, "English")];

    /// <summary>Alle englischen Übersetzungen (für Tests und Werkzeuge).</summary>
    public static IReadOnlyDictionary<string, string> EnglishStrings => EnglishTable.Value;

    /// <summary>Sprache setzen; null/leer = Sprache des Betriebssystems (Deutsch für de-*, sonst Englisch).</summary>
    public static void SetLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == German ? German : English;
        }

        Language = string.Equals(code, English, StringComparison.OrdinalIgnoreCase) ? English : German;
        _active = Language == English ? EnglishTable.Value : null;
    }

    /// <summary>Übersetzt einen festen Text.</summary>
    public static string T(string german) =>
        _active is { } table && table.TryGetValue(german, out var text) ? text : german;

    /// <summary>Übersetzt eine Formatvorlage ({0}, {1} …) und setzt die Werte ein.</summary>
    public static string F(string german, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(german), args);

    private static FrozenDictionary<string, string> LoadEnglish()
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Ressource {ResourceName} fehlt.");
        var table = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        return table.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
