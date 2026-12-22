using System.Text.Json;

namespace FlowDesk.Core;

public sealed record FlowFile(string Format, int Version, List<Workflow> Workflows);

/// <summary>Import and export. The first workflow is the main one; workflows it calls travel with it.</summary>
public static class Transfer
{
    public const string FormatName = "flowdesk-workflow";
    public const int MaxBytes = 5_000_000;
    public const int MaxWorkflows = 50;

    public static string Export(Workflow root, Func<string, Workflow?> find)
    {
        var list = new List<Workflow>();
        var queue = new Queue<Workflow>([root]);
        while (queue.TryDequeue(out var flow))
        {
            if (list.Any(w => w.Id == flow.Id)) continue;
            list.Add(flow);
            foreach (var call in flow.Nodes.Where(n => n.Type == "flow.call")) if (find(call.Prop("workflow")) is { } child) queue.Enqueue(child);
        }
        return JsonSerializer.Serialize(new FlowFile(FormatName, 1, list), new JsonSerializerOptions(Json.Options) { WriteIndented = true });
    }

    /// <summary>Returns workflows with new ids and their triggers off. Nothing imported is approved.</summary>
    public static List<Workflow> Import(string json)
    {
        FlowFile file;
        try { file = Json.Read<FlowFile>(json); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { throw new FlowException("import.invalid"); }
        if (file.Format != FormatName || file.Workflows is not { Count: > 0 and <= MaxWorkflows }) throw new FlowException("import.invalid");
        if (file.Version != 1) throw new FlowException("import.newer");

        var ids = new Dictionary<string, string>();
        foreach (var w in file.Workflows)
        {
            // JSON may set any of these to null in spite of the declared types.
            if (w is null || w.Id is null || w.Name is null || w.Description is null || w.Trigger is null || w.Limits is null || w.Nodes is null || w.Edges is null || w.Variables is null
                || w.Trigger.Kind is null || w.Trigger.Time is null || w.Trigger.Folder is null || w.Trigger.Pattern is null || w.Trigger.Days is null
                || w.Nodes.Count > Validation.MaxNodes || w.Edges.Count > Validation.MaxNodes * 3 || w.Variables.Count > 200
                || w.Nodes.Any(n => n?.Id is null || n.Type is null || n.Props is null || n.Props.Values.Any(v => v is null) || !double.IsFinite(n.X) || !double.IsFinite(n.Y) || NodeCatalog.Find(n.Type) is null)
                || w.Edges.Any(e => e?.From is null || e.Port is null || e.To is null) || w.Variables.Any(v => v?.Name is null || v.Value is null)
                || !ids.TryAdd(w.Id, Ids.New())) throw new FlowException("import.invalid");
        }
        foreach (var w in file.Workflows)
        {
            w.Id = ids[w.Id];
            w.Trigger.Enabled = false;
            foreach (var n in w.Nodes)
            {
                n.X = Math.Clamp(n.X, -20_000, 20_000);
                n.Y = Math.Clamp(n.Y, -20_000, 20_000);
                if (n.Type == "flow.call") n.Props["workflow"] = ids.GetValueOrDefault(n.Prop("workflow")) ?? "";
            }
        }
        return file.Workflows;
    }
}
