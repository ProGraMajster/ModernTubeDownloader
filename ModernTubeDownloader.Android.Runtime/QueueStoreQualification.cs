#if QUEUE_QUALIFICATION
using System.Diagnostics;
using System.Text;
using Android.Database.Sqlite;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Android.Runtime;

public static class QueueStoreQualification
{
    private static readonly QueueRuntimeIdentity identity = new(new("fixture", "fixture", "fixture"),
        "fixture", "fixture", "fixture", "fixture", "fixture");

    private static LocalDownloadRequest NewRequest(string title) => new(1, Guid.NewGuid(), "https://example.test/media.mp4",
        "Fixture", "sample", title, "96×64", "automatic", new QueueDownloadPlan(new(1, "fixture", "fixture"), identity,
            YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.Ffprobe, [], "mp4", "fixture", "mp4", false, false, true));

    public static IReadOnlyList<LocalDownloadJob> Synthetic(string privateDirectory, int count) =>
        LocalQueueStore.QualificationSynthetic(Path.Combine(privateDirectory, Guid.NewGuid().ToString("N"), "bench.db"),
            Enumerable.Range(1, count).Select(i => NewRequest($"Synthetic media {i:D5}")), count);

    public static void Run(string privateDirectory) =>
        LocalQueueStore.QualificationRun(Path.Combine(privateDirectory, Guid.NewGuid().ToString("N")),
            NewRequest("One"), NewRequest("Two"), NewRequest("Three"), NewRequest("Rollback"), identity);
}

internal sealed partial class LocalQueueStore
{
    internal static IReadOnlyList<LocalDownloadJob> QualificationSynthetic(string path, IEnumerable<LocalDownloadRequest> requests, int count)
    {
        using var store = new LocalQueueStore(path);
        var timer = Stopwatch.StartNew();
        store.Transaction(() =>
        {
            foreach (var request in requests) store.Add(request);
            return true;
        });
        var write = timer.ElapsedMilliseconds;
        timer.Restart();
        var result = store.ReadAll();
        Require(result.Count == count, "SYNTHETIC_COUNT");
        Log($"SYNTHETIC rows={count} writeMs={write} readMs={timer.ElapsedMilliseconds}");
        return result;
    }

