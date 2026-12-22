using System.Diagnostics;

namespace FlowDesk.Core;

public enum RunMode { Run, Dry }
public enum RunStatus { Running, Paused, Succeeded, Failed, Stopped }

public sealed record StepResult(int Index, string WorkflowId, string NodeId, string Type, Message Summary, string Status, int Attempt, long DurationMs, string Output, Message? Error);

/// <summary>What the engine tells the outside while it runs. Called from the run's own task.</summary>
public interface IRunObserver
{
    void StepStarting(string workflowId, string nodeId, IReadOnlyDictionary<string, string> variables);
    void StepFinished(StepResult step);
    void Paused(string workflowId, string nodeId, IReadOnlyDictionary<string, string> variables);
    void Resumed();
}

/// <summary>Limits shared by a run and every workflow it calls.</summary>
public sealed class RunBudget(Limits limits)
{
    public const int MaxDepth = 20;
    public const int MaxStoredSteps = 5_000;
    private readonly long _deadline = Stopwatch.GetTimestamp() + (long)(limits.MaxMinutes * 60d * Stopwatch.Frequency);
    public int Steps { get; private set; }
    public TimeSpan Left => TimeSpan.FromSeconds(Math.Max(0, (_deadline - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency));

    public void Spend()
    {
        if (++Steps > limits.MaxSteps) throw new BudgetException("error.stepLimit", ("max", $"{limits.MaxSteps}"));
        if (Left == TimeSpan.Zero) throw new BudgetException("error.timeLimit", ("max", $"{limits.MaxMinutes}"));
    }
}

/// <summary>A limit was reached. Unlike other errors it never goes to an error branch.</summary>
public sealed class BudgetException(string key, params (string Name, string Value)[] args) : Exception(key)
{
    public Message Info { get; } = Core.Message.Of(key, args);
}

/// <summary>Pause, resume, single step and breakpoints for one run.</summary>
public sealed class RunControl(bool stepFromStart = false, bool ignoreBreakpoints = false)
{
    private readonly Lock _gate = new();
    private TaskCompletionSource? _waiting;
    private bool _pauseNext = stepFromStart;

    public void Pause() { lock (_gate) _pauseNext = true; }
    public void Resume() => Release(false);
    public void Step() => Release(true);

    private void Release(bool pauseAgain)
    {
        TaskCompletionSource? waiting;
        lock (_gate) { _pauseNext = pauseAgain; waiting = _waiting; _waiting = null; }
        waiting?.TrySetResult();
    }

    internal async Task GateAsync(bool breakpoint, Action paused, Action resumed, CancellationToken stop)
    {
        Task wait;
        lock (_gate)
        {
            if (!_pauseNext && (!breakpoint || ignoreBreakpoints)) return;
            _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
            wait = _waiting.Task;
        }
        paused();
        await wait.WaitAsync(stop);
        resumed();
    }
}

/// <summary>Walks a workflow. One run is one sequence of steps; loops and sub-workflows are nested walks.</summary>
public sealed class Engine(Actions actions, Func<string, Workflow?> find, IRunObserver observer, RunControl control, RunMode mode)
{
    private int _index;

    public async Task RunAsync(Workflow flow, IReadOnlyDictionary<string, string>? input, CancellationToken stop)
    {
        var budget = new RunBudget(flow.Limits);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(budget.Left);
        try { await RunFlowAsync(flow, input ?? new Dictionary<string, string>(), budget, 0, limit.Token); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new BudgetException("error.timeLimit", ("max", $"{flow.Limits.MaxMinutes}"));
        }
    }

    private async Task<Dictionary<string, string>> RunFlowAsync(Workflow flow, IReadOnlyDictionary<string, string> input, RunBudget budget, int depth, CancellationToken stop)
    {
        if (depth > RunBudget.MaxDepth) throw new BudgetException("error.depthLimit", ("max", $"{RunBudget.MaxDepth}"));
        var vars = flow.Variables.ToDictionary(v => v.Name, v => v.Value);
        foreach (var (k, v) in input) vars[k] = v;
        var walk = new Walk(flow, flow.Nodes.ToDictionary(n => n.Id), flow.Edges.ToDictionary(e => (e.From, e.Port), e => e.To), vars, budget, depth);
        await ChainAsync(walk, walk.Next(flow.Nodes.Single(n => n.Type == "start"), "out"), null, stop);
        return vars;
    }

    private sealed record Walk(Workflow Flow, Dictionary<string, Node> Nodes, Dictionary<(string, string), string> Edges, Dictionary<string, string> Vars, RunBudget Budget, int Depth)
    {
        public Node? Next(Node node, string port) => Edges.TryGetValue((node.Id, port), out var id) ? Nodes[id] : null;
    }

    /// <summary>Runs until the branch ends, or until it leads back to the loop it belongs to.</summary>
    private async Task ChainAsync(Walk walk, Node? node, Node? loop, CancellationToken stop)
    {
        while (node is not null && node != loop)
        {
            stop.ThrowIfCancellationRequested();
            var port = await StepAsync(walk, node, stop);
            node = port is null ? null : walk.Next(node, port);
        }
    }

