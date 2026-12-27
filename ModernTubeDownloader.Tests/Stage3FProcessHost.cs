using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

internal static class Stage3FProcessHost
{
    internal sealed record Request(Guid Job, DownloadRecoveryPoint Point);
    internal sealed record Observation(int Pid, Guid Job, Guid Session, DownloadStatus Before, DownloadStatus After,
        string? Final, string? Error, DownloadHistoryEntry[] History, DownloadArchiveEntry[] Archive, bool ShutdownBlocked);
    internal sealed record MetadataObservation(int Pid, MetadataRow[] Rows);
    internal sealed record MetadataRow(Guid Id, Guid Session, DownloadStatus Status, string Sha256);

    internal static async Task<int> Main(string[] args)
    {
        if (args is ["--live-publication-child", var liveRoot, var liveMode])
            return await WorkflowIntegrationTests.LivePublicationChildAsync(liveRoot, liveMode);
        if (args is ["--remote-admission-cut", var fixture, var stage, var requestId, var channel])
            return await WebRemoteAdmissionTests.CutAsync(fixture, stage, requestId, channel);
        if (args is ["--stage3p-cut", var skipHome, var skipPoint])
            return await Stage3PFileTests.ChildAsync(skipHome, skipPoint);
        if (args is ["--stage3m-cache-child", var expertProfile, var cacheMode])
            return await Stage3MCacheTests.ChildAsync(expertProfile, cacheMode);
        if (args is ["--stage3f4-queue", var command, var root, var value])
            return await Stage3F4QueueFixture.RunAsync(command, root, value);
        if (args is ["--stage3f5-child", var profileDirectory, var mode, var metadataChannel] &&
            mode is "cut" or "observe" && Guid.TryParseExact(metadataChannel, "N", out _))
            return await RunMetadataAsync(profileDirectory, mode, metadataChannel);
        if (args is ["--stage3j-comments-child", var commentsDirectory, var commentsChannel] &&
            Guid.TryParseExact(commentsChannel, "N", out _))
            return await RunCommentsPublicationAsync(commentsDirectory, commentsChannel);
        if (args is not [ "--stage3f-child", var directory, var operation, var pipeName ] ||
            operation is not ("cut" or "observe" or "retry" or "again" or "blocked") ||
            !Guid.TryParseExact(pipeName, "N", out _) ||
            !File.Exists(Path.Combine(directory, "fixture.json"))) return 2;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            var token = timeout.Token;
            var request = JsonSerializer.Deserialize<Request>(await File.ReadAllTextAsync(Path.Combine(directory, "fixture.json"), token))!;
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            var packagingTrace = Path.Combine(directory, "packaging-checkpoints.txt");
            var tracePackaging = File.Exists(packagingTrace);
            void RecordCheckpoints(DownloadRecoveryPoint point)
            {
                if (tracePackaging) File.AppendAllLines(packagingTrace, [point.ToString()]);
                if (point == DownloadRecoveryPoint.PlaylistJoinStarted)
                    File.AppendAllLines(Path.Combine(directory, "join-starts.txt"), [Environment.ProcessId.ToString()]);
                if (point == DownloadRecoveryPoint.HistorySaved &&
                    (request.Point is DownloadRecoveryPoint.PlaylistJoinStarted or DownloadRecoveryPoint.PlaylistJoinVerified or
                         DownloadRecoveryPoint.ArtifactAdopted || File.Exists(Path.Combine(directory, "join-starts.txt"))))
                    File.AppendAllLines(Path.Combine(directory, "join-history.txt"), [Environment.ProcessId.ToString()]);
                if (point == DownloadRecoveryPoint.WorkingAudioStarted)
                    File.AppendAllLines(Path.Combine(directory, "audio-starts.txt"), [Environment.ProcessId.ToString()]);
                if (point == DownloadRecoveryPoint.HistorySaved && File.Exists(Path.Combine(directory, "audio-starts.txt")))
                    File.AppendAllLines(Path.Combine(directory, "audio-history.txt"), [Environment.ProcessId.ToString()]);
            }
            if (operation == "cut") await AcknowledgeCutAsync(pipe, request.Point, token, RecordCheckpoints);
            else DownloadRecoveryCheckpoint.Observer = RecordCheckpoints;

            var profile = AppPaths.Create(Path.Combine(directory, "profile"));
            using var http = new HttpClient(new NoNetwork());
            using var services = Stage3OReplay.Exists(directory) ? new Stage3OReplay(directory) { BlockJsonWrite = File.Exists(Path.Combine(directory, "sponsor-default")) }.Open(profile, http)
                : AppServices.Create(profile, http, deferWorkStart: true);
            if (File.Exists(Path.Combine(directory, "sponsor-test")))
                services.VODExecutor.SponsorApi = new(() => new Stage3QRecoveryTests.ChildHandler(directory));
            await services.Tools.Initialization.WaitAsync(token);
            var original = services.Queue.Find(request.Job) ?? throw new InvalidDataException("Fixture job is missing.");
            await services.RefreshRecovery;
            if (operation == "cut" && request.Point is >= DownloadRecoveryPoint.JsonRefreshIntent and <= DownloadRecoveryPoint.JsonRefreshReferences)
            {
                var preview = await services.RefreshJson.PreviewAsync(request.Job, token);
                await services.RefreshJson.CommitAsync(preview, token);
                throw new InvalidOperationException("Expected a JSON refresh checkpoint.");
            }
            var before = original.Status;
            if (operation == "blocked")
            {
                var previous = Path.Combine(directory, "history-before-obstruction.json");
                if (File.Exists(profile.HistoryFile)) File.Move(profile.HistoryFile, previous);
                Directory.CreateDirectory(profile.HistoryFile);
            }
            if (operation is "retry" or "blocked" && !services.Queue.Retry(request.Job))
                throw new InvalidOperationException($"Could not explicitly retry {before}.");
            if (operation != "observe") await services.StartWorkAsync();
            if (operation is "cut" or "retry" or "blocked")
            {
                using var wake = new SemaphoreSlim(0);
                void OnChanged(object? sender, EventArgs args) => wake.Release();
                services.Queue.Changed += OnChanged;
                try
                {
                    while (services.Queue.Find(request.Job)?.Status is not (DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Interrupted))
                        await wake.WaitAsync(token);
                }
                finally { services.Queue.Changed -= OnChanged; }
            }
            var shutdownBlocked = false;
            try { await services.ShutdownAsync(); }
            catch (AggregateException error) when (operation == "blocked" && Directory.Exists(profile.HistoryFile) &&
                error.Flatten().InnerExceptions.All(reason => reason is IOException or UnauthorizedAccessException))
            {
                shutdownBlocked = true;
                Console.WriteLine(error);
            }
            var job = services.Queue.Find(request.Job)!;
            var archived = (await services.Archives.SearchAsync("fixture", "", 20, token)).ToArray();
            var result = new Observation(Environment.ProcessId, job.Id, job.JobSessionId, before, job.Status, job.FinalFile,
                job.FailureTechnicalSummary, services.History.Snapshot().ToArray(), archived, shutdownBlocked);
            await File.WriteAllTextAsync(Path.Combine(directory, operation + ".json"), JsonSerializer.Serialize(result), token);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally { DownloadRecoveryCheckpoint.Observer = null; }
    }

