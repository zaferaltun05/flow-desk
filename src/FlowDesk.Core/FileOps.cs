using System.Runtime.InteropServices;
using System.Text;

namespace FlowDesk.Core;

/// <summary>File actions that never overwrite silently and refuse to move or delete system locations.</summary>
public static class FileOps
{
    public const int MaxListed = 20_000;
    public const int MaxTextBytes = 10_000_000;

    public static string Full(string path)
    {
        path = path.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(path)) throw new FlowException("error.pathRelative", ("path", path));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>Roots, Windows, program folders, the profile and every folder that contains one of them.</summary>
    public static void RefuseProtected(string path)
    {
        var full = Full(path);
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string[] whole = [Folder(Environment.SpecialFolder.Windows), Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86), Folder(Environment.SpecialFolder.CommonApplicationData)];
        string[] self = [Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyDocuments), Folder(Environment.SpecialFolder.ApplicationData), Folder(Environment.SpecialFolder.LocalApplicationData)];
        var bad = Path.GetPathRoot(full)!.TrimEnd('\\').Equals(full.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            || whole.Any(w => w.Length > 0 && (Inside(full, w) || Inside(w, full)))
            || self.Any(s => s.Length > 0 && Inside(s, full));
        if (bad) throw new FlowException("error.pathProtected", ("path", full));
    }

    private static bool Inside(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    public static List<string> List(string folder, string pattern, bool recursive)
    {
        folder = Full(folder);
        if (!Directory.Exists(folder)) throw new FlowException("error.folderMissingAt", ("path", folder));
        if (pattern.IndexOfAny(['\\', '/']) >= 0) throw new FlowException("error.patternInvalid", ("value", pattern));
        // Reparse points are skipped: a junction could lead out of the folder or back into it.
        var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        var files = pattern.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(p => Directory.EnumerateFiles(folder, p, options)).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxListed + 1).ToList();
        if (files.Count > MaxListed) throw new FlowException("error.tooManyFiles", ("max", $"{MaxListed}"));
        files.Sort(StringComparer.CurrentCultureIgnoreCase);
        return files;
    }

    /// <summary>The path that a copy or move will use, or null when it will be skipped.</summary>
    public static string? Target(string from, string folder, string ifExists)
    {
        from = Full(from);
        if (!Path.Exists(from)) throw new FlowException("error.fileMissing", ("path", from));
        folder = Full(folder);
        if (File.Exists(folder)) throw new FlowException("error.folderIsFile", ("path", folder));
        if (Directory.Exists(from) && Inside(folder, from)) throw new FlowException("error.intoItself", ("path", from));
        return Resolve(from, Path.Combine(folder, Path.GetFileName(from)), ifExists);
    }

    private static string? Resolve(string from, string target, string ifExists)
    {
        if (!Path.Exists(target)) return target;
        if (target.Equals(from, StringComparison.OrdinalIgnoreCase) && ifExists == "overwrite") throw new FlowException("error.intoItself", ("path", from));
        return ifExists switch
        {
            "skip" => null,
            "overwrite" when File.Exists(from) && File.Exists(target) => target,
            "rename" => Free(target),
            _ => throw new FlowException("error.targetExists", ("path", target)),
        };
    }

    private static string Free(string target)
    {
        var stem = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target));
        var ext = Path.GetExtension(target);
        for (var i = 2; i < 10_000; i++)
            if (!Path.Exists($"{stem} ({i}){ext}")) return $"{stem} ({i}){ext}";
        throw new FlowException("error.targetExists", ("path", target));
    }

    public static async Task<string?> CopyAsync(string from, string folder, string ifExists, CancellationToken stop)
    {
        var target = Target(from, folder, ifExists);
        if (target is null) return null;
        Directory.CreateDirectory(Full(folder));
        from = Full(from);
        if (File.Exists(from)) await CopyFileAsync(from, target, ifExists == "overwrite", stop);
        else
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
            Directory.CreateDirectory(target);
            foreach (var d in Directory.EnumerateDirectories(from, "*", options)) Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(from, d)));
            foreach (var f in Directory.EnumerateFiles(from, "*", options)) await CopyFileAsync(f, Path.Combine(target, Path.GetRelativePath(from, f)), false, stop);
        }
        return target;
    }

    /// <summary>Copies next to the target first, so a stopped copy never leaves a half file under the final name.</summary>
    private static async Task CopyFileAsync(string from, string target, bool overwrite, CancellationToken stop)
    {
        var part = target + "." + Ids.New() + ".part";
        try
        {
            await using (var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous))
                await input.CopyToAsync(output, 1 << 20, stop);
            File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(from));
            File.Move(part, target, overwrite);
        }
        catch { File.Delete(part); throw; }
    }

    public static async Task<string?> MoveAsync(string from, string folder, string ifExists, CancellationToken stop)
    {
        RefuseProtected(from);
        var target = Target(from, folder, ifExists);
        if (target is null) return null;
        Directory.CreateDirectory(Full(folder));
        from = Full(from);
        if (File.Exists(from)) await Task.Run(() => File.Move(from, target, ifExists == "overwrite"), stop);
        else if (Path.GetPathRoot(from)!.Equals(Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase)) Directory.Move(from, target);
        else throw new FlowException("error.moveFolderDrive");
        return target;
    }

    public static string RenameTarget(string path, string name)
    {
        RefuseProtected(path);
        path = Full(path);
        if (!Path.Exists(path)) throw new FlowException("error.fileMissing", ("path", path));
        name = name.Trim();
        if (name.Length is 0 or > 255 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.TrimEnd('.', ' ') != name || name is "." or "..")
            throw new FlowException("error.nameInvalid", ("name", name));
        var target = Path.Combine(Path.GetDirectoryName(path)!, name);
        if (Path.Exists(target) && !target.Equals(path, StringComparison.OrdinalIgnoreCase)) throw new FlowException("error.targetExists", ("path", target));
        return target;
    }

    public static string Rename(string path, string name)
    {
        var target = RenameTarget(path, name);
        if (Directory.Exists(path)) Directory.Move(Full(path), target); else File.Move(Full(path), target);
        return target;
    }

    public static void CheckDelete(string path)
    {
        RefuseProtected(path);
        path = Full(path);
        if (!Path.Exists(path)) throw new FlowException("error.fileMissing", ("path", path));
        // Network and most removable drives have no Recycle Bin; Windows would delete for good.
        var root = Path.GetPathRoot(path)!;
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed) throw new FlowException("error.noRecycleBin", ("path", path));
    }

    public static void Recycle(string path)
    {
        CheckDelete(path);
        path = Full(path);
        // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI | WANTNUKEWARNING
        var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0\0", fFlags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000 };
        var code = SHFileOperation(ref op);
        if (code != 0 || op.fAnyOperationsAborted || Path.Exists(path)) throw new FlowException("error.recycleFailed", ("path", path), ("code", $"{code}"));
    }

    public static async Task<string> ReadAsync(string path, CancellationToken stop)
    {
        path = Full(path);
        if (!File.Exists(path)) throw new FlowException("error.fileMissing", ("path", path));
        if (new FileInfo(path).Length > MaxTextBytes) throw new FlowException("error.fileTooLarge", ("path", path), ("max", $"{MaxTextBytes / 1_000_000}"));
        return await File.ReadAllTextAsync(path, stop);
    }

    public static void CheckWrite(string path, string mode)
    {
        path = Full(path);
        if (Directory.Exists(path)) throw new FlowException("error.folderIsFile", ("path", path));
        if (mode == "create" && File.Exists(path)) throw new FlowException("error.targetExists", ("path", path));
        if (mode == "overwrite") RefuseProtected(path);
    }

    public static async Task WriteAsync(string path, string text, string mode, CancellationToken stop)
    {
        CheckWrite(path, mode);
        path = Full(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (mode == "append") { await File.AppendAllTextAsync(path, text + Environment.NewLine, stop); return; }
        var part = path + "." + Ids.New() + ".part";
        try { await File.WriteAllTextAsync(part, text, new UTF8Encoding(false), stop); File.Move(part, path, mode == "overwrite"); }
        catch { File.Delete(part); throw; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public nint hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
