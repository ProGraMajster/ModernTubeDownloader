using System.Globalization;
using System.Text.Json;
using Android.Database;
using Android.Database.Sqlite;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Android.Runtime;

internal sealed partial class LocalQueueStore : IDisposable
{
    private const int Schema = 1;
    private const string Selection = """
        SELECT j.intent,j.state,j.attempt,j.attempts,j.created,j.updated,j.failure,j.error,j.artifact,j.cancel
        FROM jobs j
        """;
    private readonly object gate = new();
    private readonly SQLiteDatabase db;
    private readonly PreserveCorruption corruption = new();

    internal LocalQueueStore(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        db = SQLiteDatabase.OpenDatabase(file, null,
            DatabaseOpenFlags.CreateIfNecessary, corruption)
            ?? throw new IOException("QUEUE_OPEN_FAILED");
        try
        {
            db.SetForeignKeyConstraintsEnabled(true);
            if (!db.EnableWriteAheadLogging()) throw new IOException("QUEUE_WAL_UNAVAILABLE");
            db.ExecSQL("PRAGMA synchronous=FULL");
            Transaction(() =>
            {
                if (db.Version == 0) CreateSchema();
                if (db.Version != Schema) throw new InvalidDataException("QUEUE_SCHEMA_UNSUPPORTED");
                using var check = Query("PRAGMA quick_check(1)");
                if (!check.MoveToFirst() || check.GetString(0) != "ok")
                    throw new InvalidDataException("QUEUE_CORRUPT");
                return true;
            });
        }
        catch
        {
            db.Dispose();
            corruption.Dispose();
            throw;
        }
    }

    private void CreateSchema()
    {
        db.ExecSQL("""
            CREATE TABLE jobs (
                id TEXT PRIMARY KEY NOT NULL, target TEXT NOT NULL CHECK(target='Local'),
                intent TEXT NOT NULL, title TEXT NOT NULL, ordinal INTEGER NOT NULL,
                state INTEGER NOT NULL CHECK(state BETWEEN 0 AND 6), attempt TEXT,
                attempts INTEGER NOT NULL DEFAULT 0, created TEXT NOT NULL, updated TEXT NOT NULL,
                failure INTEGER, error TEXT, artifact TEXT, cancel INTEGER NOT NULL DEFAULT 0)
            """);
        db.ExecSQL("""
            CREATE TABLE attempts (
                id TEXT PRIMARY KEY NOT NULL, job TEXT NOT NULL REFERENCES jobs(id) ON DELETE CASCADE,
                runtime TEXT NOT NULL, started TEXT NOT NULL, ended TEXT,
                failure INTEGER, error TEXT, publication TEXT)
            """);
        db.ExecSQL("CREATE INDEX jobs_state_order ON jobs(state,ordinal,id)");
        db.ExecSQL("CREATE INDEX jobs_order ON jobs(ordinal,id)");
        db.ExecSQL("CREATE INDEX jobs_title ON jobs(title COLLATE NOCASE)");
        db.ExecSQL("CREATE INDEX attempts_job ON attempts(job,started)");
        db.ExecSQL("CREATE UNIQUE INDEX one_active_job ON jobs((1)) WHERE state IN (1,2)");
        db.Version = Schema;
    }

    internal bool Add(LocalDownloadRequest request) => Transaction(() =>
    {
        var existing = ReadCore(request.JobId);
        if (existing is not null)
        {
            if (Encode(existing.Request) != Encode(request)) throw new InvalidOperationException("QUEUE_ID_CONFLICT");
            return false;
        }
        var now = Now();
        Execute("""
            INSERT INTO jobs(id,target,intent,title,ordinal,state,created,updated)
            SELECT ?,'Local',?,?,COALESCE(MAX(ordinal),0)+1,0,?,? FROM jobs
            """, Id(request.JobId), Encode(request), request.Title, now, now);
        return true;
    });

