using System.Diagnostics;
using System.IO.Pipes;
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

    internal static async Task<int> Main(string[] args)
    {
        if (args is ["--stage3f4-queue", var command, var root, var value])
            return await Stage3F4QueueFixture.RunAsync(command, root, value);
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
            if (operation == "cut")
            {
                await pipe.ConnectAsync(token);
                DownloadRecoveryCheckpoint.Observer = point =>
                {
                    if (point != request.Point) return;
                    using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                    writer.WriteLine($"{Environment.ProcessId}:{point}");
                    if (pipe.ReadByte() == -1) throw new IOException("The fixture controller disconnected.");
                    throw new InvalidOperationException("The controller must terminate the child at the checkpoint.");
                };
            }

            var profile = AppPaths.Create(Path.Combine(directory, "profile"));
            using var http = new HttpClient(new NoNetwork());
            using var services = AppServices.Create(profile, http, deferWorkStart: true);
            await services.Tools.Initialization.WaitAsync(token);
            var original = services.Queue.Find(request.Job) ?? throw new InvalidDataException("Fixture job is missing.");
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

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("The isolated profile does not fetch release data."));
    }
}
