using System.Net;
using System.Text.RegularExpressions;
using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Localization;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Rendering;

namespace PhosphorForge.Tests.Localization;

/// <summary>Sammelt alle übersetzbaren Texte: aus dem Quelltext (L.T/L.F, {l:Tr '…'}) und aus den Registern.</summary>
public static partial class LocalizationKeys
{
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PhosphorForge.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("PhosphorForge.sln nicht gefunden.");
    }

    public static SortedSet<string> Collect()
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        var src = Path.Combine(RepoRoot(), "src");
        foreach (var file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            if (file.EndsWith(".cs", StringComparison.Ordinal))
            {
                foreach (Match m in CallRegex().Matches(File.ReadAllText(file)))
                {
                    keys.Add(UnescapeCs(m.Groups[1].Value));
                }
            }
            else if (file.EndsWith(".xaml", StringComparison.Ordinal))
            {
                foreach (Match m in XamlRegex().Matches(File.ReadAllText(file)))
                {
                    keys.Add(WebUtility.HtmlDecode(m.Groups[1].Value.Replace("\\'", "'").Replace("\\\\", "\\")));
                }
            }
        }

        foreach (var t in ShapeRegistry.All)
        {
            keys.Add(t.DisplayName);
            AddParams(keys, t.AllParams);
            foreach (var p in t.TextParams)
            {
                keys.Add(p.DisplayName);
            }
        }

        foreach (var e in EffectRegistry.All)
        {
            keys.Add(e.DisplayName);
            keys.Add(e.Description);
            AddParams(keys, e.Params);
        }

        foreach (var look in PhosphorLook.BuiltIn.Append(PhosphorLook.Custom(1, 1, 1)))
        {
            keys.Add(look.DisplayName);
        }

        // Mitgelieferte Presets (Kopfdaten) und Demo-Projekte (Dateinamen) werden ebenfalls übersetzt.
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "presets"), "*.pfpreset", SearchOption.AllDirectories))
        {
            var info = PresetSerializer.ReadInfo(file, builtIn: false) ?? throw new InvalidDataException(file);
            keys.Add(info.Name);
            keys.Add(info.Category);
            keys.Add(info.Description);
            keys.UnionWith(info.Tags);
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "demos"), "*.pfproj"))
        {
            keys.Add(Path.GetFileNameWithoutExtension(file));
        }

        keys.Remove(string.Empty);
        return keys;
    }

    private static void AddParams(SortedSet<string> keys, IEnumerable<ParamDescriptor> ps)
    {
        foreach (var p in ps)
        {
            keys.Add(p.DisplayName);
            keys.Add(p.Group);
            foreach (var c in p.Choices ?? [])
            {
                keys.Add(c);
            }
        }
    }

    private static string UnescapeCs(string s) => Regex.Unescape(s.Replace("\\\"", "\""));

    /// <summary>Platzhalter-Nummern einer Formatvorlage.</summary>
    public static SortedSet<int> Placeholders(string s) =>
        [.. PlaceholderRegex().Matches(s.Replace("{{", string.Empty).Replace("}}", string.Empty)).Select(m => int.Parse(m.Groups[1].Value))];

    [GeneratedRegex("""\bL\.[TF]\(\s*"((?:[^"\\]|\\.)*)"\s*[,)]""")]
    private static partial Regex CallRegex();

    [GeneratedRegex("""\{l:Tr '((?:[^'\\]|\\.)*)'\}""")]
    private static partial Regex XamlRegex();

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex PlaceholderRegex();
}

[CollectionDefinition("Sprache", DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection("Sprache")]
public class LocalizationTests
{
    [Fact]
    public void Every_text_has_an_english_translation()
    {
        var missing = LocalizationKeys.Collect().Where(k => !L.EnglishStrings.ContainsKey(k)).ToList();
        missing.Should().BeEmpty("jeder sichtbare Text braucht einen englischen Eintrag in Localization/English.json");
    }

    [Fact]
    public void Translation_table_has_no_stale_or_empty_entries()
    {
        var keys = LocalizationKeys.Collect();
        L.EnglishStrings.Keys.Where(k => !keys.Contains(k)).Should().BeEmpty("unbenutzte Einträge sollen entfernt werden");
        L.EnglishStrings.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Should().BeEmpty();
    }

    [Fact]
    public void Format_placeholders_match()
    {
        foreach (var (de, en) in L.EnglishStrings)
        {
            LocalizationKeys.Placeholders(en).Should().BeEquivalentTo(LocalizationKeys.Placeholders(de), $"Platzhalter in „{de}“");
            de.Count(c => c == '_').Should().Be(en.Count(c => c == '_'), $"Zugriffstaste in „{de}“");
        }
    }

    [Fact]
    public void Switching_language_translates_and_falls_back_to_german()
    {
        try
        {
            L.SetLanguage(L.English);
            L.T("Speichern").Should().Be("Save");
            L.F("Kanal {0}", 3).Should().Be("Channel 3");
            L.T("gibt es nicht").Should().Be("gibt es nicht");
            L.SetLanguage(L.German);
            L.T("Speichern").Should().Be("Speichern");
        }
        finally
        {
            L.SetLanguage(L.German);
        }
    }
}
