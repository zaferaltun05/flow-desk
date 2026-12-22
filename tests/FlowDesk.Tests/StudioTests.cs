using System.Text.Json;
using FlowDesk.Core;

namespace FlowDesk.Tests;

public sealed class StudioTests : IDisposable
{
    private readonly TempFolder _t = new();
    private readonly FakeHost _host = new();
    private Store _store;
    private Studio _studio;

    public StudioTests() { _store = new(_t.At("data.db")); _studio = new(_store, _host); }
    public void Dispose() { _studio.Dispose(); _store.Dispose(); _t.Dispose(); }

    private async Task<JsonElement> Call(string method, object? p = null) =>
        JsonSerializer.SerializeToElement(await _studio.CallAsync(method, JsonSerializer.SerializeToElement(p ?? new { }, Json.Options)), Json.Options);

    private Flow Writer(string file) { var f = new Flow().Add("w", "file.write", ("path", _t.At(file)), ("text", "x"), ("mode", "append")).Chain("start", "w"); _store.Save(f.W); return f; }

    private async Task Approve(string id)
    {
        var approval = (await Call("run.start", new { id, mode = "run" })).GetProperty("approval");
        await Call("run.approve", new { id, hash = approval.GetProperty("hash").GetString() });
    }

    private async Task Until(Func<bool> done) { for (var i = 0; i < 300 && !done(); i++) await Task.Delay(50); Assert.True(done(), "timed out"); }

    [Fact]
    public async Task Sensitive_workflow_needs_approval_and_any_change_asks_again()
    {
        var f = Writer("out.txt");
        var id = f.W.Id;
        var first = await Call("run.start", new { id, mode = "run" });
        Assert.Equal("file.write", first.GetProperty("approval").GetProperty("steps")[0].GetProperty("type").GetString());
        Assert.False(File.Exists(_t.At("out.txt")));

        await Approve(id);
        Assert.True((await Call("run.start", new { id, mode = "run" })).TryGetProperty("runId", out _));
        await _studio.WhenIdle();
        Assert.True(File.Exists(_t.At("out.txt")));

        f["w"].X = 500; // moving a node is not a change of content
        _store.Save(f.W);
        Assert.True((await Call("run.start", new { id, mode = "run" })).TryGetProperty("runId", out _));
        await _studio.WhenIdle();

        f["w"].Props["text"] = "y";
        _store.Save(f.W);
        Assert.True((await Call("run.start", new { id, mode = "run" })).TryGetProperty("approval", out _));
    }

    [Fact]
    public async Task Change_in_a_called_workflow_also_asks_again()
    {
        var child = Writer("c.txt");
        var parent = new Flow().Add("c", "flow.call", ("workflow", child.W.Id)).Chain("start", "c");
        _store.Save(parent.W);
        await Approve(parent.W.Id);
        child["w"].Props["path"] = _t.At("other.txt");
        _store.Save(child.W);
        Assert.True((await Call("run.start", new { id = parent.W.Id, mode = "run" })).TryGetProperty("approval", out _));
    }

    [Fact]
    public async Task Approval_of_old_content_is_refused()
    {
        var f = Writer("o.txt");
        var hash = (await Call("run.start", new { id = f.W.Id, mode = "run" })).GetProperty("approval").GetProperty("hash").GetString();
        f["w"].Props["text"] = "changed";
        _store.Save(f.W);
        var ex = await Assert.ThrowsAsync<FlowException>(() => Call("run.approve", new { id = f.W.Id, hash }));
        Assert.Equal("error.approvalStale", ex.Info.Key);
    }

