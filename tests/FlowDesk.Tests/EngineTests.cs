using FlowDesk.Core;

namespace FlowDesk.Tests;

public class EngineTests
{
    [Fact]
    public async Task Nested_loops_with_a_condition_run_in_the_expected_order()
    {
        var f = new Flow().Var("log", "")
            .Add("outer", "logic.repeat", ("count", "2"), ("index", "i"))
            .Add("inner", "logic.foreach", ("items", "a\nb"), ("item", "x"))
            .Add("if", "logic.if", ("left", "{{i}}{{x}}"), ("op", "equals"), ("right", "2a"))
            .Add("hit", "var.set", ("name", "log"), ("value", "{{log}}[{{i}}{{x}}]"))
            .Add("miss", "var.set", ("name", "log"), ("value", "{{log}}{{i}}{{x}} "))
            .Add("end", "notify", ("text", "{{log}}"))
            .Link("start", "out", "outer").Link("outer", "body", "inner").Link("inner", "body", "if").Link("if", "true", "hit").Link("if", "false", "miss")
            .Link("miss", "out", "inner") // drawn back to its loop: means "next round"
            .Link("outer", "out", "end");
        var rec = await Run.Go(f);
        Assert.Equal("1a 1b [2a]2b ", rec.Steps[^1].Output);
    }

    [Fact]
    public async Task While_uses_fresh_values_each_round()
    {
        var f = new Flow().Var("n", "0")
            .Add("while", "logic.while", ("left", "{{n}}"), ("op", "less"), ("right", "5"))
            .Add("add", "var.math", ("left", "{{n}}"), ("op", "+"), ("right", "1"), ("into", "n"))
            .Add("end", "notify", ("text", "{{n}}"))
            .Link("start", "out", "while").Link("while", "body", "add").Link("while", "out", "end");
        Assert.Equal("5", (await Run.Go(f)).Steps[^1].Output);
    }

    [Fact]
    public async Task Endless_loop_stops_at_the_step_limit()
    {
        var f = new Flow().Add("w", "logic.while", ("left", "1"), ("op", "equals"), ("right", "1")).Add("s", "var.set", ("name", "a"), ("value", "b"))
            .Link("start", "out", "w").Link("w", "body", "s").Link("w", "error", "s");
        f.W.Limits.MaxSteps = 500;
        var ex = await Assert.ThrowsAsync<BudgetException>(() => Run.Go(f)); // and not caught by the error branch
        Assert.Equal("error.stepLimit", ex.Info.Key);
    }

    [Fact]
    public async Task Empty_endless_loop_also_stops()
    {
        var f = new Flow().Add("w", "logic.while", ("left", "1"), ("op", "equals"), ("right", "1")).Chain("start", "w");
        await Assert.ThrowsAsync<BudgetException>(() => Run.Go(f));
    }

    [Fact]
    public async Task Failing_step_is_retried_and_then_takes_the_error_branch()
    {
        using var t = new TempFolder();
        var f = new Flow().Add("read", "file.read", ("path", t.At("missing.txt"))).Add("ok", "notify", ("text", "ok")).Add("bad", "notify", ("text", "{{error}}"))
            .Link("start", "out", "read").Link("read", "out", "ok").Link("read", "error", "bad");
        f["read"].Retries = 2;
        f["read"].RetryDelaySeconds = 0;
        var rec = await Run.Go(f);
        Assert.Equal(["retry", "retry", "failed", "ok"], rec.Steps.Select(s => s.Status));
        Assert.Equal([1, 2, 3], rec.Steps.Take(3).Select(s => s.Attempt));
        Assert.Equal("error.fileMissing", rec.Steps[^1].Output);
    }

    [Fact]
    public async Task Step_that_fails_twice_and_then_works_has_three_attempts()
    {
        using var t = new TempFolder();
        // The script fails until it has left two marks.
        var f = new Flow().Var("dir", t.Path).Add("s", "script.powershell", ("code", "$n=@(Get-ChildItem $env:FLOW_dir).Count; New-Item \"$env:FLOW_dir\\$n\" | Out-Null; if($n -lt 2){exit 3}; 'done'"), ("into", "r")).Chain("start", "s");
        f["s"].Retries = 5;
        f["s"].RetryDelaySeconds = 0;
        var rec = await Run.Go(f);
        Assert.Equal(["retry", "retry", "ok"], rec.Steps.Select(s => s.Status));
        Assert.Equal("done", rec.Steps[^1].Output);
    }

    [Fact]
    public async Task Failed_round_goes_to_the_error_branch_of_the_loop_without_repeating_rounds()
    {
        var f = new Flow().Add("loop", "logic.repeat", ("count", "3")).Add("div", "var.math", ("left", "1"), ("op", "/"), ("right", "0")).Add("bad", "notify", ("text", "caught"))
            .Link("start", "out", "loop").Link("loop", "body", "div").Link("loop", "error", "bad");
        f["loop"].Retries = 3;
        var rec = await Run.Go(f);
        Assert.Equal("loop div loop bad", rec.Order);
    }

    [Fact]
    public async Task Sub_workflow_gets_inputs_and_returns_outputs_only()
    {
        var child = new Flow().Var("a", "0").Var("secret", "s").Add("m", "var.math", ("left", "{{a}}"), ("op", "*"), ("right", "2,5"), ("into", "r")).Chain("start", "m");
        var f = new Flow().Var("n", "4").Add("c", "flow.call", ("workflow", child.W.Id), ("inputs", "a={{n}}"), ("outputs", "r")).Add("e", "notify", ("text", "{{r}}")).Chain("start", "c", "e");
        var rec = await Run.Go(f, others: child.W);
        Assert.Equal("10", rec.Steps[^1].Output);
        Assert.DoesNotContain("secret", rec.Last.Keys);
    }

