using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlowDesk.Core;

public sealed class Workflow
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<Node> Nodes { get; set; } = [];
    public List<Edge> Edges { get; set; } = [];
    public List<Variable> Variables { get; set; } = [];
    public Trigger Trigger { get; set; } = new();
    public Limits Limits { get; set; } = new();
    /// <summary>When false, step output is not written to the history.</summary>
    public bool KeepOutput { get; set; } = true;
}

public sealed class Node
{
    public string Id { get; set; } = Ids.New();
    public string Type { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public Dictionary<string, string> Props { get; set; } = [];
    public int Retries { get; set; }
    public double RetryDelaySeconds { get; set; } = 2;
    public int TimeoutSeconds { get; set; } = 60;
    public bool Breakpoint { get; set; }

    public string Prop(string key) => Props.GetValueOrDefault(key) ?? "";
}

public sealed record Edge(string From, string Port, string To);
public sealed record Variable(string Name, string Value);

public sealed class Trigger
{
    /// <summary>none, interval, daily, weekly or file.</summary>
    public string Kind { get; set; } = "none";
    public bool Enabled { get; set; }
    public int Minutes { get; set; } = 60;
    public string Time { get; set; } = "09:00";
    public List<DayOfWeek> Days { get; set; } = [];
    public string Folder { get; set; } = "";
    public string Pattern { get; set; } = "*.*";
    public int SettleSeconds { get; set; } = 3;
}

public sealed class Limits
{
    public int MaxSteps { get; set; } = 10_000;
    public int MaxMinutes { get; set; } = 60;
}

public static class Ids
{
    public static string New() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>A problem the interface can translate: a message key plus values.</summary>
public sealed class FlowException(string key, params (string Name, string Value)[] args) : Exception(key)
{
    public Message Info { get; } = Core.Message.Of(key, args);
}

public sealed record Message(string Key, Dictionary<string, string> Args)
{
    public static Message Of(string key, params (string Name, string Value)[] args) => new(key, args.ToDictionary(a => a.Name, a => a.Value));
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        MaxDepth = 32,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Empty document");
}

/// <summary>
/// The user approves what a workflow does, not its name: the hash covers everything that affects a run,
/// including the workflows it calls. Positions, names and breakpoints do not count.
/// </summary>
public static class ContentHash
{
    public static string Of(Workflow root, Func<string, Workflow?> find)
    {
        var text = new StringBuilder();
        var seen = new HashSet<string>();
        var queue = new Queue<Workflow>([root]);
        while (queue.TryDequeue(out var flow))
        {
            if (!seen.Add(flow.Id)) continue;
            text.AppendLine(Json.Write(new
            {
                flow.Id,
                Nodes = flow.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).Select(n => new
                {
                    n.Id, n.Type, Props = n.Props.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray(), n.Retries, n.RetryDelaySeconds, n.TimeoutSeconds,
                }),
                Edges = flow.Edges.OrderBy(e => e.From + "|" + e.Port + "|" + e.To, StringComparer.Ordinal),
                flow.Variables, flow.Trigger, flow.Limits,
            }));
            foreach (var call in flow.Nodes.Where(n => n.Type == "flow.call"))
                if (find(call.Prop("workflow")) is { } child) queue.Enqueue(child);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
