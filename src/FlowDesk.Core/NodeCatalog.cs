namespace FlowDesk.Core;

/// <param name="Kind">text, multiline, code, file, folder, number, bool, choice, variable (a name to write to) or workflow.</param>
public sealed record Field(string Key, string Kind, bool Required = true, string Default = "", string[]? Options = null);

/// <param name="Sensitive">Changes files, starts something or acts as the user: needs approval before a real run.</param>
public sealed record NodeDef(string Type, string Family, Field[] Fields, string[] Ports, bool Sensitive = false);

/// <summary>The only list of node types. Palette, inspector, validation, approval and engine all read it.</summary>
public static class NodeCatalog
{
    private static readonly string[] Out = ["out", "error"];
    private static readonly string[] Loop = ["body", "out", "error"];
    private static readonly string[] IfExists = ["rename", "skip", "overwrite", "fail"];
    public static readonly string[] Operators = ["equals", "notEquals", "contains", "startsWith", "endsWith", "greater", "less", "isEmpty", "isNotEmpty", "fileExists", "fileMissing"];

    public static readonly NodeDef[] All =
    [
        new("start", "flow", [], ["out"]),

        new("file.list", "file", [new("folder", "folder"), new("pattern", "text", Default: "*.*"), new("recursive", "bool", Default: "false"), new("into", "variable", Default: "files")], Out),
        new("file.copy", "file", [new("from", "file"), new("to", "folder"), new("ifExists", "choice", Default: "rename", Options: IfExists)], Out, true),
        new("file.move", "file", [new("from", "file"), new("to", "folder"), new("ifExists", "choice", Default: "rename", Options: IfExists)], Out, true),
        new("file.rename", "file", [new("path", "file"), new("name", "text")], Out, true),
        new("file.delete", "file", [new("path", "file")], Out, true),
        new("folder.create", "file", [new("path", "folder")], Out, true),
        new("file.read", "file", [new("path", "file"), new("into", "variable", Default: "text")], Out),
        new("file.write", "file", [new("path", "file"), new("text", "multiline", false), new("mode", "choice", Default: "create", Options: ["create", "append", "overwrite"])], Out, true),

        new("http.request", "web", [new("method", "choice", Default: "GET", Options: Http.Methods), new("url", "text"), new("headers", "multiline", false), new("body", "multiline", false), new("into", "variable", Default: "response")], Out, true),
        new("http.download", "web", [new("url", "text"), new("path", "file"), new("mode", "choice", Default: "create", Options: ["create", "overwrite"])], Out, true),
        new("json.read", "web", [new("json", "multiline", Default: "{{response}}"), new("path", "text"), new("into", "variable", Default: "value")], Out),

        new("app.start", "app", [new("program", "file"), new("arguments", "text", false), new("wait", "bool", Default: "false")], Out, true),
        new("app.close", "app", [new("name", "text"), new("force", "bool", Default: "false")], Out, true),

        new("input.text", "input", [new("text", "multiline")], Out, true),
        new("input.keys", "input", [new("keys", "text", Default: "Ctrl+S")], Out, true),
        new("input.click", "input", [new("x", "number"), new("y", "number"), new("button", "choice", Default: "left", Options: ["left", "right", "double"])], Out, true),
        new("input.move", "input", [new("x", "number"), new("y", "number")], Out, true),

        new("script.powershell", "script", [new("code", "code"), new("into", "variable", false)], Out, true),
        new("script.cmd", "script", [new("code", "code"), new("into", "variable", false)], Out, true),
        new("script.python", "script", [new("code", "code"), new("into", "variable", false)], Out, true),

        new("logic.if", "logic", [new("left", "text", false), new("op", "choice", Default: "equals", Options: Operators), new("right", "text", false)], ["true", "false", "error"]),
        new("logic.repeat", "logic", [new("count", "number", Default: "3"), new("index", "variable", Default: "i")], Loop),
        new("logic.foreach", "logic", [new("items", "multiline", Default: "{{files}}"), new("item", "variable", Default: "file")], Loop),
        new("logic.while", "logic", [new("left", "text", false), new("op", "choice", Default: "less", Options: Operators), new("right", "text", false)], Loop),

        new("var.set", "data", [new("name", "variable", Default: "value"), new("value", "multiline", false)], Out),
        new("var.math", "data", [new("left", "text"), new("op", "choice", Default: "+", Options: ["+", "-", "*", "/"]), new("right", "text"), new("into", "variable", Default: "result")], Out),
        new("clipboard.get", "data", [new("into", "variable", Default: "clipboard")], Out),
        new("clipboard.set", "data", [new("text", "multiline")], Out, true),

        new("wait", "flow", [new("seconds", "number", Default: "1")], Out),
        new("notify", "flow", [new("text", "text")], Out),
        new("flow.call", "flow", [new("workflow", "workflow"), new("inputs", "multiline", false), new("outputs", "text", false)], Out),
    ];

    private static readonly Dictionary<string, NodeDef> ByType = All.ToDictionary(d => d.Type);
    public static NodeDef? Find(string type) => ByType.GetValueOrDefault(type);
}
