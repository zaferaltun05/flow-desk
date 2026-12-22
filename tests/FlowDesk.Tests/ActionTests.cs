using FlowDesk.Core;

namespace FlowDesk.Tests;

public class ActionTests
{
    private static async Task<string> Fails(Flow f) => (await Assert.ThrowsAsync<RunFailedException>(() => Run.Go(f))).Error.Key;
    private static Flow One(string type, params (string, string)[] props) => new Flow().Add("n", type, props).Chain("start", "n");

    [Theory]
    [InlineData("rename", "new", 2)]
    [InlineData("skip", "old", 1)]
    [InlineData("overwrite", "new", 1)]
    public async Task Copy_follows_the_chosen_rule_for_existing_files(string rule, string inTarget, int count)
    {
        using var t = new TempFolder();
        var from = t.File("ş ğ.txt", "new");
        t.File(@"to\ş ğ.txt", "old");
        await Run.Go(One("file.copy", ("from", from), ("to", t.At("to")), ("ifExists", rule)));
        var files = Directory.GetFiles(t.At("to"));
        Assert.Equal(count, files.Length);
        Assert.Contains(files, f => File.ReadAllText(f) == inTarget);
        Assert.Equal("new", File.ReadAllText(from));
        if (rule == "rename") Assert.Equal("old", File.ReadAllText(t.At(@"to\ş ğ.txt")));
    }

    [Fact]
    public async Task Existing_target_stops_when_the_rule_is_fail()
    {
        using var t = new TempFolder();
        t.File(@"to\a.txt", "old");
        Assert.Equal("error.targetExists", await Fails(One("file.move", ("from", t.File("a.txt")), ("to", t.At("to")), ("ifExists", "fail"))));
        Assert.True(File.Exists(t.At("a.txt")));
    }

    [Fact]
    public async Task Folder_is_copied_with_content_but_not_into_itself()
    {
        using var t = new TempFolder();
        t.File(@"src\deep\a.txt", "1");
        await Run.Go(One("file.copy", ("from", t.At("src")), ("to", t.At("dst"))));
        Assert.Equal("1", File.ReadAllText(t.At(@"dst\src\deep\a.txt")));
        Assert.Equal("error.intoItself", await Fails(One("file.copy", ("from", t.At("src")), ("to", t.At(@"src\deep")))));
    }

    [Theory]
    [InlineData(@"..\out.txt")]
    [InlineData(@"sub\out.txt")]
    [InlineData("a:b")]
    [InlineData("..")]
    [InlineData("dot.")]
    public async Task Rename_accepts_only_a_plain_name(string name)
    {
        using var t = new TempFolder();
        Assert.Equal("error.nameInvalid", await Fails(One("file.rename", ("path", t.File("a.txt")), ("name", name))));
        Assert.True(File.Exists(t.At("a.txt")));
    }