    internal IReadOnlyList<LocalDownloadJob> ReadAll(string? titlePrefix = null)
    {
        lock (gate)
        {
            using var rows = titlePrefix is null
                ? Query(Selection + " ORDER BY j.ordinal,j.id")
                : Query(Selection + " WHERE j.title LIKE ? ESCAPE '!' ORDER BY j.ordinal,j.id",
                    titlePrefix.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
            var list = new List<LocalDownloadJob>();
            while (rows.MoveToNext()) list.Add(ReadRow(rows));
            return list;
        }
    }

    internal LocalDownloadJob? Read(Guid id)
    {
        lock (gate) return ReadCore(id);
    }

    internal IReadOnlyList<LocalDownloadJob> ReadActive()
    {
        lock (gate)
        {
            using var rows = Query(Selection + " WHERE j.state IN (1,2)");
            var result = new List<LocalDownloadJob>(1);
            while (rows.MoveToNext()) result.Add(ReadRow(rows));
            return result;
        }
    }

    private LocalDownloadJob? ReadCore(Guid id)
    {
        using var rows = Query(Selection + " WHERE j.id=?", Id(id));
        return rows.MoveToFirst() ? ReadRow(rows) : null;
    }

    internal LocalDownloadJob? Claim(QueueRuntimeIdentity runtime) => Transaction(() =>
    {
        using (var running = Query("SELECT 1 FROM jobs WHERE state IN (1,2) LIMIT 1"))
            if (running.MoveToFirst()) return null;

        LocalDownloadJob next;
        using (var rows = Query(Selection + " WHERE j.state=0 ORDER BY j.ordinal,j.id LIMIT 1"))
        {
            if (!rows.MoveToFirst()) return null;
            next = ReadRow(rows);
        }

        var owner = DownloadAttempt.Start(next.Request.JobId);
        var now = Now();
        Execute("INSERT INTO attempts(id,job,runtime,started) VALUES(?,?,?,?)", Id(owner.AttemptId),
            Id(owner.JobId), Encode(runtime), now);
        if (Execute("""
            UPDATE jobs SET state=1,attempt=?,attempts=attempts+1,updated=?,cancel=0,failure=NULL,error=NULL
            WHERE id=? AND state=0
            """, Id(owner.AttemptId), now, Id(owner.JobId)) != 1)
            throw new InvalidOperationException("QUEUE_CLAIM_LOST");
        return ReadCore(owner.JobId);
    });

    internal bool RequestCancel(Guid id, Guid? expectedAttempt) => Transaction(() =>
    {
        var job = ReadCore(id);
        if (job?.State == DownloadJobState.Queued && expectedAttempt is null)
            return Transition(job, DownloadJobState.Cancelled, DownloadFailure.Cancelled, "USER_CANCELLED");
        return job?.State == DownloadJobState.Running && job.AttemptId == expectedAttempt &&
            Execute("UPDATE jobs SET cancel=1,updated=? WHERE id=? AND attempt=? AND state=1",
                Now(), Id(id), expectedAttempt?.ToString("N")) == 1;
    });

    internal bool Retry(Guid id) => Transaction(() =>
    {
        var job = ReadCore(id);
        if (job is null || !DownloadJobTransitions.CanRetry(job.State)) return false;
        if (!Transition(job, DownloadJobState.Queued)) return false;
        Execute("UPDATE jobs SET attempt=NULL,cancel=0,ordinal=(SELECT COALESCE(MAX(ordinal),0)+1 FROM jobs) WHERE id=?", Id(id));
        return true;
    });

    internal bool Move(Guid id, bool earlier) => Transaction(() =>
    {
        long ordinal;
        using (var current = Query("SELECT ordinal FROM jobs WHERE id=? AND state=0", Id(id)))
        {
            if (!current.MoveToFirst()) return false;
            ordinal = current.GetLong(0);
        }
        var order = earlier ? "ordinal<? ORDER BY ordinal DESC" : "ordinal>? ORDER BY ordinal";
        using var other = Query("SELECT id,ordinal FROM jobs WHERE state=0 AND " + order + " LIMIT 1", Number(ordinal));
        if (!other.MoveToFirst()) return false;
        var peer = other.GetString(0);
        var peerOrdinal = other.GetLong(1);
        Execute("UPDATE jobs SET ordinal=?,updated=? WHERE id=?", Number(peerOrdinal), Now(), Id(id));
        Execute("UPDATE jobs SET ordinal=?,updated=? WHERE id=?", Number(ordinal), Now(), peer);
        return true;
    });

    internal bool Remove(Guid id) => Transaction(() =>
        Execute("DELETE FROM jobs WHERE id=? AND state NOT IN (1,2)", Id(id)) == 1);

    internal bool BeginPublication(DownloadAttempt owner, QueuePublication publication) => Transaction(() =>
    {
        var job = ReadCore(owner.JobId);
        if (job is null || job.CancellationRequested || !Owns(job, owner) ||
            !Transition(job, DownloadJobState.Publishing)) return false;
        Execute("UPDATE attempts SET publication=? WHERE id=?", Encode(publication), Id(owner.AttemptId));
        return true;
    });

    internal QueuePublication? ReadPublication(DownloadAttempt owner)
    {
        lock (gate)
        {
            using var row = Query("SELECT publication FROM attempts WHERE id=? AND job=?", Id(owner.AttemptId), Id(owner.JobId));
            return row.MoveToFirst() && !row.IsNull(0) ? Decode<QueuePublication>(row.GetString(0)) : null;
        }
    }

    internal bool Complete(DownloadAttempt owner, DownloadArtifact artifact) => Transaction(() =>
    {
        var job = ReadCore(owner.JobId);
        if (job is null || !Owns(job, owner) || job.State != DownloadJobState.Publishing ||
            artifact.JobId != owner.JobId || !Transition(job, DownloadJobState.Completed)) return false;
        Execute("UPDATE jobs SET artifact=? WHERE id=?", Encode(artifact), Id(owner.JobId));
        RecordEnd(owner, null, null);
        return true;
    });

    internal bool End(DownloadAttempt owner, DownloadJobState state, DownloadFailure failure, string error) => Transaction(() =>
    {
        var job = ReadCore(owner.JobId);
        if (job is null || !Owns(job, owner)) return false;
        if (job is { State: DownloadJobState.Running, CancellationRequested: true })
            (state, failure, error) = (DownloadJobState.Cancelled, DownloadFailure.Cancelled, "USER_CANCELLED");
        if (!Transition(job, state, failure, error)) return false;
        RecordEnd(owner, failure, error);
        return true;
    });

    private static bool Owns(LocalDownloadJob job, DownloadAttempt owner) =>
        DownloadJobTransitions.Owns(owner, job.Request.JobId, job.AttemptId, job.State);

    private bool Transition(LocalDownloadJob job, DownloadJobState state, DownloadFailure? failure = null, string? error = null) =>
        DownloadJobTransitions.Allows(job.State, state) &&
        Execute("UPDATE jobs SET state=?,updated=?,failure=?,error=? WHERE id=? AND state=?",
            Number((int)state), Now(), failure is { } kind ? Number((int)kind) : null, error,
            Id(job.Request.JobId), Number((int)job.State)) == 1;

    private void RecordEnd(DownloadAttempt owner, DownloadFailure? failure, string? error) =>
        Execute("UPDATE attempts SET ended=?,failure=?,error=? WHERE id=?", Now(),
            failure is { } kind ? Number((int)kind) : null, error, Id(owner.AttemptId));

    private T Transaction<T>(Func<T> action)
    {
        lock (gate)
        {
            db.BeginTransactionNonExclusive();
            try
            {
                var value = action();
                db.SetTransactionSuccessful();
                return value;
            }
            finally { db.EndTransaction(); }
        }
    }

    private ICursor Query(string sql, params string[] args) => db.RawQuery(sql, args)
        ?? throw new IOException("QUEUE_QUERY_FAILED");

    private int Execute(string sql, params string?[] values)
    {
        using var statement = db.CompileStatement(sql) ?? throw new IOException("QUEUE_STATEMENT_FAILED");
        for (var index = 0; index < values.Length; index++)
            if (values[index] is { } value) statement.BindString(index + 1, value);
            else statement.BindNull(index + 1);
        return statement.ExecuteUpdateDelete();
    }

    private static LocalDownloadJob ReadRow(ICursor row)
    {
        var request = Decode<LocalDownloadRequest>(row.GetString(0));
        if (request.Version != LocalDownloadRequest.CurrentVersion)
            throw new InvalidDataException("QUEUE_REQUEST_VERSION_UNSUPPORTED");
        return new(request, (DownloadJobState)row.GetInt(1), row.IsNull(2) ? null : Guid.ParseExact(row.GetString(2)!, "N"),
            row.GetInt(3), DateTimeOffset.Parse(row.GetString(4)!, CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(row.GetString(5)!, CultureInfo.InvariantCulture),
            row.IsNull(6) ? null : (DownloadFailure)row.GetInt(6), row.GetString(7),
            row.IsNull(8) ? null : Decode<DownloadArtifact>(row.GetString(8)), row.GetInt(9) != 0);
    }

    private static string Encode<T>(T value) => JsonSerializer.Serialize(value, RuntimePackage.Json);
    private static T Decode<T>(string? value) => JsonSerializer.Deserialize<T>(value ?? "", RuntimePackage.Json)
        ?? throw new InvalidDataException("QUEUE_RECORD_INVALID");

    private static string Id(Guid id) => id.ToString("N");
    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    private static string Number(long number) => number.ToString(CultureInfo.InvariantCulture);

    public void Dispose()
    {
        lock (gate)
        {
            db.Dispose();
            corruption.Dispose();
        }
    }

    private sealed class PreserveCorruption : Java.Lang.Object, IDatabaseErrorHandler
    {
        // SQLite surfaces the corruption to the caller. The default handler would delete the file.
        public void OnCorruption(SQLiteDatabase? database) { }
    }
}
