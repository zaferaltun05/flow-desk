using System.Diagnostics;

namespace FlowDesk.Core;

public sealed record ActionResult(string Port, string Output, Dictionary<string, string> Set)
{
    public static ActionResult Done(string output = "") => new("out", output, []);
    public static ActionResult Store(string name, string value) => new("out", value, name.Length > 0 ? new() { [name] = value } : []);
}

/// <summary>Performs one node. In a dry run it checks what can be checked and changes nothing.</summary>
public sealed class Actions(IDesktop desktop, Func<string?> pythonPath)
{
    /// <summary>Stands for a value that a dry run cannot know.</summary>
    public const string Unknown = "‹?›";

    /// <summary>One sentence for preview, console and history, as key plus values. Request headers and bodies may hold keys, so they are left out.</summary>
    public static Message Describe(Node node, IReadOnlyDictionary<string, string> values) =>
        new($"do.{node.Type}", values.Where(p => !(node.Type == "http.request" && p.Key is "headers" or "body")).ToDictionary(p => p.Key, p => p.Value.Length > 300 ? p.Value[..300] + "…" : p.Value));

    /// <summary>Paths that earlier steps of this dry run would have created.</summary>
    private readonly HashSet<string> _planned = new(StringComparer.OrdinalIgnoreCase);

    public async Task<ActionResult> RunAsync(Node node, Dictionary<string, string> p, IReadOnlyDictionary<string, string> vars, RunMode mode, CancellationToken stop)
    {
        if (mode == RunMode.Run) return await PerformAsync(node, p, vars, false, stop);
        if (node.Type != "var.set" && p.Values.Any(v => v.Contains(Unknown))) return Guess(node, p);
        try
        {
            var result = await PerformAsync(node, p, vars, true, stop);
            if (result.Set.GetValueOrDefault("lastPath") is { Length: > 0 } path) _planned.Add(path);
            return result;
        }
        catch (FlowException ex) when (ex.Info.Key is "error.fileMissing" or "error.folderMissingAt" && _planned.Any(x => ex.Info.Args["path"].StartsWith(x, StringComparison.OrdinalIgnoreCase)))
        {
            return Guess(node, p);
        }
    }

    private static ActionResult Guess(Node node, Dictionary<string, string> p) => node.Type switch
    {
        "logic.if" => new("true", Unknown, []),
        "file.copy" or "file.move" or "file.rename" or "file.write" or "folder.create" or "http.download" => ActionResult.Store("lastPath", Unknown),
        "file.list" => new("out", Unknown, new() { [p["into"]] = Unknown, [p["into"] + "_count"] = Unknown }),
        _ => ActionResult.Store(p.GetValueOrDefault("into") ?? "", Unknown),
    };

    private async Task<ActionResult> PerformAsync(Node node, Dictionary<string, string> p, IReadOnlyDictionary<string, string> vars, bool dry, CancellationToken stop)
    {
        switch (node.Type)
        {
            case "file.list":
                var files = await Task.Run(() => FileOps.List(p["folder"], p["pattern"], p["recursive"] == "true"), stop);
                return new("out", string.Join('\n', files), new() { [p["into"]] = string.Join('\n', files), [p["into"] + "_count"] = $"{files.Count}" });
            case "file.copy":
                return ActionResult.Store("lastPath", (dry ? FileOps.Target(p["from"], p["to"], p["ifExists"]) : await FileOps.CopyAsync(p["from"], p["to"], p["ifExists"], stop)) ?? "");
            case "file.move":
                if (dry) FileOps.RefuseProtected(p["from"]);
                return ActionResult.Store("lastPath", (dry ? FileOps.Target(p["from"], p["to"], p["ifExists"]) : await FileOps.MoveAsync(p["from"], p["to"], p["ifExists"], stop)) ?? "");
            case "file.rename":
                return ActionResult.Store("lastPath", dry ? FileOps.RenameTarget(p["path"], p["name"]) : FileOps.Rename(p["path"], p["name"]));
            case "file.delete":
                if (dry) FileOps.CheckDelete(p["path"]); else await Task.Run(() => FileOps.Recycle(p["path"]), stop);
                return ActionResult.Done(FileOps.Full(p["path"]));
            case "folder.create":
                var folder = FileOps.Full(p["path"]);
                if (!dry) Directory.CreateDirectory(folder);
                return ActionResult.Store("lastPath", folder);
            case "file.read":
                return ActionResult.Store(p["into"], await FileOps.ReadAsync(p["path"], stop));
            case "file.write":
                if (dry) FileOps.CheckWrite(p["path"], p["mode"]); else await FileOps.WriteAsync(p["path"], p["text"], p["mode"], stop);
                return ActionResult.Store("lastPath", FileOps.Full(p["path"]));

            case "http.request":
                var headers = Http.Headers(p["headers"], vars);
                Http.Address(p["url"]);
                if (dry) return new("out", "", new() { [p["into"]] = Unknown, [p["into"] + "_status"] = Unknown });
                var reply = await Http.SendAsync(p["method"], p["url"], headers, p["body"], stop);
                return new("out", reply.Body, new() { [p["into"]] = reply.Body, [p["into"] + "_status"] = $"{reply.Status}" });
            case "http.download":
                if (dry) { Http.Address(p["url"]); FileOps.CheckWrite(p["path"], p["mode"]); } else await Http.DownloadAsync(p["url"], p["path"], p["mode"], stop);
                return ActionResult.Store("lastPath", FileOps.Full(p["path"]));
            case "json.read": return ActionResult.Store(p["into"], JsonPath.Read(p["json"], p["path"]));

            case "app.start": return await StartAsync(p, vars, dry, stop);
            case "app.close": return ActionResult.Done($"{await CloseAsync(p["name"], p["force"] == "true", dry, stop)}");

            case "input.text": if (!dry) await DesktopInput.TypeAsync(p["text"], stop); return ActionResult.Done();
            case "input.keys": DesktopInput.ParseShortcut(p["keys"]); if (!dry) DesktopInput.Press(p["keys"]); return ActionResult.Done();
            case "input.click": { var (x, y) = Point(p); if (!dry) DesktopInput.Click(x, y, p["button"]); return ActionResult.Done(); }
            case "input.move": { var (x, y) = Point(p); if (!dry) DesktopInput.Move(x, y); return ActionResult.Done(); }

            case "script.powershell" or "script.cmd" or "script.python":
                if (dry) return new("out", "", p["into"].Length > 0 ? new() { [p["into"]] = Unknown } : []);
                var result = await ProcessRunner.ScriptAsync(node.Type[7..], p["code"], vars, pythonPath(), stop);
                if (result.ExitCode != 0) throw new FlowException("error.exitCode", ("code", $"{result.ExitCode}"), ("detail", Tail(result.Text)));
                return ActionResult.Store(p["into"], result.Text);

            case "logic.if": return new(Condition.Evaluate(p["left"], p["op"], p["right"]) ? "true" : "false", "", []);
            case "var.set": return ActionResult.Store(p["name"], p["value"]);
            case "var.math": return ActionResult.Store(p["into"], Math(p["left"], p["op"], p["right"]));
            case "clipboard.get": return ActionResult.Store(p["into"], dry ? Unknown : await desktop.GetClipboardAsync());
            case "clipboard.set": if (!dry) await desktop.SetClipboardAsync(p["text"]); return ActionResult.Done();
            case "wait":
                var seconds = Numbers.Parse(p["seconds"]);
                if (seconds is < 0 or > 86_400) throw new FlowException("error.notNumber", ("value", p["seconds"]));
                if (!dry) await Task.Delay(TimeSpan.FromSeconds((double)seconds), stop);
                return ActionResult.Done();
            case "notify": if (!dry) desktop.Notify("FlowDesk", p["text"]); return ActionResult.Done(p["text"]);
            default: throw new FlowException("check.typeUnknown", ("type", node.Type));
        }
    }

