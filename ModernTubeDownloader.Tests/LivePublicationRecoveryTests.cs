using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    private sealed class LiveOffline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            throw new HttpRequestException("No public network in this fixture.");
    }

    private sealed class LivePartLog(Action<string> checkpoint) : IAppLogger
    {
        public void Info(string message, string file = "", string member = "")
        {
            if (message.StartsWith("LIVE part verified ", StringComparison.Ordinal)) checkpoint("published");
        }
        public void Warning(string message, string file = "", string member = "") { }
        public void Error(string message, Exception? exception = null, string file = "", string member = "") { }
    }

    private static AppServices OpenLiveFixture(string home) =>
        AppServices.Create(AppPaths.Create(Path.Combine(home, "profile")), new HttpClient(new LiveOffline()), deferWorkStart: true);

    internal static async Task<int> LivePublicationChildAsync(string home, string mode)
    {
        if (!Path.IsPathFullyQualified(home) || !File.Exists(Path.Combine(home, "live.fixture")) ||
            mode is not ("published" or "session" or "history" or "raw" or "count" or "count100" or "changed" or
                "stage" or "journal" or "renamed" or "reconnect"))
            return 2;
        var measuring = mode is "count" or "count100" or "changed";
        var count = mode == "count100" ? 100 : measuring ? 10 : mode == "reconnect" ? 2 : 1;
        Environment.SetEnvironmentVariable("MTD_TEST_LIVE_PROBES", home);
        var paths = AppPaths.Create(Path.Combine(home, "profile"));
        await SaveCustomToolSettingsAsync(paths);
        using var app = OpenLiveFixture(home);
        await app.Tools.Initialization;
        var settings = app.Settings.Current;
        settings.TemporaryDirectory = Path.Combine(home, "work");
        settings.FinalOutputDirectory = Path.Combine(home, "output");
        if (mode == "reconnect")
        {
            settings.TemporaryDirectory = home + "/work";
            settings.FinalOutputDirectory = home + "/output";
        }
        settings.AutoResumeLiveAfterRestart = false;
        settings.PreservePartialLiveOnFailure = true;
        await app.Settings.SaveAsync();
        var published = 0;
        void Checkpoint(string point)
        {
            if (mode == "reconnect" && point == "published" && ++published == 2) point = "reconnect";
            if (mode != point) return;
            app.Live.SaveAsync().GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(home, "reached"), point);
            Thread.Sleep(TimeSpan.FromSeconds(60));
            throw new TimeoutException("Owner did not stop the LIVE child.");
        }

        var source = "https://example.test/live/active?behavior=" + (count > 1 ? "fail-always" : "natural");
        var metadata = await app.Metadata.AnalyzeAsync(source);
        app.Live.Add(source, metadata, "720", LiveStartPolicy.FromNow);
        var live = app.Live.TakePending()!;
        await app.Live.SaveAsync();
        var logger = new LivePartLog(Checkpoint);
        var process = new AsyncProcessRunner(logger);
        var runner = new YtDlpProcessRunner(process, app.Tools, logger);
        var executor = new LiveRecordingExecutor(app.Settings, runner, app.Metadata,
            new FfmpegService(process, app.Tools, logger), app.History, logger) { SaveSession = app.Live.SaveAsync };
        app.History.Recorded += entry => { if (entry.WasLiveRecording) Checkpoint("history"); };
        DownloadRecoveryCheckpoint.Observer = point =>
        {
            if (point == DownloadRecoveryPoint.ArtifactStaged) Checkpoint("stage");
            if (point == DownloadRecoveryPoint.JournalSaved) Checkpoint("journal");
            if (point == DownloadRecoveryPoint.PrimaryMediaRenamed) Checkpoint("renamed");
        };
        void Update(Action<LiveSession> apply, bool persist)
        {
            app.Live.Update(live.Id, apply, persist);
            if (!persist) return;
            if (live.Parts.Count != 0) Checkpoint("session");
            else if (live.State == LiveSessionState.Finalizing) Checkpoint("raw");
        }
        var samples = new List<object>();
        var timer = Stopwatch.StartNew();
        for (var index = 1; index <= count; index++)
        {
            live.AttemptCount = index;
            live.MaximumAttempts = count;
            if (mode == "changed" && index == count)
            {
                var previous = live.Parts[0];
                var stamp = File.GetLastWriteTimeUtc(previous);
                var bytes = File.ReadAllBytes(previous);
                "duration=6"u8.CopyTo(bytes);
                File.WriteAllBytes(previous, bytes);
                File.SetLastWriteTimeUtc(previous, stamp);
            }
            try { await executor.ExecuteAsync(live, Update, default); }
            catch (ExternalProcessException error) when (count > 1 && error.Result?.ExitCode == 1) { }
            Assert.Equal(index, live.Parts.Count);
            Assert.Equal(index, app.History.Snapshot().Count);
            if (mode == "changed" && index == count)
            {
                var previous = app.History.Find(live.Id, 1)!;
                Assert.Equal(8d, previous.DurationSeconds);
                Assert.NotEqual(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(previous.FinalPath))), previous.FileSha256);
            }
            var probes = File.ReadAllLines(Path.Combine(home, "ffprobe.tsv"));
            samples.Add(new { index, elapsedMs = timer.ElapsedMilliseconds, media = probes.Count(line => line.Contains("\tmedia\t")),
                duration = probes.Count(line => line.Contains("\tduration\t")), seconds = live.RecordedDuration.TotalSeconds });
            await File.WriteAllTextAsync(Path.Combine(home, "samples.json"), JsonSerializer.Serialize(samples));
        }
        await app.ShutdownAsync();
        return measuring ? 0 : 3;
    }

    private async Task RunLiveChildAsync(string mode, bool cut)
    {
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "live.fixture"), mode);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            ArgumentList = { typeof(Stage3FProcessHost).Assembly.Location, "--live-publication-child", root, mode }
        };
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        try
        {
            if (cut)
            {
                var reached = Path.Combine(root, "reached");
                while (!File.Exists(reached) && !process.HasExited) await Task.Delay(20, timeout.Token);
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(timeout.Token);
                    output.WriteLine($"LIVE cut={mode} child={process.Id}");
                    return;
                }
            }
            await process.WaitForExitAsync(timeout.Token);
            Assert.True(!cut && process.ExitCode == 0, $"Unexpected LIVE child exit {process.ExitCode}: {await errors}");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
    }

    [Theory]
    [InlineData("count")] [InlineData("changed")]
    public async Task LivePublicationRechecksOnlyModifiedParts(string mode)
    {
        await RunLiveChildAsync(mode, false);
        var counts = await File.ReadAllTextAsync(Path.Combine(root, "samples.json"));
        output.WriteLine(counts);
        using var rows = JsonDocument.Parse(counts);
        var last = rows.RootElement[9];
        Assert.Equal(mode == "changed" ? 78 : 80, last.GetProperty("seconds").GetInt32());
        Assert.Equal(mode == "changed" ? 21 : 20, last.GetProperty("media").GetInt32());
        Assert.Equal(0, last.GetProperty("duration").GetInt32());
    }

    [Fact]
    public async Task LivePublicationKeepsFirstPartWhenSecondIsInterrupted()
    {
        await RunLiveChildAsync("reconnect", true);
        var outputFolder = Path.Combine(root, "output");
        var identities = Directory.GetFiles(outputFolder, "*.mkv").ToDictionary(file => file, file => PublicationFileIdentity.Read(file));
        Assert.Equal(2, identities.Count);
        DownloadHistoryEntry[]? first = null;
        for (var restart = 1; restart <= 2; restart++)
        {
            using var app = OpenLiveFixture(root);
            await app.Tools.Initialization;
            var live = Assert.Single(app.Live.Snapshot());
            var rows = app.History.Snapshot().OrderBy(entry => entry.LivePartIndex).ToArray();
            await app.ShutdownAsync();
            Assert.Equal(3, live.PartIndex);
            Assert.Equal(16, live.RecordedDuration.TotalSeconds);
            Assert.Equal([1, 2], rows.Select(entry => entry.LivePartIndex));
            Assert.Equal(live.Parts, rows.Select(entry => entry.FinalPath));
            Assert.Equal(2, Directory.GetFiles(outputFolder, "*.mkv").Length);
            foreach (var row in rows)
            {
                Assert.Equal(live.Id, row.QueueItemId);
                Assert.True(row.WasPartial);
                Assert.Equal(identities[row.FinalPath], PublicationFileIdentity.Read(row.FinalPath));
                Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(row.FinalPath))), row.FileSha256);
            }
            if (first is not null) Assert.Equal(first.Select(row => row.CompletedAt), rows.Select(row => row.CompletedAt));
            first = rows;
        }
    }

    [Theory]
    [InlineData("raw")] [InlineData("published")] [InlineData("session")] [InlineData("history")]
    [InlineData("changed")] [InlineData("replaced")] [InlineData("missing")]
    [InlineData("journal")] [InlineData("stage")] [InlineData("renamed")] [InlineData("no-receipt")]
    public async Task LivePublicationSurvivesProcessExitAndTwoReopens(string mode)
    {
        var invalid = mode is "changed" or "replaced" or "missing" or "no-receipt";
        await RunLiveChildAsync(invalid ? "published" : mode, true);
        var destination = Path.Combine(root, "output");
        var file = mode is "raw" or "journal" or "stage" ? null : Assert.Single(Directory.GetFiles(destination, "*.mkv"));
        if (mode == "no-receipt")
        {
            var receipt = Assert.Single(Directory.GetFiles(Path.Combine(root, "profile", "publications"), "*.json"));
            File.Move(receipt, receipt + ".retained");
        }
        var original = file is null ? null : await File.ReadAllBytesAsync(file);
        if (mode == "changed") await File.AppendAllTextAsync(file!, "changed");
        if (mode is "replaced" or "missing") File.Move(file!, file + ".retained");
        if (mode == "replaced") File.Copy(file + ".retained", file!);
        var expected = File.Exists(file) ? await File.ReadAllBytesAsync(file!) : null;
        var identity = File.Exists(file) ? PublicationFileIdentity.Read(file!) : null;
        var observations = new List<(LiveSession Live, DownloadHistoryEntry[] History)>();
        for (var restart = 1; restart <= 2; restart++)
        {
            using var app = OpenLiveFixture(root);
            await app.Tools.Initialization;
            var session = Assert.Single(app.Live.Snapshot());
            var entries = app.History.Snapshot().ToArray();
            observations.Add((session, entries));
            if (mode is "stage" or "journal" && restart == 1)
            {
                file = Assert.Single(Directory.GetFiles(destination, "*.mkv"));
                expected = await File.ReadAllBytesAsync(file);
                identity = PublicationFileIdentity.Read(file);
            }
            output.WriteLine(JsonSerializer.Serialize(new { mode, restart, session.Id, session.PartIndex,
                state = session.State.ToString(), parts = session.Parts.Count, history = entries.Length,
                files = Directory.GetFiles(destination, "*.mkv").Length,
                sha256 = expected is null ? null : Convert.ToHexString(SHA256.HashData(expected)) }));
            await app.ShutdownAsync();
            Assert.Equal(expected is null ? 0 : 1, Directory.GetFiles(destination, "*.mkv").Length);
            if (expected is not null)
            {
                Assert.Equal(expected, await File.ReadAllBytesAsync(file!));
                Assert.Equal(identity, PublicationFileIdentity.Read(file!));
            }
            if (mode is "replaced" or "missing") Assert.Equal(original, await File.ReadAllBytesAsync(file + ".retained"));
        }
        foreach (var (session, history) in observations)
        {
            if (mode == "raw" || invalid)
            {
                Assert.Empty(session.Parts);
                Assert.Empty(history);
                if (invalid)
                {
                    Assert.False(string.IsNullOrEmpty(session.RecoveryWarningKey));
                    Assert.False(session.CanResume);
                }
                continue;
            }
            Assert.Equal(2, session.PartIndex);
            Assert.Equal(file, Assert.Single(session.Parts));
            var part = Assert.Single(history);
            Assert.Equal(session.Id, part.QueueItemId);
            Assert.True(part.WasLiveRecording);
            Assert.Equal(1, part.LivePartIndex);
            Assert.Equal(file, part.FinalPath);
            Assert.Equal(8d, part.DurationSeconds);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expected!)), part.FileSha256);
            Assert.Equal(observations[0].History[0].CompletedAt, part.CompletedAt);
        }
    }
}