    [Fact]
    public async Task Value_with_a_line_break_cannot_add_an_input()
    {
        var child = new Flow().Var("a", "").Var("b", "safe").Add("n", "notify", ("text", "{{b}}")).Chain("start", "n");
        var f = new Flow().Var("x", "1\nb=changed").Add("c", "flow.call", ("workflow", child.W.Id), ("inputs", "a={{x}}")).Chain("start", "c");
        Assert.Equal("safe", (await Run.Go(f, others: child.W)).Steps[0].Output);
    }

    [Fact]
    public async Task Workflow_that_calls_itself_stops_at_the_depth_limit()
    {
        var f = new Flow();
        f.Add("c", "flow.call", ("workflow", f.W.Id)).Chain("start", "c");
        Assert.Equal("error.depthLimit", (await Assert.ThrowsAsync<BudgetException>(() => Run.Go(f))).Info.Key);
    }

    [Fact]
    public async Task Breakpoint_pauses_before_the_step_and_step_runs_exactly_one()
    {
        var f = new Flow().Add("a", "var.set", ("name", "v"), ("value", "1")).Add("b", "var.set", ("name", "v"), ("value", "2")).Add("c", "var.set", ("name", "v"), ("value", "3")).Chain("start", "a", "b", "c");
        f["b"].Breakpoint = true;
        var control = new RunControl();
        var rec = new Recorder();
        var seen = new List<string>();
        rec.OnPaused = node =>
        {
            seen.Add($"{node}:{rec.Last["v"]}:{rec.Steps.Count}");
            Task.Run(seen.Count == 1 ? control.Step : control.Resume);
        };
        await Run.Go(f, control: control, rec: rec).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(["b:1:1", "c:2:2"], seen);
        Assert.Equal("a b c", rec.Order);
    }

    [Fact]
    public async Task Stop_ends_a_running_script_and_its_child_quickly()
    {
        using var t = new TempFolder();
        var pidFile = t.At("pid");
        var f = new Flow().Var("pid", pidFile).Add("s", "script.powershell", ("code", "$p=Start-Process ping -ArgumentList '-n 60 127.0.0.1' -PassThru -WindowStyle Hidden; Set-Content $env:FLOW_pid $p.Id; Start-Sleep 60")).Chain("start", "s");
        using var stop = new CancellationTokenSource();
        var run = Run.Go(f, stop: stop.Token);
        for (var i = 0; i < 200 && !(File.Exists(pidFile) && new FileInfo(pidFile).Length > 0); i++) await Task.Delay(50);
        await Task.Delay(200);
        var child = int.Parse(File.ReadAllText(pidFile));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.True(clock.ElapsedMilliseconds < 2000);
        await Task.Delay(300);
        Assert.DoesNotContain(System.Diagnostics.Process.GetProcesses(), p => p.Id == child);
    }

    [Fact]
    public async Task Step_time_limit_is_reported_as_an_error()
    {
        var f = new Flow().Add("w", "wait", ("seconds", "30")).Chain("start", "w");
        f["w"].TimeoutSeconds = 1;
        Assert.Equal("error.timeout", (await Assert.ThrowsAsync<RunFailedException>(() => Run.Go(f))).Error.Key);
    }

    [Fact]
    public async Task Dry_run_lists_every_action_and_changes_nothing()
    {
        using var t = new TempFolder();
        t.File("a.txt"); t.File("b.txt");
        var before = t.All;
        var f = new Flow().Var("dir", t.Path)
            .Add("mk", "folder.create", ("path", @"{{dir}}\new")).Add("wr", "file.write", ("path", @"{{lastPath}}\n.txt"), ("text", "hi")).Add("cp", "file.copy", ("from", "{{lastPath}}"), ("to", @"{{dir}}\copy"))
            .Add("ls", "file.list", ("folder", "{{dir}}"), ("pattern", "*.txt")).Add("each", "logic.foreach").Add("mv", "file.move", ("from", "{{file}}"), ("to", @"{{dir}}\{{file|stem}}")).Add("del", "file.delete", ("path", "{{file}}"))
            .Add("ps", "script.powershell", ("code", "Remove-Item $env:FLOW_dir -Recurse"), ("into", "x")).Add("use", "file.write", ("path", "{{x}}"), ("text", ""))
            .Chain("start", "mk", "wr", "cp", "ls", "each", "ps", "use").Link("each", "body", "mv").Link("mv", "out", "del");
        var rec = await Run.Go(f, RunMode.Dry);
        Assert.Equal(before, t.All);
        Assert.Equal("mk wr cp ls each mv del mv del ps use", rec.Order);
        Assert.Equal(t.At(@"a\a.txt"), rec.Steps[5].Output);
        Assert.All(rec.Steps.Where(s => NodeCatalog.Find(s.Type)!.Sensitive), s => Assert.Equal("preview", s.Status));
    }

    [Fact]
    public async Task Hundred_thousand_simple_steps_stay_below_one_millisecond_each()
    {
        var f = new Flow().Add("r", "logic.repeat", ("count", "49999")).Add("s", "var.set", ("name", "a"), ("value", "{{i}}")).Link("start", "out", "r").Link("r", "body", "s");
        f.W.Limits.MaxSteps = 200_000;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Run.Go(f);
        Assert.True(clock.ElapsedMilliseconds < 50_000, $"{clock.ElapsedMilliseconds} ms");
    }
}
