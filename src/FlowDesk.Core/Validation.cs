namespace FlowDesk.Core;

public sealed record Problem(string? NodeId, Message Message, bool Warning = false);

public static class Validation
{
    public const int MaxNodes = 500;
    public const int MaxText = 200_000;

    public static List<Problem> Check(Workflow flow, Func<string, Workflow?> find)
    {
        var found = new List<Problem>();
        void Add(string? node, string key, params (string, string)[] args) => found.Add(new(node, Message.Of(key, args)));

        if (string.IsNullOrWhiteSpace(flow.Name) || flow.Name.Length > 100) Add(null, "check.name");
        if (flow.Nodes.Count > MaxNodes) { Add(null, "check.tooMany", ("max", $"{MaxNodes}")); return found; }
        if (flow.Limits.MaxSteps is < 1 or > 1_000_000 || flow.Limits.MaxMinutes is < 1 or > 1440) Add(null, "check.limits");
        foreach (var v in flow.Variables.Where(v => !Template.IsName(v.Name))) Add(null, "check.variableName", ("name", v.Name));
        if (flow.Variables.DistinctBy(v => v.Name).Count() != flow.Variables.Count) Add(null, "check.variableTwice");

        var nodes = new Dictionary<string, Node>();
        foreach (var n in flow.Nodes) if (!nodes.TryAdd(n.Id, n)) Add(n.Id, "check.idTwice");
        var starts = flow.Nodes.Where(n => n.Type == "start").ToList();
        if (starts.Count != 1) Add(null, "check.oneStart");

        foreach (var n in flow.Nodes) CheckNode(n, find, (key, args) => Add(n.Id, key, args));

        foreach (var e in flow.Edges)
        {
            if (!nodes.TryGetValue(e.From, out var from) || !nodes.TryGetValue(e.To, out var to)) { Add(null, "check.edgeBroken"); continue; }
            if (to.Type == "start" || NodeCatalog.Find(from.Type)?.Ports.Contains(e.Port) != true) Add(e.From, "check.edgePort");
        }
        foreach (var g in flow.Edges.GroupBy(e => (e.From, e.Port)).Where(g => g.Count() > 1)) Add(g.Key.From, "check.edgeTwice");

        if (found.Count == 0)
        {
            var reached = new HashSet<string>();
            var stack = new Stack<string>([starts[0].Id]);
            while (stack.TryPop(out var id))
                if (reached.Add(id)) foreach (var e in flow.Edges.Where(e => e.From == id)) stack.Push(e.To);
            found.AddRange(flow.Nodes.Where(n => !reached.Contains(n.Id)).Select(n => new Problem(n.Id, Message.Of("check.unreachable"), Warning: true)));
        }
        CheckTrigger(flow.Trigger, Add);
        return found;
    }

    private static void CheckNode(Node n, Func<string, Workflow?> find, Action<string, (string, string)[]> add)
    {
        if (NodeCatalog.Find(n.Type) is not { } def) { add("check.typeUnknown", [("type", n.Type)]); return; }
        if (n.Retries is < 0 or > 20 || n.RetryDelaySeconds is not (>= 0 and <= 3600) || n.TimeoutSeconds is < 1 or > 86_400) add("check.retry", []);
        foreach (var f in def.Fields)
        {
            var value = n.Prop(f.Key);
            if (string.IsNullOrWhiteSpace(value)) { if (f.Required) add("check.required", [("field", $"{n.Type}.{f.Key}")]); continue; }
            if (value.Length > MaxText) add("check.tooLong", [("field", $"{n.Type}.{f.Key}")]);
            if (f.Kind == "choice" && !f.Options!.Contains(value)) add("check.choice", [("field", $"{n.Type}.{f.Key}")]);
            if (f.Kind == "variable" && !Template.IsName(value)) add("check.variableName", [("name", value)]);
            if (f.Kind == "number" && !value.Contains("{{") && !Numbers.TryParse(value, out _)) add("check.number", [("field", $"{n.Type}.{f.Key}")]);
            if (f.Kind == "workflow" && find(value) is null) add("check.workflowMissing", []);
            // Code gets its values from environment variables; filling them in would let a file name become a command.
            if (f.Kind == "code" && value.Contains("{{")) add("check.codeTemplate", []);
            else foreach (var name in Template.FilterNames(value).Except(Template.Filters)) add("error.filterUnknown", [("name", name)]);
        }
        // %NAME% is expanded before cmd parses the line, so a value containing & would run. !NAME! is expanded after.
        if (n.Type == "script.cmd" && n.Prop("code").Contains("%FLOW_", StringComparison.OrdinalIgnoreCase)) add("check.cmdVariable", []);
    }

    private static void CheckTrigger(Trigger t, Action<string?, string, (string, string)[]> add)
    {
        var ok = t.Kind switch
        {
            "none" => true,
            "interval" => t.Minutes is >= 1 and <= 10_080,
            "daily" => TimeOnly.TryParseExact(t.Time, "HH:mm", out _),
            "weekly" => TimeOnly.TryParseExact(t.Time, "HH:mm", out _) && t.Days.Count > 0,
            "file" => Path.IsPathFullyQualified(t.Folder) && t.Pattern.Length > 0 && t.SettleSeconds is >= 1 and <= 3600,
            _ => false,
        };
        if (!ok) add(null, "check.trigger", []);
    }
}
