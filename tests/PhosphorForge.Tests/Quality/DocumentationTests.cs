using System.Text.RegularExpressions;
using PhosphorForge.Core.Formulas;
using PhosphorForge.Tests.Localization;

namespace PhosphorForge.Tests.Quality;

/// <summary>Die Beispiele im Handbuch müssen funktionieren, und die Dokumente, auf die das Build verweist, existieren.</summary>
public partial class DocumentationTests
{
    [Fact]
    public void Formula_examples_in_the_user_guide_compile()
    {
        var guide = File.ReadAllText(Path.Combine(LocalizationKeys.RepoRoot(), "docs", "USER_GUIDE.md"));
        var section = guide[guide.IndexOf("## 4. Formeln", StringComparison.Ordinal)..guide.IndexOf("## 5.", StringComparison.Ordinal)];
        var formulas = ExampleRow().Matches(section).SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value }).ToList();

        formulas.Should().HaveCountGreaterThanOrEqualTo(8);
        foreach (var f in formulas)
        {
            var result = FormulaCompiler.Compile(f);
            result.Error.Should().BeNull($"„{f}“ aus dem Handbuch muss sich übersetzen lassen");
        }
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/USER_GUIDE.md")]
    [InlineData("docs/ARCHITECTURE.md")]
    [InlineData("assets/PhosphorForge.ico")]
    [InlineData("assets/icon.svg")]
    [InlineData("installer/PhosphorForge.iss")]
    [InlineData("build/publish.ps1")]
    public void Shipped_files_exist(string path) =>
        File.Exists(Path.Combine(LocalizationKeys.RepoRoot(), path)).Should().BeTrue();

    [GeneratedRegex(@"^\|[^|]+\| `([^`]+)` \| `([^`]+)` \|\r?$", RegexOptions.Multiline)]
    private static partial Regex ExampleRow();
}
