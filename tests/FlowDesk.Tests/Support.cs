using System.Collections.Concurrent;
using System.Text.Json;
using FlowDesk.Core;

namespace FlowDesk.Tests;

/// <summary>Builds a workflow in a readable way: Add(type, props), then Link(from, port, to).</summary>
internal sealed class Flow
{
    public readonly Workflow W = new() { Name = "Test" };
    public Flow() => W.Nodes.Add(new Node { Id = "start", Type = "start" });
    public Flow Add(string id, string type, params (string, string)[] props)
    {
        var n = new Node { Id = id, Type = type, Props = NodeCatalog.Find(type)!.Fields.ToDictionary(f => f.Key, f => f.Default) };
        foreach (var (k, v) in props) n.Props[k] = v;
        W.Nodes.Add(n);
        return this;
    }
    public Flow Link(string from, string port, string to) { W.Edges.Add(new(from, port, to)); return this; }
    /// <summary>Links the given nodes one after another through "out".</summary>
    public Flow Chain(params string[] ids) { for (var i = 1; i < ids.Length; i++) Link(ids[i - 1], "out", ids[i]); return this; }
    public Flow Var(string name, string value) { W.Variables.Add(new(name, value)); return this; }
    public Node this[string id] => W.Nodes.Single(n => n.Id == id);
}

internal sealed class Recorder : IRunObserver
{
    public readonly List<StepResult> Steps = [];
    public Dictionary<string, string> Last = [];
    public Action<string>? OnPaused;
    public void StepStarting(string w, string n, IReadOnlyDictionary<string, string> v) => Last = new(v);
    public void StepFinished(StepResult s) => Steps.Add(s);
    public void Paused(string w, string n, IReadOnlyDictionary<string, string> v) { Last = new(v); OnPaused?.Invoke(n); }
    public void Resumed() { }
    public string Order => string.Join(' ', Steps.Select(s => s.NodeId));
}

internal sealed class FakeHost : IHost
{
    public readonly ConcurrentQueue<(string Name, JsonElement Data)> Events = new();
    public string Clipboard = "";
    public string? FileToPick, SaveTo;
    public Task<string> GetClipboardAsync() => Task.FromResult(Clipboard);
    public Task SetClipboardAsync(string text) { Clipboard = text; return Task.CompletedTask; }
    public void Notify(string title, string text) => Events.Enqueue(("notify", JsonSerializer.SerializeToElement(text)));
    public void Post(string name, object data) => Events.Enqueue((name, JsonSerializer.SerializeToElement(data, Json.Options)));
    public Task<string?> PickFileAsync(string? filter) => Task.FromResult(FileToPick);
    public Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);
    public Task<string?> PickSaveAsync(string name) => Task.FromResult(SaveTo);
    public Task<(int X, int Y)> PickPointAsync() => Task.FromResult((1, 2));
    public void SettingsChanged() { }
    public string Version => "test";
    public string DataFolder => "";
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("flowdesk-test-").FullName;
    public string File(string name, string text = "x")
    {
        var p = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, text);
        return p;
    }
    public string At(string name) => System.IO.Path.Combine(Path, name);
    public string[] All => [.. Directory.EnumerateFileSystemEntries(Path, "*", SearchOption.AllDirectories).Select(f => System.IO.Path.GetRelativePath(Path, f)).Order(StringComparer.Ordinal)];
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

internal static class Run
{
    public static async Task<Recorder> Go(Flow flow, RunMode mode = RunMode.Run, RunControl? control = null, Recorder? rec = null, FakeHost? host = null, CancellationToken stop = default, params Workflow[] others)
    {
        rec ??= new();
        Workflow? Find(string id) => id == flow.W.Id ? flow.W : others.FirstOrDefault(o => o.Id == id);
        Assert.DoesNotContain(Validation.Check(flow.W, Find), p => !p.Warning);
        await new Engine(new Actions(host ?? new(), () => null), Find, rec, control ?? new(), mode).RunAsync(flow.W, null, stop);
        return rec;
    }
}
