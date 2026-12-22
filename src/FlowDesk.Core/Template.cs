using System.Globalization;
using System.Text.RegularExpressions;

namespace FlowDesk.Core;

/// <summary>Replaces {{name}} and {{name|filter}}. Plain replacement in one pass: values are never evaluated again.</summary>
public static partial class Template
{
    public static readonly string[] Filters = ["name", "stem", "ext", "folder", "upper", "lower", "trim", "url", "json"];
    public static readonly string[] BuiltIns = ["today", "time", "desktop", "documents", "downloads"];

    [GeneratedRegex(@"\{\{\s*([\p{L}_][\p{L}\p{Nd}_]*)\s*(?:\|\s*([a-z]+)\s*)?\}\}")]
    private static partial Regex Token();
    [GeneratedRegex(@"^[\p{L}_][\p{L}\p{Nd}_]{0,49}$")]
    private static partial Regex Name();

    public static bool IsName(string name) => Name().IsMatch(name);
    public static IEnumerable<string> FilterNames(string text) => Token().Matches(text).Where(m => m.Groups[2].Success).Select(m => m.Groups[2].Value);

    public static string Fill(string text, IReadOnlyDictionary<string, string> variables) => Token().Replace(text, m =>
    {
        var name = m.Groups[1].Value;
        var value = variables.TryGetValue(name, out var v) ? v : BuiltIn(name) ?? throw new FlowException("error.variableMissing", ("name", name));
        return m.Groups[2].Value switch
        {
            "" => value,
            "name" => Path.GetFileName(value),
            "stem" => Path.GetFileNameWithoutExtension(value),
            "ext" => Path.GetExtension(value).TrimStart('.'),
            "folder" => Path.GetDirectoryName(value) ?? "",
            "upper" => value.ToUpper(CultureInfo.CurrentCulture),
            "lower" => value.ToLower(CultureInfo.CurrentCulture),
            "trim" => value.Trim(),
            "url" => Uri.EscapeDataString(value),
            "json" => System.Text.Json.JsonEncodedText.Encode(value).ToString(),
            var f => throw new FlowException("error.filterUnknown", ("name", f)),
        };
    });

    private static string? BuiltIn(string name) => name switch
    {
        "today" => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        "time" => DateTime.Now.ToString("HH-mm-ss", CultureInfo.InvariantCulture),
        "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        _ => null,
    };
}

public static class Numbers
{
    /// <summary>Accepts 1.5 and 1,5. Thousands separators are refused because they are ambiguous.</summary>
    public static bool TryParse(string text, out decimal value) =>
        decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    public static decimal Parse(string text) => TryParse(text, out var v) ? v : throw new FlowException("error.notNumber", ("value", text));
    public static string Format(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);
}

public static class Condition
{
    public static bool Evaluate(string left, string op, string right)
    {
        const StringComparison Ignore = StringComparison.CurrentCultureIgnoreCase;
        var numeric = Numbers.TryParse(left, out var l) & Numbers.TryParse(right, out var r);
        return op switch
        {
            "equals" => numeric ? l == r : left.Equals(right, Ignore),
            "notEquals" => numeric ? l != r : !left.Equals(right, Ignore),
            "contains" => left.Contains(right, Ignore),
            "startsWith" => left.StartsWith(right, Ignore),
            "endsWith" => left.EndsWith(right, Ignore),
            "greater" => Numbers.Parse(left) > Numbers.Parse(right),
            "less" => Numbers.Parse(left) < Numbers.Parse(right),
            "isEmpty" => string.IsNullOrWhiteSpace(left),
            "isNotEmpty" => !string.IsNullOrWhiteSpace(left),
            "fileExists" => Path.Exists(left),
            "fileMissing" => !Path.Exists(left),
            _ => throw new FlowException("error.operatorUnknown", ("name", op)),
        };
    }
}
