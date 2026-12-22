using System.Collections.Concurrent;

namespace FlowDesk.Core;

public static class Schedule
{
    /// <summary>The next start after <paramref name="after"/>, in the given time zone. Null when the trigger has no schedule.</summary>
    public static DateTimeOffset? Next(Trigger t, DateTimeOffset after, TimeZoneInfo zone)
    {
        if (t.Kind == "interval") return after.AddMinutes(t.Minutes);
        if (t.Kind is not ("daily" or "weekly")) return null;
        var time = TimeOnly.ParseExact(t.Time, "HH:mm");
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        for (var i = 0; i <= 8; i++, day = day.AddDays(1))
        {
            if (t.Kind == "weekly" && !t.Days.Contains(day.DayOfWeek)) continue;
            var local = day.ToDateTime(time);
            // Clocks go forward: 02:30 does not exist, so run at the first valid minute after it.
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
            // Clocks go back: 02:30 happens twice; the first one (larger offset) counts.
            var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
            var next = new DateTimeOffset(local, offset);
            if (next > after) return next;
        }
        return null;
    }
}

/// <summary>Starts workflows by time or file change while the app runs. A change is reported once the file has settled.</summary>
public sealed class TriggerHost : IDisposable
{
    private const int MaxPending = 1000;
    private readonly Action<string, Dictionary<string, string>> _fire;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = [];
    private readonly ITimer _timer;

    private sealed class Entry
    {
        public required Trigger Trigger;
        public required string Signature;
        public DateTimeOffset? Next;
        public FileSystemWatcher? Watcher;
        public readonly ConcurrentDictionary<string, DateTimeOffset> Pending = new(StringComparer.OrdinalIgnoreCase);
    }

    public TriggerHost(Action<string, Dictionary<string, string>> fire, TimeProvider? time = null)
    {
        _fire = fire;
        _time = time ?? TimeProvider.System;
        _timer = _time.CreateTimer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public DateTimeOffset? NextRun(string id) { lock (_gate) return _entries.GetValueOrDefault(id)?.Next; }

    public void Set(string id, Trigger trigger)
    {
        lock (_gate)
        {
            var signature = Json.Write(trigger);
            if (_entries.TryGetValue(id, out var old))
            {
                if (old.Signature == signature) return;
                old.Watcher?.Dispose();
                _entries.Remove(id);
            }
            if (!trigger.Enabled || trigger.Kind == "none") return;
            var entry = new Entry { Trigger = trigger, Signature = signature, Next = Schedule.Next(trigger, _time.GetUtcNow(), _time.LocalTimeZone) };
            if (trigger.Kind == "file") Watch(entry);
            _entries[id] = entry;
        }
    }

    public void Remove(string id) => Set(id, new Trigger());

    private void Watch(Entry entry)
    {
        if (!Directory.Exists(entry.Trigger.Folder)) return; // Tick tries again, for example after a disk is connected
        var watcher = new FileSystemWatcher(entry.Trigger.Folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, InternalBufferSize = 65536 };
        foreach (var p in entry.Trigger.Pattern.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) watcher.Filters.Add(p);
        void Seen(string path) { if (entry.Pending.Count < MaxPending) entry.Pending[path] = _time.GetUtcNow(); }
        watcher.Created += (_, e) => Seen(e.FullPath);
        watcher.Changed += (_, e) => Seen(e.FullPath);
        watcher.Renamed += (_, e) => { entry.Pending.TryRemove(e.OldFullPath, out var _); Seen(e.FullPath); };
        watcher.Deleted += (_, e) => entry.Pending.TryRemove(e.FullPath, out var _);
        watcher.Error += (_, _) => { lock (_gate) { watcher.Dispose(); if (entry.Watcher == watcher) entry.Watcher = null; } };
        watcher.EnableRaisingEvents = true;
        entry.Watcher = watcher;
    }

    private void Tick()
    {
        var due = new List<(string Id, Dictionary<string, string> Input)>();
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            foreach (var (id, e) in _entries)
            {
                if (e.Next <= now)
                {
                    due.Add((id, []));
                    e.Next = Schedule.Next(e.Trigger, now, _time.LocalTimeZone);
                }
                if (e.Trigger.Kind != "file") continue;
                if (e.Watcher is null) try { Watch(e); } catch (Exception ex) when (ex is IOException or ArgumentException) { }
                foreach (var (path, seen) in e.Pending)
                {
                    if (now - seen < TimeSpan.FromSeconds(e.Trigger.SettleSeconds)) continue;
                    if (Directory.Exists(path) || !File.Exists(path)) { e.Pending.TryRemove(path, out _); continue; }
                    if (!Readable(path)) { e.Pending[path] = now; continue; }
                    if (e.Pending.TryRemove(path, out _)) due.Add((id, new() { ["triggerFile"] = path }));
                }
            }
        }
        foreach (var (id, input) in due) _fire(id, input);
    }

    private static bool Readable(string path)
    {
        try { using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose()
    {
        _timer.Dispose();
        lock (_gate) { foreach (var e in _entries.Values) e.Watcher?.Dispose(); _entries.Clear(); }
    }
}