    [Fact]
    public void Protected_locations_are_refused()
    {
        string[] bad = [@"C:\", @"C:\Windows", @"C:\Windows\System32\drivers", @"C:\Users", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"C:\Users\x\..\..\Windows", @"C:\Program Files\App"];
        Assert.All(bad, p => Assert.Equal("error.pathProtected", Assert.Throws<FlowException>(() => FileOps.RefuseProtected(p)).Info.Key));
        FileOps.RefuseProtected(Path.Combine(Path.GetTempPath(), "x"));
        Assert.Equal("error.pathRelative", Assert.Throws<FlowException>(() => FileOps.RefuseProtected("x.txt")).Info.Key);
    }

    [Fact]
    public async Task Delete_goes_to_the_recycle_bin()
    {
        using var t = new TempFolder();
        var name = $"flowdesk-{Guid.NewGuid():N}.txt";
        var path = t.File(name, "keep me");
        await Run.Go(One("file.delete", ("path", path)));
        Assert.False(File.Exists(path));
        Assert.True(RecycleBin.Take(name), "file is not in the Recycle Bin");
    }

    [Fact]
    public async Task Write_modes_create_append_and_overwrite()
    {
        using var t = new TempFolder();
        var p = t.At(@"new\a.txt");
        await Run.Go(One("file.write", ("path", p), ("text", "bir"), ("mode", "create")));
        Assert.Equal("error.targetExists", await Fails(One("file.write", ("path", p), ("text", "x"), ("mode", "create"))));
        await Run.Go(One("file.write", ("path", p), ("text", "ğ"), ("mode", "append")));
        Assert.Equal("birğ\r\n", File.ReadAllText(p));
        await Run.Go(One("file.write", ("path", p), ("text", "iki"), ("mode", "overwrite")));
        Assert.Equal("iki", File.ReadAllText(p));
        Assert.Single(Directory.GetFiles(t.At("new")));
    }

    [Theory]
    [InlineData("script.powershell", "Write-Output $env:FLOW_file")]
    [InlineData("script.cmd", "echo !FLOW_file!")]
    [InlineData("script.python", "import os; print(os.environ['FLOW_file'])")]
    public async Task Script_gets_values_as_text_and_never_as_a_command(string type, string code)
    {
        if (type == "script.python" && ProcessRunner.FindPython(null) is null) return; // Python is optional
        using var t = new TempFolder();
        var evil = $"a & echo pwned> \"{t.At("pwned.txt")}\" & $(calc) ışğ.txt";
        var f = new Flow().Var("file", evil).Add("n", type, ("code", code), ("into", "r")).Chain("start", "n");
        Assert.Equal(evil, (await Run.Go(f)).Steps[0].Output);
        Assert.Empty(t.All);
    }

    [Theory]
    [InlineData("script.powershell", "'x'; exit 7")]
    [InlineData("script.cmd", "echo x& exit /b 7")]
    public async Task Exit_code_other_than_zero_is_an_error(string type, string code)
    {
        var ex = await Assert.ThrowsAsync<RunFailedException>(() => Run.Go(One(type, ("code", code))));
        Assert.Equal(("error.exitCode", "7", "x"), (ex.Error.Key, ex.Error.Args["code"], ex.Error.Args["detail"].Trim()));
    }

    [Fact]
    public async Task Very_large_output_is_cut_and_does_not_block()
    {
        var f = One("script.powershell", ("code", "$s='x'*10000; 1..300 | % { $s }"), ("into", "r"));
        Assert.InRange((await Run.Go(f)).Steps[0].Output.Length, ProcessRunner.MaxOutput - 10, ProcessRunner.MaxOutput);
    }

    [Fact]
    public async Task Program_arguments_keep_values_whole()
    {
        if (ProcessRunner.FindPython(null) is not { } python) return; // Python is optional
        var f = new Flow().Var("v", "two words \" & x").Add("n", "app.start", ("program", python), ("wait", "true"), ("arguments", "-c \"import sys; print(sys.argv[1:])\" {{v}}")).Chain("start", "n");
        Assert.Equal("['two words \" & x']", (await Run.Go(f)).Steps[0].Output);
    }

    [Fact]
    public async Task Batch_files_refuse_values_that_cmd_would_read_as_commands()
    {
        using var t = new TempFolder();
        var bat = t.File("a.cmd", "@echo %1");
        var f = new Flow().Var("v", "x&calc").Add("n", "app.start", ("program", bat), ("arguments", "{{v}}"), ("wait", "true")).Chain("start", "n");
        Assert.Equal("error.batchArguments", await Fails(f));
    }

    [Fact]
    public async Task Missing_program_and_protected_processes_give_clear_errors()
    {
        Assert.Equal("error.programMissing", await Fails(One("app.start", ("program", @"C:\none\none.exe"))));
        Assert.Equal("error.closeRefused", await Fails(One("app.close", ("name", "explorer.exe"))));
    }

    [Fact]
    public async Task Clipboard_and_numbers()
    {
        var host = new FakeHost { Clipboard = "12,5" };
        var f = new Flow().Add("g", "clipboard.get", ("into", "c")).Add("m", "var.math", ("left", "{{c}}"), ("op", "*"), ("right", "2")).Add("s", "clipboard.set", ("text", "{{result}}")).Chain("start", "g", "m", "s");
        await Run.Go(f, host: host);
        Assert.Equal("25", host.Clipboard);
    }

    [Fact]
    public void Templates_fill_once_and_support_filters()
    {
        var v = new Dictionary<string, string> { ["dosya"] = @"C:\a\Rapor.PDF", ["x"] = "{{dosya}}" };
        Assert.Equal(@"Rapor PDF C:\a Rapor.PDF", Template.Fill("{{dosya|stem}} {{ dosya | ext }} {{dosya|folder}} {{dosya|name}}", v));
        Assert.Equal("{{dosya}}", Template.Fill("{{x}}", v));
        Assert.Equal("error.variableMissing", Assert.Throws<FlowException>(() => Template.Fill("{{yok}}", v)).Info.Key);
    }

    [Fact]
    public void Shortcuts_are_parsed_strictly()
    {
        Assert.Equal([0x11, 0x10, (ushort)'S'], DesktopInput.ParseShortcut("ctrl + Shift+s"));
        Assert.Throws<FlowException>(() => DesktopInput.ParseShortcut("Ctrl+Foo"));
    }
}

internal static class RecycleBin
{
    /// <summary>Finds the test file in the Recycle Bin and removes only that item.</summary>
    public static bool Take(string name)
    {
        var found = false;
        var thread = new Thread(() =>
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            foreach (dynamic item in shell.NameSpace(10).Items())
            {
                string original = item.Name;
                if (!original.StartsWith(Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase)) continue;
                found = true;
                File.Delete((string)item.Path);
                break;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return found;
    }
}