    internal static string SyntheticCommentResponse => """
        {"extractor_key":"Youtube","id":"mtd3i000001","webpage_url":"https://www.youtube.com/watch?v=mtd3i000001",
        "comments":[{"id":"c0","text":"Komentarz 😀","timestamp":1797438800,"author":"PRIVATE_TEST_AUTHOR"},
        {"id":"c1","text":"Odpowiedź","parent":"c0"}]}
        """;

    private static async Task<int> RunCommentsPublicationAsync(string directory, string pipeName)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = timeout.Token;
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            await AcknowledgeCutAsync(pipe, DownloadRecoveryPoint.MetadataSidecarRenamed, token);
            var paths = AppPaths.Create(Path.Combine(directory, "profile"));
            var logger = new NullAppLogger();
            var item = (await new QueuePersistenceService(paths, logger).LoadAsync(token)).Single();
            var file = Path.Combine(directory, "source-021.mp4");
            var comments = LocalVideoComments.Parse(SyntheticCommentResponse, item.VideoId);
            var inputs = await DownloadOutputArtifacts.PrepareAsync(item, new(Metadata: true) { Comments = true },
                false, null, directory, file, [], token, comments);
            var archive = new DownloadArchiveReceipt("fixture", new("youtube", item.VideoId), item.Id);
            await new DownloadArtifactPublisher(paths, null).PublishAsync(item, directory, item.OutputDirectory!,
                "commented.mp4", inputs, false, Settings.FileConflictBehavior.Fail, token, archive);
            return 3;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { DownloadRecoveryCheckpoint.Observer = null; }
    }

    private static async Task<int> RunMetadataAsync(string directory, string operation, string pipeName)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var token = timeout.Token;
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            if (operation == "cut")
            {
                var point = Enum.Parse<DownloadRecoveryPoint>(await File.ReadAllTextAsync(Path.Combine(directory, "cut.txt"), token));
                await AcknowledgeCutAsync(pipe, point, token);
            }
            var profile = AppPaths.Create(Path.Combine(directory, "profile"));
            var store = new QueuePersistenceService(profile, new NullAppLogger());
            var rows = await store.LoadAsync(token);
            if (store.LoadFailed || rows.Count == 0) throw new InvalidDataException("Metadata fixture did not load.");
            if (operation == "cut")
            {
                rows[0].RawMetadataJson = Stage3F5QueueTests.Payload('z');
                rows[0].Status = DownloadStatus.Finalizing;
                await store.SaveAsync(rows, token);
                throw new InvalidOperationException("The requested checkpoint was not reached.");
            }
            var observed = new List<MetadataRow>();
            foreach (var row in rows)
                observed.Add(new(row.Id, row.JobSessionId, row.Status, Convert.ToHexStringLower(SHA256.HashData(
                    Encoding.UTF8.GetBytes(await store.ReadRawMetadataAsync(row, token))))));
            Console.WriteLine(JsonSerializer.Serialize(new MetadataObservation(Environment.ProcessId, observed.ToArray())));
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { DownloadRecoveryCheckpoint.Observer = null; }
    }

    internal static async Task AcknowledgeCutAsync(NamedPipeClientStream pipe, DownloadRecoveryPoint expected, CancellationToken token,
        Action<DownloadRecoveryPoint>? observe = null)
    {
        await pipe.ConnectAsync(token);
        DownloadRecoveryCheckpoint.Observer = point =>
        {
            observe?.Invoke(point);
            if (point != expected) return;
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            writer.WriteLine($"{Environment.ProcessId}:{point}");
            if (pipe.ReadByte() == -1) throw new IOException("The fixture controller disconnected.");
            throw new InvalidOperationException("The controller must terminate the child at the checkpoint.");
        };
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("The isolated profile does not fetch release data."));
    }
}
