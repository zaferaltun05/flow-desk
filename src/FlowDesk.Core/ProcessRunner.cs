using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FlowDesk.Core;

public sealed record ScriptOutput(int ExitCode, string Text);

/// <summary>Runs scripts and programs with argument lists, bounded output and a process tree that ends with the run.</summary>
public static class ProcessRunner
{
    public const int MaxOutput = 1_000_000;

    public static async Task<ScriptOutput> ScriptAsync(string language, string code, IReadOnlyDictionary<string, string> variables, string? pythonPath, CancellationToken stop)
    {
        var dir = Directory.CreateTempSubdirectory("flowdesk-").FullName;
        try
        {
            var info = new ProcessStartInfo { WorkingDirectory = dir };
            // Values reach the script only as environment variables, never as part of the code or the command line.
            foreach (var (name, value) in variables) if (!value.Contains('\0') && value.Length < 32_000) info.Environment["FLOW_" + name] = value;
            string file;
            switch (language)
            {
                case "powershell":
                    file = Path.Combine(dir, "step.ps1");
                    await File.WriteAllTextAsync(file, code, new UTF8Encoding(true), stop);
                    info.FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                    info.Environment["FLOWDESK_SCRIPT"] = file;
                    foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "[Console]::OutputEncoding=New-Object Text.UTF8Encoding $false; & $env:FLOWDESK_SCRIPT; exit $LASTEXITCODE" }) info.ArgumentList.Add(a);
                    break;
                case "cmd":
                    file = Path.Combine(dir, "step.cmd");
                    await File.WriteAllTextAsync(file, "@echo off\r\nchcp 65001>nul\r\n" + code.ReplaceLineEndings("\r\n"), new UTF8Encoding(false), stop);
                    info.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                    foreach (var a in new[] { "/d", "/v:on", "/c", @".\step.cmd" }) info.ArgumentList.Add(a);
                    break;
                case "python":
                    file = Path.Combine(dir, "step.py");
                    await File.WriteAllTextAsync(file, code, new UTF8Encoding(false), stop);
                    info.FileName = FindPython(pythonPath) ?? throw new FlowException("error.pythonMissing");
                    foreach (var a in new[] { "-X", "utf8", file }) info.ArgumentList.Add(a);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(language));
            }
            return await RunAsync(info, stop);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public static async Task<ScriptOutput> RunAsync(ProcessStartInfo info, CancellationToken stop)
    {
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = info.RedirectStandardError = info.RedirectStandardInput = true;
        info.StandardOutputEncoding = info.StandardErrorEncoding = new UTF8Encoding(false);
        using var job = new Job();
        using var process = Process.Start(info) ?? throw new FlowException("error.programMissing", ("path", info.FileName));
        job.Add(process);
        process.StandardInput.Close();
        var text = new StringBuilder();
        var pumps = Task.WhenAll(PumpAsync(process.StandardOutput, text), PumpAsync(process.StandardError, text));
        try
        {
            await process.WaitForExitAsync(stop);
            // A background child may keep the pipe open after the script itself has ended.
            await Task.WhenAny(pumps, Task.Delay(1000, stop));
        }
        catch (OperationCanceledException)
        {
            job.Dispose();
            try { process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            throw;
        }
        lock (text) return new(process.ExitCode, text.ToString().TrimEnd());
    }

    private static async Task PumpAsync(StreamReader reader, StringBuilder text)
    {
        var buffer = new char[4096];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buffer)) > 0)
                lock (text) if (text.Length < MaxOutput) text.Append(buffer, 0, Math.Min(n, MaxOutput - text.Length)); // keep draining so the process does not block
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    /// <summary>The chosen path, or the first real python.exe on PATH. The Store alias only opens a shop page, so it is skipped.</summary>
    public static string? FindPython(string? chosen)
    {
        if (!string.IsNullOrWhiteSpace(chosen)) return File.Exists(chosen) ? chosen : null;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => Path.IsPathFullyQualified(p) && !p.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.Combine(p, "python.exe")).FirstOrDefault(File.Exists);
    }

    /// <summary>Splits like the Windows rules for quotes. Runs before variables are filled in.</summary>
    public static List<string> SplitArguments(string text)
    {
        var list = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in text)
        {
            if (c == '"') { quoted = !quoted; any = true; }
            else if (char.IsWhiteSpace(c) && !quoted) { if (any) list.Add(current.ToString()); current.Clear(); any = false; }
            else { current.Append(c); any = true; }
        }
        if (any) list.Add(current.ToString());
        return list;
    }

    /// <summary>A Windows Job Object that ends every process in it when closed.</summary>
    private sealed class Job : IDisposable
    {
        private nint _handle = CreateJobObject(0, null);
        public Job()
        {
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION { LimitFlags = 0x2000 /* KILL_ON_JOB_CLOSE */ };
            SetInformationJobObject(_handle, 9, ref info, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
        }
        public void Add(Process p) { try { AssignProcessToJobObject(_handle, p.Handle); } catch (InvalidOperationException) { } }
        public void Dispose() { var h = Interlocked.Exchange(ref _handle, 0); if (h != 0) CloseHandle(h); }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public nuint Affinity;
            public uint PriorityClass, SchedulingClass;
            public ulong Io1, Io2, Io3, Io4, Io5, Io6;
            public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateJobObject(nint attributes, string? name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(nint job, int kind, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int size);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    }
}
