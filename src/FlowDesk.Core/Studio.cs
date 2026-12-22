using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace FlowDesk.Core;

/// <summary>What the application window provides.</summary>
public interface IHost : IDesktop
{
    void Post(string name, object data);
    Task<string?> PickFileAsync(string? filter);
    Task<string?> PickFolderAsync();
    Task<string?> PickSaveAsync(string fileName);
    /// <summary>Waits for a moment, then returns the mouse position.</summary>
    Task<(int X, int Y)> PickPointAsync();
    void SettingsChanged();
    string Version { get; }
    string DataFolder { get; }
}

public sealed record SensitiveStep(string Workflow, string NodeId, string Type, Dictionary<string, string> Props);

/// <summary>All operations the interface can call. Contains no window code, so tests use it directly.</summary>
public sealed class Studio : IDisposable
{
    private static readonly Dictionary<string, string> DefaultSettings = new() { ["language"] = "auto", ["theme"] = "auto", ["closeToTray"] = "true", ["python"] = "", ["guideDone"] = "false" };
    private const int MaxQueued = 1000;

    private readonly Store _store;
    private readonly IHost _host;
    private readonly TriggerHost _triggers;
    private readonly ConcurrentDictionary<string, ActiveRun> _active = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<Dictionary<string, string>>> _queued = new();
    private bool _disposed;

    public Studio(Store store, IHost host, TimeProvider? time = null)
    {
        _store = store;
        _host = host;
        _triggers = new TriggerHost(OnTrigger, time);
        foreach (var flow in store.Workflows()) _triggers.Set(flow.Id, flow.Trigger);
    }

    public string Setting(string key) => _store.Setting(key) ?? DefaultSettings.GetValueOrDefault(key) ?? "";
    public bool AnyRunning => !_active.IsEmpty;
    public Task WhenIdle() => Task.WhenAll(_active.Values.Select(a => a.Finished.Task));

