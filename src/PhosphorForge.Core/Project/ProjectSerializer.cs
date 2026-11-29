using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.Core.Project;

/// <summary>
/// Lesen und Schreiben von Projekten. Eine .pfproj-Datei ist ein ZIP mit <c>project.json</c> und
/// <c>assets/</c>: eingebettete Daten (SVG-Inhalt, OBJ-Modelle, Freihand-Punkte) liegen als eigene
/// Einträge daneben, damit das JSON lesbar bleibt. Ältere Formatversionen werden beim Laden migriert.
/// </summary>
public static class ProjectSerializer
{
    public const string ProjectEntry = "project.json";
    public const string AssetFolder = "assets/";

    /// <summary>Höchstgröße eines Eintrags beim Entpacken (Schutz vor defekten oder manipulierten Dateien).</summary>
    public const long MaxEntryBytes = 256L * 1024 * 1024;

    private const string AssetMarker = "@asset:";

    /// <summary>Kürzere Daten bleiben im JSON (z. B. Dateiname der Quelle).</summary>
    private const int MinAssetChars = 256;

    private static readonly JsonSerializerOptions Indented = CreateOptions(indented: true);
    private static readonly JsonSerializerOptions Compact = CreateOptions(indented: false);

    public static JsonSerializerOptions CreateOptions(bool indented) => new()
    {
        WriteIndented = indented,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Kompaktes JSON mit eingebetteten Daten (für Undo-Schnappschüsse und Vergleiche).</summary>
    public static string ToJson(ProjectDocument doc, bool indented = false) =>
        JsonSerializer.Serialize(doc, indented ? Indented : Compact);

    /// <summary>JSON lesen (mit Migration und Prüfung). Hinweise zu übersprungenen Teilen landen in <paramref name="warnings"/>.</summary>
    public static ProjectDocument FromJson(string json, ICollection<string>? warnings = null)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(L.F("Die Projektdaten sind beschädigt: {0}", ex.Message), ex);
        }

        if (node is not JsonObject root)
        {
            throw new InvalidDataException(L.T("Die Projektdaten sind beschädigt (kein JSON-Objekt)."));
        }

