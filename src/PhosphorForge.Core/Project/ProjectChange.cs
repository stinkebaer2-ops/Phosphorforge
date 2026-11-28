using System.Text.Json.Nodes;

namespace PhosphorForge.Core.Project;

/// <summary>Beschreibt kurz, was sich zwischen zwei Projektständen geändert hat (für „Rückgängig: …“).</summary>
public static class ProjectChange
{
    private static readonly (string Key, string Name)[] Sections =
    [
        ("name", "Projektname"),
        ("scene", "Szene"),
        ("signal", "Signal"),
        ("synth", "Synth"),
        ("modulation", "Modulation"),
        ("masterEffects", "Master-Effekte"),
        ("look", "Look"),
        ("timeline", "Timeline"),
    ];

    public static string Describe(string beforeJson, string afterJson)
    {
        JsonObject? a, b;
        try
        {
            a = JsonNode.Parse(beforeJson) as JsonObject;
            b = JsonNode.Parse(afterJson) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return "Änderung";
        }

        if (a is null || b is null)
        {
            return "Änderung";
        }

        var changed = Sections.Where(s => !JsonNode.DeepEquals(a[s.Key], b[s.Key])).ToList();
        if (changed.Count != 1)
        {
            return changed.Count == 0 ? "Änderung" : string.Join(", ", changed.Select(c => c.Name));
        }

        return changed[0].Key == "scene" ? DescribeScene(a["scene"] as JsonObject, b["scene"] as JsonObject) : changed[0].Name;
    }

    private static string DescribeScene(JsonObject? a, JsonObject? b)
    {
        var sa = (a?["shapes"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var sb = (b?["shapes"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        static string Id(JsonObject s) => s["id"]?.ToString() ?? string.Empty;
        static string Name(JsonObject s) => s["name"]?.ToString() is { Length: > 0 } n ? $"„{n}“" : "Shape";

        if (sb.Count > sa.Count && sb.FirstOrDefault(s => sa.All(o => Id(o) != Id(s))) is { } added)
        {
            return $"{Name(added)} hinzugefügt";
        }

        if (sa.Count > sb.Count && sa.FirstOrDefault(s => sb.All(o => Id(o) != Id(s))) is { } removed)
        {
            return $"{Name(removed)} gelöscht";
        }

        if (sa.Count == sb.Count && sa.Select(Id).SequenceEqual(sb.Select(Id)))
        {
            var diff = sb.Where((s, i) => !JsonNode.DeepEquals(s, sa[i])).ToList();
            if (diff.Count == 1)
            {
                return $"{Name(diff[0])} geändert";
            }
        }
        else if (sa.Count == sb.Count)
        {
            return "Reihenfolge der Shapes";
        }

        return "Szene";
    }
}
