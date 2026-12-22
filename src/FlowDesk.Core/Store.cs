using Microsoft.Data.Sqlite;

namespace FlowDesk.Core;

public sealed record RunInfo(string Id, string WorkflowId, string WorkflowName, string Mode, string Trigger, DateTimeOffset StartedAt, long DurationMs, string Status, Message? Error, int Steps);

/// <summary>Workflows, history, approvals and settings in one SQLite file.</summary>
public sealed class Store : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly Lock _gate = new();

    public Store(string file)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, Pooling = false }.ToString());
        _db.Open();
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"));
        if (version > 1) { _db.Dispose(); throw new InvalidDataException("The data file was written by a newer FlowDesk version."); }
        Execute("""
            PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;
            CREATE TABLE IF NOT EXISTS workflows(id TEXT PRIMARY KEY, json TEXT NOT NULL, updated TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS runs(id TEXT PRIMARY KEY, workflow TEXT NOT NULL, name TEXT NOT NULL, mode TEXT NOT NULL, trigger TEXT NOT NULL, started TEXT NOT NULL, duration INTEGER NOT NULL, status TEXT NOT NULL, error TEXT, steps INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS runs_started ON runs(started);
            CREATE TABLE IF NOT EXISTS steps(run TEXT NOT NULL REFERENCES runs(id) ON DELETE CASCADE, n INTEGER NOT NULL, json TEXT NOT NULL, PRIMARY KEY(run, n)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS approvals(workflow TEXT PRIMARY KEY, hash TEXT NOT NULL, approved TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            PRAGMA user_version=1;
            """);
        // Runs that were active when the app ended did not finish.
        Execute("UPDATE runs SET status='stopped' WHERE status='running'");
    }

    public List<Workflow> Workflows() => Query("SELECT json FROM workflows ORDER BY updated DESC", r => Json.Read<Workflow>(r.GetString(0)));
    public Workflow? Workflow(string id) => Query("SELECT json FROM workflows WHERE id=$a", r => Json.Read<Workflow>(r.GetString(0)), id).FirstOrDefault();
    public void Save(Workflow flow) => Execute("INSERT INTO workflows VALUES($a,$b,$c) ON CONFLICT(id) DO UPDATE SET json=$b, updated=$c", flow.Id, Json.Write(flow), Now());
    public void DeleteWorkflow(string id) => Execute("DELETE FROM workflows WHERE id=$a; DELETE FROM approvals WHERE workflow=$a", id);

    public string? Approval(string workflow) => Scalar("SELECT hash FROM approvals WHERE workflow=$a", workflow) as string;
    public void Approve(string workflow, string hash) => Execute("INSERT INTO approvals VALUES($a,$b,$c) ON CONFLICT(workflow) DO UPDATE SET hash=$b, approved=$c", workflow, hash, Now());

    public string? Setting(string key) => Scalar("SELECT value FROM settings WHERE key=$a", key) as string;
    public void SetSetting(string key, string value) => Execute("INSERT INTO settings VALUES($a,$b) ON CONFLICT(key) DO UPDATE SET value=$b", key, value);

    public void StartRun(RunInfo run) => Execute("INSERT INTO runs VALUES($a,$b,$c,$d,$e,$f,0,'running',NULL,0)",
        run.Id, run.WorkflowId, run.WorkflowName, run.Mode, run.Trigger, run.StartedAt.ToUniversalTime().ToString("O"));

    public void AddSteps(string run, IReadOnlyList<StepResult> steps)
    {
        if (steps.Count == 0) return;
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO steps SELECT $run, COALESCE(MAX(n),0)+1, $json FROM steps WHERE run=$run";
            cmd.Parameters.AddWithValue("$run", run);
            var json = cmd.Parameters.Add("$json", SqliteType.Text);
            foreach (var s in steps) { json.Value = Json.Write(s); cmd.ExecuteNonQuery(); }
            tx.Commit();
        }
    }

    public void EndRun(string id, long duration, string status, Message? error, int steps) =>
        Execute("UPDATE runs SET duration=$b, status=$c, error=$d, steps=$e WHERE id=$a", id, duration, status, error is null ? null : Json.Write(error), steps);

    public List<RunInfo> Runs(string? workflow, int limit = 200) => Query(
        "SELECT * FROM runs WHERE $a IS NULL OR workflow=$a ORDER BY started DESC LIMIT $b",
        r => new RunInfo(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), DateTimeOffset.Parse(r.GetString(5), System.Globalization.CultureInfo.InvariantCulture),
            r.GetInt64(6), r.GetString(7), r.IsDBNull(8) ? null : Json.Read<Message>(r.GetString(8)), r.GetInt32(9)), workflow, limit);

    public List<StepResult> Steps(string run) => Query("SELECT json FROM steps WHERE run=$a ORDER BY n", r => Json.Read<StepResult>(r.GetString(0)), run);
    public void ClearHistory() => Execute("DELETE FROM runs WHERE status<>'running'; VACUUM");
    /// <summary>Keeps the newest runs so that the file does not grow without limit.</summary>
    public void Prune(int keep = 1000) => Execute("DELETE FROM runs WHERE status<>'running' AND id NOT IN (SELECT id FROM runs ORDER BY started DESC LIMIT $a)", keep);

    private static string Now() => DateTimeOffset.UtcNow.ToString("O");

    private SqliteCommand Command(string sql, object?[] args)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (char)('a' + i), args[i] ?? DBNull.Value);
        return cmd;
    }
    private void Execute(string sql, params object?[] args) { lock (_gate) { using var c = Command(sql, args); c.ExecuteNonQuery(); } }
    private object? Scalar(string sql, params object?[] args) { lock (_gate) { using var c = Command(sql, args); return c.ExecuteScalar(); } }
    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params object?[] args)
    {
        lock (_gate)
        {
            using var c = Command(sql, args);
            using var r = c.ExecuteReader();
            var list = new List<T>();
            while (r.Read()) list.Add(map(r));
            return list;
        }
    }
    public void Dispose() => _db.Dispose();
}