    [Fact]
    public async Task File_trigger_runs_once_per_settled_file_and_never_without_approval()
    {
        var inbox = Directory.CreateDirectory(_t.At("inbox")).FullName;
        var f = new Flow().Var("triggerFile", "").Add("w", "file.write", ("path", _t.At("log.txt")), ("text", "{{triggerFile|name}}"), ("mode", "append")).Chain("start", "w");
        f.W.Trigger = new() { Kind = "file", Enabled = true, Folder = inbox, Pattern = "*.csv", SettleSeconds = 1 };
        await Call("flows.save", new { workflow = f.W });

        File.WriteAllText(Path.Combine(inbox, "first.csv"), "1");
        await Until(() => _host.Events.Any(e => e.Name == "run.refused"));
        Assert.False(File.Exists(_t.At("log.txt")));

        await Approve(f.W.Id);
        await using (var slow = File.CreateText(Path.Combine(inbox, "slow.csv")))
            for (var i = 0; i < 6; i++) { slow.Write("x"); slow.Flush(); await Task.Delay(300); }
        File.WriteAllText(Path.Combine(inbox, "ğ.csv"), "1");
        File.WriteAllText(Path.Combine(inbox, "ignored.txt"), "1");
        await Until(() => File.Exists(_t.At("log.txt")) && File.ReadAllLines(_t.At("log.txt")).Length >= 2);
        await Task.Delay(2500);
        Assert.Equal(["slow.csv", "ğ.csv"], File.ReadAllLines(_t.At("log.txt")).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task History_survives_a_restart_and_unfinished_runs_are_marked()
    {
        var f = new Flow().Add("a", "var.set", ("name", "x"), ("value", "1")).Add("b", "file.read", ("path", _t.At("none"))).Chain("start", "a", "b");
        _store.Save(f.W);
        await Call("run.start", new { id = f.W.Id, mode = "run" });
        await _studio.WhenIdle();
        _store.StartRun(new("crashed", f.W.Id, "Test", "run", "manual", DateTimeOffset.UtcNow, 0, "running", null, 0));
        _studio.Dispose(); _store.Dispose();
        _store = new(_t.At("data.db")); _studio = new(_store, _host);

        var runs = _store.Runs(f.W.Id);
        Assert.Equal("stopped", runs.Single(r => r.Id == "crashed").Status);
        var run = runs.Single(r => r.Id != "crashed");
        Assert.Equal(("failed", "error.fileMissing", 2), (run.Status, run.Error!.Key, run.Steps));
        Assert.Equal(["ok", "failed"], _store.Steps(run.Id).Select(s => s.Status));
    }

    [Fact]
    public async Task Second_start_of_a_running_workflow_and_saving_it_are_refused()
    {
        var f = new Flow().Add("w", "wait", ("seconds", "30")).Chain("start", "w");
        _store.Save(f.W);
        await Call("run.start", new { id = f.W.Id, mode = "run" });
        await Assert.ThrowsAsync<FlowException>(() => Call("run.start", new { id = f.W.Id, mode = "run" }));
        await Assert.ThrowsAsync<FlowException>(() => Call("flows.save", new { workflow = f.W }));
        await Call("run.control", new { id = f.W.Id, action = "stop" });
        await _studio.WhenIdle().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("stopped", _store.Runs(null)[0].Status);
    }

    [Fact]
    public async Task Export_and_import_keep_content_but_not_trust()
    {
        var child = Writer("c.txt");
        var f = new Flow().Add("c", "flow.call", ("workflow", child.W.Id)).Chain("start", "c");
        f.W.Name = "Ana / akış";
        f.W.Trigger = new() { Kind = "daily", Enabled = true };
        _store.Save(f.W);
        await Approve(f.W.Id);
        _host.SaveTo = _host.FileToPick = _t.At("x.flowdesk.json");
        await Call("file.export", new { id = f.W.Id });
        var id = (await Call("file.import")).GetProperty("id").GetString()!;
        var copy = _store.Workflow(id)!;
        Assert.NotEqual(f.W.Id, id);
        Assert.False(copy.Trigger.Enabled);
        Assert.NotEqual(child.W.Id, copy.Nodes[1].Prop("workflow"));
        Assert.Equal(child["w"].Props, _store.Workflow(copy.Nodes[1].Prop("workflow"))!.Nodes[1].Props);
        Assert.True((await Call("run.start", new { id, mode = "run" })).TryGetProperty("approval", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("""{"format":"flowdesk-workflow","version":1,"workflows":[null]}""")]
    [InlineData("""{"format":"flowdesk-workflow","version":1,"workflows":[{"id":"a","name":"x","nodes":[null]}]}""")]
    [InlineData("""{"format":"flowdesk-workflow","version":1,"workflows":[{"id":"a","name":"x","nodes":[{"id":"n","type":"evil"}]}]}""")]
    [InlineData("""{"format":"flowdesk-workflow","version":1,"workflows":[{"id":"a","name":"x","nodes":[{"id":"n","type":"wait","props":{"seconds":null}}]}]}""")]
    [InlineData("""{"format":"flowdesk-workflow","version":1,"workflows":[{"id":"a","name":"x","trigger":null}]}""")]
    public void Broken_import_files_are_refused(string json) =>
        Assert.Equal("import.invalid", Assert.Throws<FlowException>(() => _studio.ImportText(json)).Info.Key);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_template_is_valid(bool turkish) => Assert.All(Templates.Names, n =>
    {
        var w = Templates.Create(n, turkish);
        Assert.Empty(Validation.Check(w, _ => null));
        Assert.False(w.Trigger.Enabled);
    });

    [Fact]
    public void Validation_finds_unsafe_code_and_broken_connections()
    {
        var f = new Flow().Var("1x", "").Add("c", "script.cmd", ("code", "echo %FLOW_x%")).Add("p", "script.powershell", ("code", "echo {{x}}")).Add("w", "wait", ("seconds", "abc"))
            .Link("start", "out", "c").Link("start", "out", "p").Link("c", "body", "p").Link("p", "out", "gone");
        var keys = Validation.Check(f.W, _ => null).Select(p => p.Message.Key).ToList();
        Assert.All(new[] { "check.cmdVariable", "check.codeTemplate", "check.number", "check.variableName", "check.edgeTwice", "check.edgePort", "check.edgeBroken" }, k => Assert.Contains(k, keys));
    }
}

public class ScheduleTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"); // has daylight saving
    private static DateTimeOffset At(string s) => DateTimeOffset.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    private static string? Next(Trigger t, string after) => Schedule.Next(t, At(after), Berlin)?.ToString("yyyy-MM-ddTHH:mmzzz");

    [Fact] public void Interval() => Assert.Equal("2026-05-01T10:15+02:00", Next(new() { Kind = "interval", Minutes = 15 }, "2026-05-01T10:00+02:00"));
    [Fact] public void Daily_same_day() => Assert.Equal("2026-05-01T09:00+02:00", Next(new() { Kind = "daily", Time = "09:00" }, "2026-05-01T08:59+02:00"));
    [Fact] public void Daily_next_day_at_the_exact_time() => Assert.Equal("2026-05-02T09:00+02:00", Next(new() { Kind = "daily", Time = "09:00" }, "2026-05-01T09:00+02:00"));
    [Fact] public void Weekly() => Assert.Equal("2026-05-04T09:00+02:00", Next(new() { Kind = "weekly", Time = "09:00", Days = [DayOfWeek.Monday] }, "2026-05-01T09:00+02:00"));
    [Fact] public void Skipped_hour_runs_right_after_it() => Assert.Equal("2026-03-29T03:00+02:00", Next(new() { Kind = "daily", Time = "02:30" }, "2026-03-28T12:00+01:00"));
    [Fact] public void Repeated_hour_runs_once()
    {
        var t = new Trigger { Kind = "daily", Time = "02:30" };
        Assert.Equal("2026-10-25T02:30+02:00", Next(t, "2026-10-24T12:00+02:00"));
        Assert.Equal("2026-10-26T02:30+01:00", Next(t, "2026-10-25T02:30+02:00"));
    }
}