    public async Task<object?> CallAsync(string method, JsonElement p)
    {
        string S(string name) => p.GetProperty(name).GetString() ?? "";
        switch (method)
        {
            case "app.state":
                return new
                {
                    _host.Version, _host.DataFolder, Catalog = NodeCatalog.All, Template.Filters, Template.BuiltIns, Templates = Templates.Names,
                    Settings = DefaultSettings.Keys.ToDictionary(k => k, Setting), PythonFound = ProcessRunner.FindPython(Setting("python")),
                };
            case "settings.set":
                if (!DefaultSettings.ContainsKey(S("key"))) throw new FlowException("error.settingUnknown");
                _store.SetSetting(S("key"), S("value"));
                _host.SettingsChanged();
                return new { PythonFound = ProcessRunner.FindPython(Setting("python")) };

            case "flows.list": return List();
            case "flows.get": return Get(S("id"));
            case "flows.create":
                var created = new Workflow { Name = S("name"), Nodes = [new() { Type = "start", X = 60, Y = 160 }] };
                _store.Save(created);
                return created;
            case "flows.template":
                var made = Templates.Create(S("name"), S("language") == "tr");
                _store.Save(made);
                return made;
            case "flows.duplicate":
                var copy = Json.Read<Workflow>(Json.Write(Get(S("id"))));
                copy.Id = Ids.New();
                copy.Name = S("name");
                copy.Trigger.Enabled = false;
                _store.Save(copy);
                return copy;
            case "flows.save": return Save(p.GetProperty("workflow").Deserialize<Workflow>(Json.Options)!);
            case "flows.delete":
                if (_active.ContainsKey(S("id"))) throw new FlowException("error.running");
                _triggers.Remove(S("id"));
                _store.DeleteWorkflow(S("id"));
                return null;
            case "flows.trigger":
                var flow = Get(S("id"));
                flow.Trigger.Enabled = p.GetProperty("enabled").GetBoolean();
                if (flow.Trigger.Enabled && Validation.Check(flow, _store.Workflow).FirstOrDefault(x => !x.Warning) is { } bad) throw new FlowException(bad.Message.Key, [.. bad.Message.Args.Select(a => (a.Key, a.Value))]);
                _store.Save(flow);
                _triggers.Set(flow.Id, flow.Trigger);
                return NeedsApproval(flow);

            case "run.start": return Start(Get(S("id")), S("mode") == "dry" ? RunMode.Dry : RunMode.Run, p.TryGetProperty("step", out var s) && s.GetBoolean());
            case "run.approve":
                var target = Get(S("id"));
                // The hash proves that the user approved exactly the content that is stored now.
                if (ContentHash.Of(target, _store.Workflow) != S("hash")) throw new FlowException("error.approvalStale");
                _store.Approve(target.Id, S("hash"));
                return null;
            case "run.control": Control(S("id"), S("action")); return null;
            case "run.stopAll": StopAll(); return null;

            case "history.runs": return _store.Runs(p.TryGetProperty("id", out var w) ? w.GetString() : null);
            case "history.steps": return _store.Steps(S("run"));
            case "history.clear": _store.ClearHistory(); return null;

            case "pick.file": return await _host.PickFileAsync(null);
            case "pick.folder": return await _host.PickFolderAsync();
            case "pick.point": var (x, y) = await _host.PickPointAsync(); return new { x, y };
            case "file.export":
                var export = Get(S("id"));
                var name = string.Concat(export.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                if (await _host.PickSaveAsync(name + ".flowdesk.json") is not { } path) return null;
                await File.WriteAllTextAsync(path, Transfer.Export(export, _store.Workflow));
                return path;
            case "file.import":
                if (await _host.PickFileAsync("flow") is not { } source) return null;
                if (new FileInfo(source).Length > Transfer.MaxBytes) throw new FlowException("import.invalid");
                return ImportText(await File.ReadAllTextAsync(source));
            default: throw new FlowException("error.methodUnknown", ("name", method));
        }
    }

    public Workflow ImportText(string json)
    {
        var flows = Transfer.Import(json);
        foreach (var f in flows) _store.Save(f);
        return flows[0];
    }

    private Workflow Get(string id) => _store.Workflow(id) ?? throw new FlowException("check.workflowMissing");

    private object List()
    {
        var runs = _store.Runs(null, 1000).GroupBy(r => r.WorkflowId).ToDictionary(g => g.Key, g => g.First());
        return _store.Workflows().Select(f => new
        {
            f.Id, f.Name, f.Description, Steps = f.Nodes.Count - 1, f.Trigger, NextRun = _triggers.NextRun(f.Id),
            LastRun = runs.GetValueOrDefault(f.Id), Running = _active.ContainsKey(f.Id),
            Problems = Validation.Check(f, _store.Workflow).Count(x => !x.Warning),
        });
    }

    private object Save(Workflow flow)
    {
        if (_active.ContainsKey(flow.Id)) throw new FlowException("error.running");
        if (flow.Nodes.Count > Validation.MaxNodes) throw new FlowException("check.tooMany", ("max", $"{Validation.MaxNodes}"));
        // A workflow with problems can be saved as a draft, but its trigger stays off.
        var problems = Validation.Check(flow, _store.Workflow);
        var switchedOff = flow.Trigger.Enabled && problems.Any(x => !x.Warning);
        if (switchedOff) flow.Trigger.Enabled = false;
        _store.Save(flow);
        _triggers.Set(flow.Id, flow.Trigger);
        return new { Problems = problems, TriggerOff = switchedOff, Approval = NeedsApproval(flow) };
    }

    /// <summary>Null when the workflow is harmless or its exact content was approved; otherwise what to show the user.</summary>
    private object? NeedsApproval(Workflow flow)
    {
        var steps = Sensitive(flow);
        var hash = ContentHash.Of(flow, _store.Workflow);
        return steps.Count == 0 || _store.Approval(flow.Id) == hash ? null : new { flow.Id, Hash = hash, Steps = steps };
    }

    private List<SensitiveStep> Sensitive(Workflow root)
    {
        var list = new List<SensitiveStep>();
        var seen = new HashSet<string>();
        var queue = new Queue<Workflow>([root]);
        while (queue.TryDequeue(out var flow))
        {
            if (!seen.Add(flow.Id)) continue;
            foreach (var n in flow.Nodes)
            {
                if (NodeCatalog.Find(n.Type)?.Sensitive == true) list.Add(new(flow.Name, n.Id, n.Type, n.Props));
                if (n.Type == "flow.call" && _store.Workflow(n.Prop("workflow")) is { } child) queue.Enqueue(child);
            }
        }
        return list;
    }

    private object Start(Workflow flow, RunMode mode, bool step, string trigger = "manual", Dictionary<string, string>? input = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var problems = Validation.Check(flow, _store.Workflow).Where(x => !x.Warning).ToList();
        if (problems.Count > 0) return new { Problems = problems };
        if (mode == RunMode.Run && NeedsApproval(flow) is { } approval) return new { Approval = approval };

        var run = new ActiveRun(this, flow, mode, trigger, new RunControl(step, trigger != "manual"));
        if (!_active.TryAdd(flow.Id, run)) throw new FlowException("error.running");
        _store.StartRun(new(run.Id, flow.Id, flow.Name, mode == RunMode.Dry ? "dry" : "run", trigger, DateTimeOffset.UtcNow, 0, "running", null, 0));
        _host.Post("run.started", new { run.Id, Workflow = flow.Id, Mode = mode });
        _ = Task.Run(() => run.ExecuteAsync(input));
        return new { RunId = run.Id };
    }

    private void OnTrigger(string id, Dictionary<string, string> input)
    {
        if (_disposed || _store.Workflow(id) is not { } flow) return;
        var kind = flow.Trigger.Kind == "file" ? "file" : "schedule";
        if (_active.ContainsKey(id))
        {
            // A missed schedule is skipped; a file is not, because nobody would notice it.
            if (kind == "file" && _queued.GetOrAdd(id, _ => new()) is { Count: < MaxQueued } queue) queue.Enqueue(input);
            return;
        }
        Message? refused = null;
        try
        {
            var result = JsonSerializer.SerializeToElement(Start(flow, RunMode.Run, false, kind, input), Json.Options);
            if (result.TryGetProperty("approval", out _)) refused = Message.Of("error.approvalNeeded");
            else if (result.TryGetProperty("problems", out _)) refused = Message.Of("error.invalid");
        }
        catch (FlowException ex) { refused = ex.Info; }
        if (refused is null) return;
        var run = Ids.New();
        _store.StartRun(new(run, flow.Id, flow.Name, "run", kind, DateTimeOffset.UtcNow, 0, "running", null, 0));
        _store.EndRun(run, 0, "failed", refused, 0);
        _host.Post("run.refused", new { Workflow = id, flow.Name, Error = refused });
    }

    private void Control(string id, string action)
    {
        if (!_active.TryGetValue(id, out var run)) return;
        switch (action)
        {
            case "pause": run.Control.Pause(); break;
            case "resume": run.Control.Resume(); break;
            case "step": run.Control.Step(); break;
            case "stop": run.Stop.Cancel(); break;
        }
    }

    public void StopAll() { _queued.Clear(); foreach (var r in _active.Values) r.Stop.Cancel(); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _triggers.Dispose();
        StopAll();
        WhenIdle().Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>One run: collects steps, writes them in batches and tells the interface at most ten times a second.</summary>
    private sealed class ActiveRun(Studio studio, Workflow flow, RunMode mode, string trigger, RunControl control) : IRunObserver
    {
        private const int StoredOutput = 20_000, ShownOutput = 2_000, ShownVariable = 500;
        public string Id { get; } = Ids.New();
        public RunControl Control { get; } = control;
        public CancellationTokenSource Stop { get; } = new();
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly List<StepResult> _unsaved = [], _unsent = [];
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastSend = -1000;
        private int _steps, _skipped;

        public async Task ExecuteAsync(Dictionary<string, string>? input)
        {
            var status = "succeeded";
            Message? error = null;
            try
            {
                var actions = new Actions(studio._host, () => studio.Setting("python"));
                await new Engine(actions, studio._store.Workflow, this, Control, mode).RunAsync(flow, input, Stop.Token);
            }
            catch (OperationCanceledException) { status = "stopped"; }
            catch (RunFailedException ex) { status = "failed"; error = ex.Error; }
            catch (BudgetException ex) { status = "failed"; error = ex.Info; }
            catch (Exception ex) { status = "failed"; error = Message.Of("error.system", ("detail", ex.Message)); }
            try
            {
                Flush(null, null, true);
                studio._store.EndRun(Id, _clock.ElapsedMilliseconds, status, error, _steps);
                studio._store.Prune();
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) { error ??= Message.Of("error.history", ("detail", ex.Message)); }
            studio._active.TryRemove(flow.Id, out _);
            studio._host.Post("run.ended", new { Id, Workflow = flow.Id, flow.Name, Status = status, Error = error, DurationMs = _clock.ElapsedMilliseconds, Steps = _steps, Trigger = trigger, Mode = mode });
            Finished.TrySetResult();
            if (!studio._disposed && studio._queued.TryGetValue(flow.Id, out var queue) && queue.TryDequeue(out var next)) studio.OnTrigger(flow.Id, next);
        }

        public void StepStarting(string workflowId, string nodeId, IReadOnlyDictionary<string, string> variables)
        {
            if (_clock.ElapsedMilliseconds - _lastSend >= 100) Flush(nodeId, variables, false);
        }

        public void StepFinished(StepResult step)
        {
            _steps++;
            var output = flow.KeepOutput ? step.Output : "";
            if (_steps <= RunBudget.MaxStoredSteps) _unsaved.Add(step with { Output = Cut(output, StoredOutput) });
            if (_unsent.Count < 200) _unsent.Add(step with { Output = Cut(step.Output, ShownOutput) }); else _skipped++;
        }

        public void Paused(string workflowId, string nodeId, IReadOnlyDictionary<string, string> variables)
        {
            Flush(nodeId, variables, true);
            studio._host.Post("run.paused", new { Id, Workflow = flow.Id, In = workflowId, Node = nodeId });
        }

        public void Resumed() => studio._host.Post("run.resumed", new { Id, Workflow = flow.Id });

        private void Flush(string? node, IReadOnlyDictionary<string, string>? variables, bool save)
        {
            _lastSend = _clock.ElapsedMilliseconds;
            studio._host.Post("run.progress", new
            {
                Id, Workflow = flow.Id, Node = node, Steps = _unsent.ToArray(), Skipped = _skipped, Total = _steps,
                Variables = variables?.ToDictionary(v => v.Key, v => Cut(v.Value, ShownVariable)),
            });
            _unsent.Clear();
            _skipped = 0;
            if (!save && _unsaved.Count < 500) return;
            studio._store.AddSteps(Id, _unsaved);
            _unsaved.Clear();
        }

        private static string Cut(string s, int max) => s.Length > max ? s[..max] + "…" : s;
    }
}