        return FromNode(root, null, warnings);
    }

    public static void Save(ProjectDocument doc, Stream stream)
    {
        var root = JsonSerializer.SerializeToNode(doc, Compact)!.AsObject();
        var assets = ExtractAssets(root);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        WriteEntry(zip, ProjectEntry, root.ToJsonString(Indented));
        foreach (var (name, content) in assets)
        {
            WriteEntry(zip, name, content);
        }

        if (doc.AudioData is { Length: > 0 } audio && doc.AudioTrack is { } track)
        {
            WriteEntry(zip, AudioEntryName(track.FileName), audio, CompressionLevel.Fastest);
        }
    }

    public static byte[] SaveToBytes(ProjectDocument doc)
    {
        using var ms = new MemoryStream();
        Save(doc, ms);
        return ms.ToArray();
    }

    /// <summary>Speichert über eine Zwischendatei, damit bei einem Absturz die alte Datei erhalten bleibt.</summary>
    public static void SaveFile(ProjectDocument doc, string path) => WriteFileAtomic(path, SaveToBytes(doc));

    /// <summary>Schreibt Bytes über eine Zwischendatei und ersetzt dann das Ziel.</summary>
    public static void WriteFileAtomic(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public static ProjectDocument Load(Stream stream, ICollection<string>? warnings = null)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException(L.T("Die Datei ist kein PhosphorForge-Projekt (kein gültiges ZIP-Archiv)."), ex);
        }

        using (zip)
        {
            var entry = zip.GetEntry(ProjectEntry) ?? throw new InvalidDataException(L.F("Im Projekt fehlt „{0}“.", ProjectEntry));
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(ReadEntry(entry));
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(L.F("„{0}“ ist beschädigt: {1}", ProjectEntry, ex.Message), ex);
            }

            if (node is not JsonObject root)
            {
                throw new InvalidDataException(L.F("„{0}“ ist beschädigt (kein JSON-Objekt).", ProjectEntry));
            }

            var doc = FromNode(root, zip, warnings);
            if (doc.AudioTrack is { } track)
            {
                if (zip.GetEntry(AudioEntryName(track.FileName)) is { } audioEntry)
                {
                    doc.AudioData = ReadEntryBytes(audioEntry);
                }
                else
                {
                    warnings?.Add(L.F("Die Audiodatei „{0}“ fehlt im Projekt.", track.FileName));
                    doc.AudioTrack = null;
                }
            }

            return doc;
        }
    }

    /// <summary>ZIP-Eintrag der Audiodatei (Dateiname ohne Pfadanteile).</summary>
    public static string AudioEntryName(string fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty);
        return $"{AssetFolder}audio/{(string.IsNullOrWhiteSpace(name) ? "audio.bin" : name)}";
    }

    public static ProjectDocument LoadFile(string path, ICollection<string>? warnings = null)
    {
        using var fs = File.OpenRead(path);
        return Load(fs, warnings);
    }

    private static ProjectDocument FromNode(JsonObject root, ZipArchive? zip, ICollection<string>? warnings)
    {
        ProjectMigrations.Apply(root);
        if (zip is not null)
        {
            ResolveAssets(root, zip, warnings);
        }

        ProjectDocument? doc;
        try
        {
            doc = root.Deserialize<ProjectDocument>(Compact);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(L.F("Die Projektdaten passen nicht zum erwarteten Aufbau: {0}", ex.Message), ex);
        }

        return Normalize(doc ?? throw new InvalidDataException(L.T("Die Projektdaten sind leer.")), warnings);
    }

    /// <summary>Fehlende Teile ergänzen, unbekannte Shape- und Effekttypen (z. B. aus neueren Versionen) entfernen.</summary>
    public static ProjectDocument Normalize(ProjectDocument doc, ICollection<string>? warnings = null)
    {
        doc.Name ??= "Unbenannt";
        doc.Scene ??= new Scene();
        doc.Scene.Name ??= "Szene";
        doc.Scene.Render ??= new SceneRenderSettings();
        doc.Scene.Shapes = NormalizeShapes(doc.Scene.Shapes, warnings);
        doc.Signal ??= new SignalSettings();
        doc.Synth ??= new SynthSettings();
        doc.Modulation ??= new ModulationSettings();
        doc.Modulation.Lfos = [.. (doc.Modulation.Lfos ?? []).Where(l => l is not null)];
        doc.Modulation.Macros = [.. (doc.Modulation.Macros ?? []).Where(m => m is not null)];
        doc.Modulation.Routes = [.. (doc.Modulation.Routes ?? []).Where(r => r is not null)];
        doc.Modulation.MidiMappings = [.. (doc.Modulation.MidiMappings ?? []).Where(m => m is not null)];
        doc.MasterEffects = NormalizeEffects(doc.MasterEffects, master: true, "Master", warnings);
        doc.Look ??= new LookSettings();
        doc.Timeline ??= new Timeline.TimelineModel();
        if (doc.AudioTrack is { } track)
        {
            track.FileName ??= string.Empty;
            track.Gain = double.IsFinite(track.Gain) ? Math.Clamp(track.Gain, 0, 2) : 1;
            track.OffsetSeconds = double.IsFinite(track.OffsetSeconds) ? track.OffsetSeconds : 0;
        }

        doc.Timeline.Notes = [.. (doc.Timeline.Notes ?? []).Where(n => n is not null)];
        doc.Timeline.Lanes = [.. (doc.Timeline.Lanes ?? []).Where(l => l is not null)];
        foreach (var lane in doc.Timeline.Lanes)
        {
            lane.Points = [.. (lane.Points ?? []).Where(p => p is not null)];
            lane.Sort();
        }

        return doc;
    }

    public static List<ShapeDefinition> NormalizeShapes(List<ShapeDefinition>? shapes, ICollection<string>? warnings)
    {
        var result = new List<ShapeDefinition>();
        foreach (var s in shapes ?? [])
        {
            if (s is null)
            {
                continue;
            }

            if (!ShapeRegistry.TryGet(s.TypeId ?? string.Empty, out _))
            {
                warnings?.Add(L.F("Shape „{0}“ hat einen unbekannten Typ ({1}) und wurde übersprungen.", s.Name, s.TypeId));
                continue;
            }

            s.Name ??= string.Empty;
            s.Values = new Dictionary<string, double>(s.Values ?? [], StringComparer.Ordinal);
            s.Texts = new Dictionary<string, string>((s.Texts ?? []).Where(kv => kv.Value is not null), StringComparer.Ordinal);
            s.Effects = NormalizeEffects(s.Effects, master: false, s.Name, warnings);
            result.Add(s);
        }

        return result;
    }

    private static List<EffectDefinition> NormalizeEffects(List<EffectDefinition>? effects, bool master, string owner, ICollection<string>? warnings)
    {
        var result = new List<EffectDefinition>();
        foreach (var e in effects ?? [])
        {
            if (e is null)
            {
                continue;
            }

            if (!EffectRegistry.TryGet(e.TypeId ?? string.Empty, out var type) || (master ? !type.ForMaster : !type.ForShapes))
            {
                warnings?.Add(L.F("Effekt „{0}“ ({1}) ist hier nicht verfügbar und wurde übersprungen.", e.TypeId, owner));
                continue;
            }

            e.Values = new Dictionary<string, double>(e.Values ?? [], StringComparer.Ordinal);
            result.Add(e);
        }

        return result;
    }

    /// <summary>Daten-Textparameter (Kind = Data) in eigene ZIP-Einträge auslagern.</summary>
    private static List<(string Name, string Content)> ExtractAssets(JsonObject root)
    {
        var assets = new List<(string, string)>();
        foreach (var shape in Shapes(root))
        {
            if (shape["typeId"]?.GetValue<string>() is not { } typeId || !ShapeRegistry.TryGet(typeId, out var type)
                || shape["texts"] is not JsonObject texts || shape["id"]?.GetValue<string>() is not { } id)
            {
                continue;
            }

            foreach (var p in type.TextParams.Where(p => p.Kind == TextParamKind.Data))
            {
                if (texts[p.Key]?.GetValue<string>() is { Length: >= MinAssetChars } content)
                {
                    var name = $"{AssetFolder}{Guid.Parse(id):N}-{p.Key}.txt";
                    assets.Add((name, content));
                    texts[p.Key] = AssetMarker + name;
                }
            }
        }

        return assets;
    }

    private static void ResolveAssets(JsonObject root, ZipArchive zip, ICollection<string>? warnings)
    {
        foreach (var shape in Shapes(root))
        {
            if (shape["texts"] is not JsonObject texts)
            {
                continue;
            }

            foreach (var (key, value) in texts.ToList())
            {
                if (value is JsonValue v && v.TryGetValue<string>(out var s) && s.StartsWith(AssetMarker, StringComparison.Ordinal))
                {
                    var name = s[AssetMarker.Length..];
                    if (zip.GetEntry(name) is { } entry)
                    {
                        texts[key] = ReadEntry(entry);
                    }
                    else
                    {
                        warnings?.Add(L.F("Eingebettete Datei „{0}“ fehlt im Projekt.", name));
                        texts.Remove(key);
                    }
                }
            }
        }
    }

    private static IEnumerable<JsonObject> Shapes(JsonObject root) =>
        (root["scene"]?["shapes"] as JsonArray ?? []).OfType<JsonObject>();

    private static void WriteEntry(ZipArchive zip, string name, string content) =>
        WriteEntry(zip, name, Encoding.UTF8.GetBytes(content), CompressionLevel.Optimal);

    private static void WriteEntry(ZipArchive zip, string name, byte[] bytes, CompressionLevel level)
    {
        var entry = zip.CreateEntry(name, level);
        using var s = entry.Open();
        s.Write(bytes);
    }

    private static string ReadEntry(ZipArchiveEntry entry)
    {
        var bytes = ReadEntryBytes(entry);
        return Encoding.UTF8.GetString(bytes);
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes)
        {
            throw new InvalidDataException(L.F("„{0}“ ist zu groß ({1} MB).", entry.FullName, entry.Length / (1024 * 1024)));
        }

        using var s = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = s.Read(buffer)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > MaxEntryBytes)
            {
                throw new InvalidDataException(L.F("„{0}“ ist zu groß.", entry.FullName));
            }
        }

        return ms.ToArray();
    }
}