    internal static void QualificationRun(string root, LocalDownloadRequest one, LocalDownloadRequest two,
        LocalDownloadRequest three, LocalDownloadRequest rollback, QueueRuntimeIdentity runtime)
    {
        var path = Path.Combine(root, "store.db");
        DownloadAttempt first;
        using (var store = new LocalQueueStore(path))
        {
            Require(store.Add(one) && !store.Add(one) && store.Add(two) && store.Add(three), "ADMISSION");
            Require(store.ReadAll("Tw").Single().Request.JobId == two.JobId, "TITLE_SEARCH");
            var otherStore = new LocalQueueStore(path);
            using (otherStore)
            {
                var claims = new LocalDownloadJob?[2];
                Parallel.Invoke(() => claims[0] = store.Claim(runtime), () => claims[1] = otherStore.Claim(runtime));
                var claim = claims.Single(job => job is not null)!;
                Require(claim.Request.JobId == one.JobId && claim.AttemptCount == 1, "SINGLE_CLAIM");
                first = new(one.JobId, claim.AttemptId!.Value);
            }
            Require(store.Move(three.JobId, true) && store.RequestCancel(two.JobId, null), "REORDER_CANCEL");
            store.db.ExecSQL("""
                CREATE TRIGGER fault_insert AFTER INSERT ON jobs WHEN new.title='Rollback'
                BEGIN SELECT RAISE(ABORT,'qualification rollback'); END
                """);
            ExpectDbFailure(() => store.Add(rollback), "ROLLBACK");
            Require(store.Read(rollback.JobId) is null && store.ReadAll().Count == 3, "STATE_AFTER_ROLLBACK");
            Log("STORE_ADMISSION_REORDER_CLAIM_ROLLBACK_PASS");
        }

        using (var reopened = new LocalQueueStore(path))
        {
            Require(reopened.Claim(runtime) is null, "REOPEN_ACTIVE_OWNER");
            Require(reopened.End(first, DownloadJobState.Interrupted, DownloadFailure.Interrupted, "RESTART"), "INTERRUPT");
            Require(reopened.Retry(one.JobId) && reopened.Claim(runtime)?.Request.JobId == three.JobId, "RETRY_ORDER");
            var pending = reopened.Read(three.JobId)!;
            var owner = new DownloadAttempt(three.JobId, pending.AttemptId!.Value);
            var hash = new string('a', 64);
            Require(!reopened.BeginPublication(first, new("mp4", "media.mp4", 1, hash)), "STALE_ATTEMPT");
            Require(reopened.BeginPublication(owner, new("mp4", "media.mp4", 1, hash)), "PUBLICATION_INTENT");
            Require(reopened.ReadPublication(owner)?.Sha256 == hash && !reopened.RequestCancel(owner.JobId, owner.AttemptId), "JOURNAL_OWNER");
            var result = new DownloadArtifact(owner.AttemptId, owner.JobId, DownloadArtifactKind.PrimaryMedia,
                "mp4", true, DownloadArtifactState.Published, "media.mp4", 1, hash);
            Require(reopened.Complete(owner, result) && !reopened.End(owner, DownloadJobState.Cancelled,
                DownloadFailure.Cancelled, "STALE"), "TERMINAL_OWNER");

            var id = Guid.NewGuid();
            ExpectDbFailure(() => reopened.Transaction(() =>
            {
                using var pageCount = reopened.db.CompileStatement("PRAGMA page_count")!;
                var pages = pageCount.SimpleQueryForLong();
                using var limit = reopened.db.CompileStatement("PRAGMA max_page_count=" + Number(pages))!;
                Require(limit.SimpleQueryForLong() == pages, "PAGE_LIMIT");
                return reopened.Add(one with { JobId = id, Title = new string('X', 512 * 1024) });
            }), "BOUNDED_FULL");
            Require(reopened.Read(id) is null && reopened.Read(owner.JobId)?.Artifact == result, "STATE_AFTER_FULL");
            Log("STORE_REOPEN_TERMINAL_FULL_PASS");
        }

        // SQLiteDatabase.OPEN_READONLY (the Android platform constant).
        using (var readOnly = SQLiteDatabase.OpenDatabase(path, null, (DatabaseOpenFlags)1))
        {
            ExpectDbFailure(() => { readOnly!.ExecSQL("DELETE FROM jobs"); return true; }, "READ_ONLY");
        }
        using (var last = new LocalQueueStore(path)) Require(last.ReadAll().Count == 3, "STATE_AFTER_READ_ONLY");

        var broken = Path.Combine(root, "corrupt.db");
        var bytes = Encoding.ASCII.GetBytes("corrupt qualification data");
        File.WriteAllBytes(broken, bytes);
        ExpectDbFailure(() => { using var unexpected = new LocalQueueStore(broken); return true; }, "CORRUPTION");
        Require(File.ReadAllBytes(broken).SequenceEqual(bytes), "CORRUPTION_PRESERVED");
        Log("STORE_READ_ONLY_CORRUPTION_PASS");
    }

    private static void ExpectDbFailure(Func<bool> operation, string stage)
    {
        try { _ = operation(); }
        catch (Exception error) when (error is SQLiteException or InvalidDataException)
        {
            Log($"STORE_EXPECTED_ERROR {stage} {error.GetType().Name}");
            return;
        }
        throw new InvalidOperationException(stage);
    }

    private static void Require(bool condition, string stage)
    {
        if (!condition) throw new InvalidOperationException("STORE_QUALIFICATION_" + stage);
    }

    private static void Log(string text) => global::Android.Util.Log.Info("MTDQueueQualification", text);
}

public sealed partial class RuntimeSession
{
    public Task QualifyWatchdogAsync() => PerformAsync(RuntimeOperation.Diagnostic, "", async token =>
    {
        await ReadyAsync(token);
        var limits = new WorkerLimits(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(15));
        using var healthy = CancellationTokenSource.CreateLinkedTokenSource(token);
        healthy.CancelAfter(TimeSpan.FromSeconds(7));
        var samples = 0;
        try
        {
            await worker!.RunAsync(new("download", Fixture: "slow"), NewDirectory("operations"), row =>
            {
                if (row.GetProperty("event").GetString() == "progress" && Number(row, "downloaded") is > 0) samples++;
            }, healthy.Token, limits: limits);
            throw new InvalidOperationException("WATCHDOG_EXPECTED_CANCEL");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && healthy.IsCancellationRequested && samples > 1)
        {
            global::Android.Util.Log.Info("MTDQueueQualification", $"WATCHDOG_HEALTHY_PASS samples={samples} windowSec=7");
        }
        try
        {
            await worker!.RunAsync(new("lifecycle", Fixture: "wait"), NewDirectory("operations"), _ => { }, token, limits: limits);
            throw new InvalidOperationException("WATCHDOG_EXPECTED_TIMEOUT");
        }
        catch (TimeoutException error) when (error.Message == "WORKER_NO_PROGRESS")
        {
            global::Android.Util.Log.Info("MTDQueueQualification", "WATCHDOG_STALL_PASS");
        }
    });
}
#endif