    private async Task<string?> StepAsync(Walk walk, Node node, CancellationToken stop)
    {
        for (var attempt = 1; ; attempt++)
        {
            walk.Budget.Spend();
            await control.GateAsync(node.Breakpoint && attempt == 1,
                () => observer.Paused(walk.Flow.Id, node.Id, walk.Vars), observer.Resumed, stop);
            observer.StepStarting(walk.Flow.Id, node.Id, walk.Vars);
            var clock = Stopwatch.StartNew();
            var index = ++_index;
            var summary = Message.Of($"do.{node.Type}");
            void Report(string status, string output, Message? error) =>
                observer.StepFinished(new(index, walk.Flow.Id, node.Id, node.Type, summary, status, attempt, clock.ElapsedMilliseconds, output, error));
            try
            {
                var values = Fill(node, walk.Vars);
                summary = Actions.Describe(node, values);
                if (IsLoop(node))
                {
                    Report("ok", "", null);
                    await LoopAsync(walk, node, values, stop);
                    return "out";
                }
                if (node.Type == "flow.call")
                {
                    await CallAsync(walk, node, values, stop);
                    Report("ok", "", null);
                    return "out";
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(node.TimeoutSeconds));
                ActionResult result;
                try { result = await actions.RunAsync(node, values, walk.Vars, mode, timeout.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new FlowException("error.timeout", ("seconds", $"{node.TimeoutSeconds}")); }
                foreach (var (k, v) in result.Set) walk.Vars[k] = v;
                Report(mode == RunMode.Dry && NodeCatalog.Find(node.Type)!.Sensitive ? "preview" : "ok", result.Output, null);
                return result.Port;
            }
            catch (Exception ex) when ((Translate(ex) ?? (ex as RunFailedException)?.Error) is { } error)
            {
                // A loop is not retried: its finished rounds would run again. Its error branch catches a failed round.
                var again = attempt <= node.Retries && !IsLoop(node);
                Report(again ? "retry" : "failed", "", error);
                if (again)
                {
                    // Exponential back-off, at most five minutes.
                    var delay = mode == RunMode.Dry ? 0 : Math.Min(300, node.RetryDelaySeconds * Math.Pow(2, attempt - 1));
                    await Task.Delay(TimeSpan.FromSeconds(delay), stop);
                    continue;
                }
                if (walk.Next(node, "error") is null) throw new RunFailedException(error);
                walk.Vars["error"] = error.Key;
                return "error";
            }
        }
    }

    private static bool IsLoop(Node node) => node.Type is "logic.repeat" or "logic.foreach" or "logic.while";

    private async Task LoopAsync(Walk walk, Node node, Dictionary<string, string> values, CancellationToken stop)
    {
        var body = walk.Next(node, "body");
        async Task Round(string? name, string value)
        {
            walk.Budget.Spend();
            if (name is not null) walk.Vars[name] = value;
            await ChainAsync(walk, body, node, stop);
        }
        switch (node.Type)
        {
            case "logic.repeat":
                var count = Numbers.Parse(values["count"]);
                for (var i = 1; i <= count; i++) await Round(values["index"], $"{i}");
                break;
            case "logic.foreach":
                foreach (var item in values["items"].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    await Round(values["item"], item);
                break;
            case "logic.while":
                while (!values.Values.Any(v => v.Contains(Actions.Unknown)) && Condition.Evaluate(values["left"], values["op"], values["right"]))
                {
                    stop.ThrowIfCancellationRequested();
                    await Round(null, "");
                    values = Fill(node, walk.Vars);
                }
                break;
        }
    }

    private async Task CallAsync(Walk walk, Node node, Dictionary<string, string> values, CancellationToken stop)
    {
        var child = find(values["workflow"]) ?? throw new FlowException("check.workflowMissing");
        if (Validation.Check(child, find).FirstOrDefault(p => !p.Warning) is { } problem) throw new FlowException("error.childInvalid", ("name", child.Name), ("problem", problem.Message.Key));
        // Lines are split before filling, so a value cannot add another input.
        var input = new Dictionary<string, string>();
        foreach (var line in node.Prop("inputs").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var cut = line.IndexOf('=');
            var name = cut < 0 ? line : line[..cut].Trim();
            if (!Template.IsName(name)) throw new FlowException("check.variableName", ("name", name));
            input[name] = Template.Fill(cut < 0 ? $"{{{{{name}}}}}" : line[(cut + 1)..].Trim(), walk.Vars);
        }
        var result = await RunFlowAsync(child, input, walk.Budget, walk.Depth + 1, stop);
        foreach (var name in values["outputs"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            walk.Vars[name] = result.GetValueOrDefault(name) ?? throw new FlowException("error.outputMissing", ("name", name));
    }

    private static Dictionary<string, string> Fill(Node node, Dictionary<string, string> vars) =>
        NodeCatalog.Find(node.Type)!.Fields.ToDictionary(f => f.Key, f =>
            // Program arguments and request headers are split first and filled later; code is never filled.
            f.Kind is "code" or "workflow" || node.Type == "app.start" && f.Key == "arguments" || node.Type == "http.request" && f.Key == "headers" ? node.Prop(f.Key) : Template.Fill(node.Prop(f.Key), vars));

    internal static Message? Translate(Exception ex) => ex switch
    {
        FlowException f => f.Info,
        FileNotFoundException f => Message.Of("error.fileMissing", ("path", f.FileName ?? "")),
        DirectoryNotFoundException => Message.Of("error.folderMissing"),
        UnauthorizedAccessException => Message.Of("error.accessDenied", ("detail", ex.Message)),
        IOException or System.ComponentModel.Win32Exception or ArgumentException or NotSupportedException or OverflowException => Message.Of("error.system", ("detail", ex.Message)),
        _ => null,
    };
}

public sealed class RunFailedException(Message error) : Exception(error.Key)
{
    public Message Error { get; } = error;
}
