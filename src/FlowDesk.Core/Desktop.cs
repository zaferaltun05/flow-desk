using System.Runtime.InteropServices;

namespace FlowDesk.Core;

/// <summary>Actions that need the interactive desktop. The app supplies clipboard and notification.</summary>
public interface IDesktop
{
    Task<string> GetClipboardAsync();
    Task SetClipboardAsync(string text);
    void Notify(string title, string text);
}

/// <summary>Keyboard and mouse through SendInput.</summary>
public static class DesktopInput
{
    private static readonly Dictionary<string, ushort> Keys = BuildKeys();

    private static Dictionary<string, ushort> BuildKeys()
    {
        var k = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ctrl"] = 0x11, ["Alt"] = 0x12, ["Shift"] = 0x10, ["Win"] = 0x5B,
            ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Esc"] = 0x1B, ["Space"] = 0x20, ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Insert"] = 0x2D,
            ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["PrintScreen"] = 0x2C,
        };
        for (var c = 'A'; c <= 'Z'; c++) k[c.ToString()] = c;
        for (var c = '0'; c <= '9'; c++) k[c.ToString()] = c;
        for (var i = 1; i <= 12; i++) k[$"F{i}"] = (ushort)(0x6F + i);
        return k;
    }

    public static ushort[] ParseShortcut(string text)
    {
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > 5) throw new FlowException("error.keysInvalid", ("value", text));
        return [.. parts.Select(p => Keys.TryGetValue(p, out var code) ? code : throw new FlowException("error.keysInvalid", ("value", text)))];
    }

    public static void Press(string shortcut)
    {
        var keys = ParseShortcut(shortcut);
        Send([.. keys.Select(k => Key(k, 0, Extended(k))), .. keys.Reverse().Select(k => Key(k, 0, 2 | Extended(k)))]);
    }

    private static uint Extended(ushort key) => key is >= 0x21 and <= 0x2E or 0x5B ? 1u : 0u;

    public static async Task TypeAsync(string text, CancellationToken stop)
    {
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            stop.ThrowIfCancellationRequested();
            if (c == '\n') Press("Enter");
            else Send([Key(0, c, 4), Key(0, c, 4 | 2)]);
            await Task.Delay(4, stop);
        }
    }

    public static void Move(int x, int y)
    {
        // MOVE | ABSOLUTE | VIRTUALDESK: 0..65535 over all monitors.
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        if (x < left || y < top || x >= left + width || y >= top + height) throw new FlowException("error.outsideScreen", ("x", $"{x}"), ("y", $"{y}"));
        Send([Mouse((int)Math.Ceiling((x - left) * 65536.0 / width), (int)Math.Ceiling((y - top) * 65536.0 / height), 0x1 | 0x8000 | 0x4000)]);
    }

    public static void Click(int x, int y, string button)
    {
        Move(x, y);
        var (down, up) = button == "right" ? (0x8u, 0x10u) : (0x2u, 0x4u);
        for (var i = button == "double" ? 2 : 1; i > 0; i--) Send([Mouse(0, 0, down), Mouse(0, 0, up)]);
    }

    private static INPUT Key(ushort vk, ushort scan, uint flags) => new() { type = 1, u = new() { ki = new() { wVk = vk, wScan = scan, dwFlags = flags } } };
    private static INPUT Mouse(int x, int y, uint flags) => new() { type = 0, u = new() { mi = new() { dx = x, dy = y, dwFlags = flags } } };

    private static void Send(INPUT[] input)
    {
        // Windows returns fewer events when the target window runs as administrator.
        if (SendInput((uint)input.Length, input, Marshal.SizeOf<INPUT>()) != input.Length) throw new FlowException("error.inputBlocked");
    }

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
}
