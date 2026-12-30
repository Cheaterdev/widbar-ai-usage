using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

public sealed class TranslationTests
{
    private static string Source(string file) => Path.Combine(AppContext.BaseDirectory, "AppSource", file);

    private static string Placeholders(string s) =>
        string.Join(' ', Regex.Matches(s, @"\{(\d+)[^}]*\}").Select(m => m.Groups[1].Value).Distinct().Order());

    [Fact]
    public void Every_text_has_all_languages_and_the_same_placeholders()
    {
        Assert.NotEmpty(Loc.Table);
        var problems = Loc.Table.SelectMany(kv => kv.Value
            .Where(t => string.IsNullOrWhiteSpace(t) || Placeholders(t) != Placeholders(kv.Key))
            .Select(t => $"{kv.Key} => {t}")).ToList();
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Fact]
    public void Every_text_used_in_the_app_is_translated()
    {
        // L("...") is the UI's shorthand for Loc.T; the log parsers have an unrelated helper of that name.
        var used = Directory.GetFiles(Source(""), "MainPlugin*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\b(?:L|Loc\.T)\(\s*""((?:[^""\\]|\\.)*)""(?=\s*[,)])").Select(m => Regex.Unescape(m.Groups[1].Value)))
            .Distinct().ToList();
        Assert.True(used.Count > 50, $"only {used.Count} texts found: the search no longer matches the code");
        var missing = used.Where(t => t.Any(char.IsLetter) && !Loc.Table.ContainsKey(t)).ToList();
        Assert.True(missing.Count == 0, "Not translated:\n" + string.Join('\n', missing));
    }

    [Fact]
    public void Desktop_tiles_have_all_languages()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Source("BoardElements.json")));
        Assert.Equal(["limits", "services", "pace"], doc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()!));
        foreach (var tile in doc.RootElement.EnumerateArray())
            foreach (var text in new[] { "name", "description" })
                Assert.Equal(["de", "en", "es", "fr", "it", "uk"], tile.GetProperty(text).EnumerateObject()
                    .Where(p => !string.IsNullOrWhiteSpace(p.Value.GetString())).Select(p => p.Name).Order(StringComparer.Ordinal));
    }
}
