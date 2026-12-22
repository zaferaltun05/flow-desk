using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using FlowDesk.Core;

namespace FlowDesk.Tests;

public partial class LanguageTests
{
    private static readonly string Src = Path.GetFullPath(Path.Combine(Here(), "..", "..", "src"));
    private static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
    private static Dictionary<string, string> Texts(string language) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Src, "FlowDesk.App", "wwwroot", "i18n", language + ".json")))!;

    [GeneratedRegex(@"""((?:error|check|import)\.[A-Za-z]+)""")] private static partial Regex CodeKey();
    [GeneratedRegex(@"\bt\('([a-z]+\.[A-Za-z0-9.]+)'")] private static partial Regex PageKey();
    [GeneratedRegex(@"(?<!\{)\{(\w+)\}(?!\})")] private static partial Regex Placeholder();

    [Fact]
    public void Both_languages_have_the_same_keys_and_placeholders()
    {
        var (en, tr) = (Texts("en"), Texts("tr"));
        Assert.Empty(en.Keys.Except(tr.Keys));
        Assert.Empty(tr.Keys.Except(en.Keys));
        static string Names(string s) => string.Join(',', Placeholder().Matches(s).Select(m => m.Value).Distinct().Order());
        Assert.All(en, p => Assert.Equal((p.Key, Names(p.Value)), (p.Key, Names(tr[p.Key]))));
        Assert.All(en.Values.Concat(tr.Values), v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }

    [Fact]
    public void Every_text_the_program_uses_exists()
    {
        var needed = new HashSet<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(Src, "FlowDesk.Core"), "*.cs")) needed.UnionWith(CodeKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value));
        foreach (var f in Directory.GetFiles(Path.Combine(Src, "FlowDesk.App", "wwwroot", "js"), "*.js")) needed.UnionWith(PageKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value));
        var en = Texts("en");
        foreach (var d in NodeCatalog.All)
        {
            needed.UnionWith([$"node.{d.Type}", $"do.{d.Type}", $"family.{d.Family}", .. d.Ports.Select(p => $"port.{p}"), .. d.Fields.SelectMany(f => f.Options ?? []).Select(o => $"option.{o}")]);
            foreach (var f in d.Fields) if (!en.ContainsKey($"field.{d.Type}.{f.Key}")) needed.Add($"field.{f.Key}");
        }
        needed.UnionWith(Templates.Names.Select(n => $"template.{n}"));
        needed.UnionWith(Template.Filters.Select(n => $"filter.{n}"));
        Assert.Empty(needed.Except(en.Keys));
    }
}