/// <summary>
/// Migrationen auf dem JSON-Baum: Schritt <c>n</c> hebt eine Datei von Version n auf n+1.
/// Neue Schritte werden hier eingetragen, wenn sich das Format ändert.
/// </summary>
public static class ProjectMigrations
{
    private static readonly Dictionary<int, Action<JsonObject>> Steps = [];

    public static int ReadVersion(JsonObject root) =>
        root["formatVersion"] is JsonValue v && v.TryGetValue<int>(out var version) ? version : 1;

    public static void Apply(JsonObject root) => Apply(root, Steps, ProjectDocument.CurrentFormatVersion);

    /// <summary>Wendet die Schritte von der Dateiversion bis <paramref name="target"/> an.</summary>
    public static void Apply(JsonObject root, IReadOnlyDictionary<int, Action<JsonObject>> steps, int target)
    {
        var version = ReadVersion(root);
        if (version > target)
        {
            throw new InvalidDataException(
                L.F("Das Projekt wurde mit einer neueren PhosphorForge-Version gespeichert (Format {0}, unterstützt bis {1}). Bitte das Programm aktualisieren.", version, target));
        }

        if (version < 1)
        {
            throw new InvalidDataException(L.F("Unbekannte Formatversion {0}.", version));
        }

        for (var v = version; v < target; v++)
        {
            if (!steps.TryGetValue(v, out var step))
            {
                throw new InvalidDataException(L.F("Für Formatversion {0} gibt es keine Migration.", v));
            }

            step(root);
            root["formatVersion"] = v + 1;
        }
    }
}