    private static string Tail(string text) => text.Length > 500 ? "…" + text[^500..] : text;

    private static (int X, int Y) Point(Dictionary<string, string> p) => ((int)Numbers.Parse(p["x"]), (int)Numbers.Parse(p["y"]));

    private static string Math(string left, string op, string right)
    {
        decimal l = Numbers.Parse(left), r = Numbers.Parse(right);
        if (op == "/" && r == 0) throw new FlowException("error.divideByZero");
        return Numbers.Format(op switch { "+" => l + r, "-" => l - r, "*" => l * r, _ => l / r });
    }

    private static async Task<ActionResult> StartAsync(Dictionary<string, string> p, IReadOnlyDictionary<string, string> vars, bool dry, CancellationToken stop)
    {
        var program = p["program"].Trim().Trim('"');
        if (Path.IsPathFullyQualified(program) ? !Path.Exists(program) : program.IndexOfAny(['\\', '/', ':']) >= 0)
            throw new FlowException("error.programMissing", ("path", program));
        var args = ProcessRunner.SplitArguments(p["arguments"]).Select(a => Template.Fill(a, vars)).ToList();
        // cmd.exe reads batch arguments a second time, where & and % in a value would act as commands.
        if (Path.GetExtension(program).ToLowerInvariant() is ".cmd" or ".bat" && args.Any(a => a.IndexOfAny(['&', '|', '<', '>', '^', '%', '!', '"', '\n']) >= 0))
            throw new FlowException("error.batchArguments");
        if (dry) return ActionResult.Done();
        if (p["wait"] == "true")
        {
            var info = new ProcessStartInfo(program);
            foreach (var a in args) info.ArgumentList.Add(a);
            var result = await ProcessRunner.RunAsync(info, stop);
            return result.ExitCode == 0 ? ActionResult.Done(result.Text) : throw new FlowException("error.exitCode", ("code", $"{result.ExitCode}"), ("detail", Tail(result.Text)));
        }
        // The shell opens documents and folders with their own program. It is never given an unusual verb.
        var start = new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = Path.IsPathFullyQualified(program) ? Path.GetDirectoryName(program)! : "" };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var started = Process.Start(start);
        return ActionResult.Done();
    }

    private static readonly HashSet<string> NeverClose = new(["csrss", "wininit", "winlogon", "services", "lsass", "smss", "svchost", "dwm", "explorer", "system", "registry", "idle", "flowdesk"], StringComparer.OrdinalIgnoreCase);

    private static async Task<int> CloseAsync(string name, bool force, bool dry, CancellationToken stop)
    {
        name = Path.GetFileNameWithoutExtension(name.Trim());
        if (name.Length == 0 || NeverClose.Contains(name)) throw new FlowException("error.closeRefused", ("name", name));
        using var self = Process.GetCurrentProcess();
        var found = Process.GetProcessesByName(name).Where(x => x.SessionId == self.SessionId).ToList();
        try
        {
            if (dry) return found.Count;
            foreach (var x in found)
            {
                if (x.HasExited) continue;
                if (!x.CloseMainWindow() && !force) throw new FlowException("error.closeNoWindow", ("name", name));
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
                wait.CancelAfter(5000);
                try { await x.WaitForExitAsync(wait.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    if (!force) throw new FlowException("error.closeStillOpen", ("name", name));
                    x.Kill();
                }
            }
            return found.Count;
        }
        finally { foreach (var x in found) x.Dispose(); }
    }
}
