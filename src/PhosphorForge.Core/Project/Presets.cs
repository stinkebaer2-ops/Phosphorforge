using System.Text.Json;
using System.Text.Json.Nodes;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Project;

/// <summary>Was ein Preset enthält.</summary>
public enum PresetKind
{
    /// <summary>Eine einzelne Shape (wird zur Szene hinzugefügt).</summary>
    Shape,

    /// <summary>Ein ganzer Klang-/Bildzustand: Szene, Synth, Modulation, Master-Effekte, Look (ersetzt den aktuellen).</summary>
    Scene,
}

/// <summary>
/// Inhalt einer .pfpreset-Datei (JSON). Shape-Presets tragen eine Shape, Szenen-Presets einen
/// vollständigen <see cref="ProjectDocument"/> (Noten/Automation optional).
/// </summary>
public sealed class PresetDocument
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public PresetKind Kind { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Category { get; set; } = "Eigene";

    public List<string> Tags { get; set; } = [];

    public string Author { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>Bei <see cref="PresetKind.Shape"/>.</summary>
    public ShapeDefinition? Shape { get; set; }

    /// <summary>Bei <see cref="PresetKind.Scene"/>.</summary>
    public ProjectDocument? Project { get; set; }
}

/// <summary>Kopfdaten eines Presets für den Browser (ohne den Inhalt zu behalten).</summary>
public sealed record PresetInfo(
    string Path,
    string Name,
    string Category,
    PresetKind Kind,
    IReadOnlyList<string> Tags,
    string Author,
    string Description,
    bool IsBuiltIn)
{
    /// <summary>Stabiler Schlüssel für Favoriten: Herkunft + Dateiname.</summary>
    public string Key => (IsBuiltIn ? "builtin:" : "user:") + System.IO.Path.GetFileName(Path);

    public bool Matches(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var hit = Name.Contains(word, StringComparison.CurrentCultureIgnoreCase)
                || Category.Contains(word, StringComparison.CurrentCultureIgnoreCase)
                || Description.Contains(word, StringComparison.CurrentCultureIgnoreCase)
                || Tags.Any(t => t.Contains(word, StringComparison.CurrentCultureIgnoreCase));
            if (!hit)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Lesen/Schreiben von Presets und Durchsuchen der Preset-Ordner.</summary>
public static class PresetSerializer
{
    public const string Extension = ".pfpreset";

    /// <summary>Höchstgröße einer Preset-Datei.</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = ProjectSerializer.CreateOptions(indented: true);

    public static string ToJson(PresetDocument preset) => JsonSerializer.Serialize(preset, Options);

    public static PresetDocument FromJson(string json, ICollection<string>? warnings = null)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException(L.T("Das Preset ist beschädigt (kein JSON-Objekt)."));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(L.F("Das Preset ist beschädigt: {0}", ex.Message), ex);
        }

        var version = ProjectMigrations.ReadVersion(root);
        if (version > PresetDocument.CurrentFormatVersion)
        {
            throw new InvalidDataException(L.T("Das Preset stammt aus einer neueren PhosphorForge-Version."));
        }

        // Eingebettetes Projekt durch die Projekt-Migrationen schicken.
        if (root["project"] is JsonObject project)
        {
            ProjectMigrations.Apply(project);
        }

        PresetDocument preset;
        try
        {
            preset = root.Deserialize<PresetDocument>(ProjectSerializer.CreateOptions(indented: false))
                ?? throw new InvalidDataException(L.T("Das Preset ist leer."));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(L.F("Das Preset passt nicht zum erwarteten Aufbau: {0}", ex.Message), ex);
        }

        preset.Name ??= string.Empty;
        preset.Category = string.IsNullOrWhiteSpace(preset.Category) ? "Eigene" : preset.Category.Trim();
        preset.Tags = [.. (preset.Tags ?? []).Where(t => !string.IsNullOrWhiteSpace(t))];
        preset.Author ??= string.Empty;
        preset.Description ??= string.Empty;
        switch (preset.Kind)
        {
            case PresetKind.Shape:
                preset.Shape = ProjectSerializer.NormalizeShapes(preset.Shape is null ? [] : [preset.Shape], warnings).FirstOrDefault()
                    ?? throw new InvalidDataException(L.T("Das Shape-Preset enthält keine verwendbare Shape."));
                break;
            case PresetKind.Scene:
                preset.Project = ProjectSerializer.Normalize(preset.Project ?? throw new InvalidDataException(L.T("Das Szenen-Preset ist leer.")), warnings);
                break;
        }

        return preset;
    }

    public static PresetDocument LoadFile(string path, ICollection<string>? warnings = null)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
        {
            throw new InvalidDataException(L.T("Die Preset-Datei ist zu groß."));
        }

        return FromJson(File.ReadAllText(path), warnings);
    }

    public static void SaveFile(PresetDocument preset, string path) =>
        ProjectSerializer.WriteFileAtomic(path, System.Text.Encoding.UTF8.GetBytes(ToJson(preset)));

    /// <summary>Liest nur die Kopfdaten (der Inhalt wird beim Anwenden neu geladen). Defekte Dateien liefern null.</summary>
    public static PresetInfo? ReadInfo(string path, bool builtIn)
    {
        try
        {
            if (new FileInfo(path).Length > MaxBytes)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string Str(string name) => r.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? string.Empty : string.Empty;
            var kind = Enum.TryParse<PresetKind>(Str("kind"), ignoreCase: true, out var k) ? k : PresetKind.Shape;
            var tags = r.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array
                ? t.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList()
                : [];
            var name = Str("name");
            var category = Str("category");

            // Mitgelieferte Presets haben deutsche Kopfdaten als Übersetzungsschlüssel (Suche läuft dann über die Anzeige-Sprache).
            string Tr(string s) => builtIn ? L.T(s) : s;
            return new PresetInfo(
                path,
                string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : Tr(name),
                string.IsNullOrWhiteSpace(category) ? L.T("Eigene") : Tr(category),
                kind,
                [.. tags.Select(Tr)],
                Str("author"),
                Tr(Str("description")),
                builtIn);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Alle Presets aus den Ordnern, sortiert nach Kategorie und Name. Fehlende Ordner werden ignoriert.</summary>
    public static List<PresetInfo> Scan(string? builtInFolder, string? userFolder)
    {
        var result = new List<PresetInfo>();
        foreach (var (folder, builtIn) in new[] { (builtInFolder, true), (userFolder, false) })
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension, SearchOption.AllDirectories))
            {
                if (ReadInfo(file, builtIn) is { } info)
                {
                    result.Add(info);
                }
            }
        }

        return [.. result.OrderBy(p => p.Category, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Dateiname aus einem Preset-Namen (ungültige Zeichen ersetzt, kein Überschreiben).</summary>
    public static string UniqueFileName(string folder, string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string([.. name.Trim().Select(c => invalid.Contains(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c)]);
        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "Preset";
        }

        if (clean.Length > 80)
        {
            clean = clean[..80];
        }

        var path = Path.Combine(folder, clean + Extension);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{clean} ({i}){Extension}");
        }

        return path;
    }
}
