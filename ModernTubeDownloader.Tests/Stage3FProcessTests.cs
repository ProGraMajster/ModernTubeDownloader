using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3FProcessTests
{
    [Theory]
    [InlineData("ArtifactRenamed", "recover", true)]
    [InlineData("ArtifactRenamed", "recover", false)]
    [InlineData("ArtifactRenamed", "tamper", true)]
    [InlineData("JournalSaved", "recover", true)]
    [InlineData("ArtifactStaged", "recover", true)]
    [InlineData("ArtifactStaged", "collision", true)]
    [InlineData("CompanionPublished", "recover", true)]
    [InlineData("ArtifactsPublished", "blocked", true)]
    [InlineData("HistorySaved", "recover", true)]
    [InlineData("ArchiveSaved", "recover", true)]
    [InlineData("HttpPrefixSaved", "matching", false)]
    [InlineData("HttpPrefixSaved", "changed", false)]
    [InlineData("HttpPrefixSaved", "changed-prefix", false)]
    [InlineData("HttpBeyondPrefix", "matching", false)]
    [InlineData("ArtifactRenamed", "worker", false)]
    [InlineData("CompanionPublished", "keep", true)]
    [InlineData("CompanionPublished", "missing-original", true)]
    [InlineData("CompanionPublished", "keep-collision", false)]
    [InlineData("ArtifactRenamed", "audio-only", false)]
    [InlineData("ArtifactRenamed", "lost-queue-metadata", false)]
    [InlineData("ArtifactRenamed", "lost-queue-metadata-MetadataWriteStarted", false)]
    [InlineData("ArtifactRenamed", "lost-queue-metadata-MetadataReady", false)]
    [InlineData("ArtifactRenamed", "lost-queue-metadata-MetadataCommitted", false)]
    [InlineData("PlaylistMetadataRenamed", "playlist-metadata", false)]
    [InlineData("MetadataSidecarRenamed", "comment-sidecar", true)]
    [Trait("Fixture", "Stage3FProcess")]
    public async Task RealProcessDeathUsesDurableDownloadFacts(string checkpoint, string scenario, bool archive)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3F_EVIDENCE") is not { Length: > 0 } evidence) return;
        var point = Enum.Parse<DownloadRecoveryPoint>(checkpoint);
        var transfer = point is DownloadRecoveryPoint.HttpPrefixSaved or DownloadRecoveryPoint.HttpBeyondPrefix;
        var worker = scenario == "worker";
        var keep = scenario is "keep" or "missing-original" or "keep-collision";
        var audioOnly = scenario == "audio-only";
        var playlistMetadata = scenario == "playlist-metadata";
        var commentSidecar = scenario == "comment-sidecar";
        const string lostMetadataScenario = "lost-queue-metadata";
        var lostMetadata = scenario.StartsWith(lostMetadataScenario, StringComparison.Ordinal);
        var metadataPoint = lostMetadata && scenario.Length > lostMetadataScenario.Length
            ? Enum.Parse<DownloadRecoveryPoint>(scenario[(lostMetadataScenario.Length + 1)..]) : (DownloadRecoveryPoint?)null;
        var directory = Directory.CreateDirectory(Path.Combine(evidence, $"{checkpoint}-{scenario}-{archive}-{Guid.NewGuid():N}")).FullName;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var paths = AppPaths.Create(Path.Combine(directory, "profile"));
        paths.EnsureCreated();
        var output = Directory.CreateDirectory(Path.Combine(directory, "out")).FullName;
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Tool("YTDLP");
        settings.Current.CustomFfmpegPath = Tool("FFMPEG");
        settings.Current.CustomFfprobePath = Tool("FFPROBE");
        settings.Current.CustomDenoPath = Tool("DENO");
        settings.Current.TemporaryDirectory = Path.Combine(directory, "work");
        settings.Current.FinalOutputDirectory = output;
        settings.Current.RetryFailedDownloads = false;
        settings.Current.AutoResumeAfterRestart = false;
        settings.Current.QueuePaused = false;
        settings.Current.SaveMetadataJsonSidecar = false;
        await settings.SaveAsync(token);

        var initial = await CreateMedia("initial", "96x64");
        var replacement = scenario is "changed" or "keep" ? await CreateMedia("replacement", "160x96") : initial;
        var requests = new ConcurrentQueue<(string Path, string Method, string Range)>();
        var validators = new ConcurrentQueue<string>();
        var activeNativeRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int[] workerPids = [];
        var replaced = false;
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/origin.html", () =>
        {
            requests.Enqueue(("/origin.html", "GET", ""));
            return Results.Text("""<title>Stage 3F</title><video src="/movie.mp4"></video>""", "text/html");
        });
        server.MapMethods("/movie.mp4", ["GET", "HEAD"], async (HttpContext http) =>
        {
            requests.Enqueue(("/movie.mp4", http.Request.Method, http.Request.Headers.Range.ToString()));
            if (HttpMethods.IsGet(http.Request.Method)) validators.Enqueue(http.Request.Headers.IfRange.ToString());
            var changed = Volatile.Read(ref replaced);
            if (worker && !changed && HttpMethods.IsGet(http.Request.Method))
            {
                http.Response.ContentType = "video/mp4";
                http.Response.ContentLength = initial.LongLength;
                await http.Response.Body.WriteAsync(initial.AsMemory(0, 65_536), http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);
                activeNativeRequest.TrySetResult();
                await Task.Delay(Timeout.Infinite, http.RequestAborted);
                return;
            }
            await Results.File(changed ? replacement : initial, "video/mp4",
                entityTag: new(changed ? "\"generation-b\"" : "\"generation-a\""), enableRangeProcessing: true).ExecuteAsync(http);
        });
        await server.StartAsync(token);
        var origin = server.Urls.Single();
        var media = transfer
            ? new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Workflow: new(Transfer: new(Continue: true),
                Network: new(Proxy: YtDlpProxyMode.Direct, WithoutCredentials: true)))
            : new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: keep || audioOnly ? YtDlpAudioFormat.M4a : null,
                Output: new(Template: "one.%(ext)s", Metadata: !keep && (point == DownloadRecoveryPoint.CompanionPublished || commentSidecar))
                    { Comments = commentSidecar ? true : null },
                Workflow: archive ? new(Archive: new("fixture", DownloadArchiveMode.DownloadAgain)) : null)
                { KeepVideo = keep ? true : audioOnly ? false : null };
        var item = DownloadPreparation.PrepareVideo(new() { Id = "fixture", Title = "fixture", WebpageUrl =
                origin + (transfer ? "/movie.mp4" : "/origin.html") }, QualityPreset.Find("best"),
            PreferredVideoContainer.Auto, media: media, hasExplicitMedia: true);
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, settings.Current.LegacyArguments);
        if (lostMetadata) item.RawMetadataJson = Stage3F5QueueTests.Payload('a');
        PlaylistMetadataPublication.Plan? playlistPlan = null;
        if (playlistMetadata)
        {
            var list = new PlaylistMetadata("list", "Fixture list", "Fixture", origin + "/origin.html", null, [])
                { Description = "A description for the playlist." };
            playlistPlan = PlaylistMetadataPublication.Preview(list, [item],
                new(Metadata: true, Description: true, PlaylistMetafiles: true), settings.Current)!;
            using var thumbnails = new ThumbnailCacheService(paths, new NullAppLogger());
            await new PlaylistMetadataPublication(paths, null).PrepareAsync(playlistPlan, list, [item], thumbnails, token);
            await File.WriteAllTextAsync(Path.Combine(output, playlistPlan.BaseName + ".json"), "foreign file", token);
        }
        await new QueuePersistenceService(paths, new NullAppLogger()).SaveAsync([item], token);
        await File.WriteAllTextAsync(Path.Combine(directory, "fixture.json"),
            JsonSerializer.Serialize(new Stage3FProcessHost.Request(item.Id, point)), token);
        var previousOriginal = Path.Combine(output, "one.original.mp4");
        if (commentSidecar) await File.WriteAllTextAsync(Path.Combine(output, "foreign.json"), "foreign file", token);
        if (audioOnly || scenario == "keep-collision")
            await File.WriteAllTextAsync(previousOriginal, "Existed before this job.", token);

        using var pipe = new NamedPipeServerStream(item.Id.ToString("N"), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var killed = await Run("cut", pipe);
        var seenBefore = requests.Count;
        var validatorsBefore = validators.Count;
        if (commentSidecar)
        {
            Assert.True(File.Exists(Path.Combine(output, "one.json")));
            Assert.False(File.Exists(Path.Combine(output, "one.mp4")));
        }
        if (playlistPlan is not null)
        {
            Assert.True(File.Exists(Path.Combine(output, "one.mp4")));
            Assert.True(File.Exists(Path.Combine(output, playlistPlan.BaseName + " (2).description")));
            Assert.False(File.Exists(Path.Combine(output, playlistPlan.BaseName + " (2).json")));
        }
        int? metadataCutPid = null;
        if (metadataPoint is { } cut)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "cut.txt"), cut.ToString(), token);
            var name = Guid.NewGuid().ToString("N");
            using var metadataPipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            metadataCutPid = await Run("cut", metadataPipe, cut, name);
        }
        if (lostMetadata)
        {
            var store = new QueuePersistenceService(paths, new NullAppLogger());
            var saved = Assert.Single(await store.LoadAsync(token));
            Assert.Equal(item.Id, saved.Id);
            Assert.Equal(item.JobSessionId, saved.JobSessionId);
            var expected = Stage3F5QueueTests.Payload(metadataPoint == DownloadRecoveryPoint.MetadataCommitted ? 'z' : 'a');
            Assert.Equal(expected, await store.ReadRawMetadataAsync(saved, token));
            var reference = Assert.IsType<QueueMetadataReference>(saved.MetadataContent!.Current.Reference);
            var blob = Path.Combine(paths.RootDirectory, "QueueMetadata", reference.Id.ToString("N") + ".blob");
            Assert.Equal(Hash(Encoding.UTF8.GetBytes(expected)), Hash(await File.ReadAllBytesAsync(blob, token)));
            File.Move(blob, Path.Combine(directory, "retained-queue-metadata.blob"));
        }
        if (worker) Volatile.Write(ref replaced, true);
        var observed = await Observe("observe");
        Assert.Equal(DownloadStatus.Interrupted, observed.Before);
        Assert.Equal(seenBefore, requests.Count);
        var finalPath = Path.Combine(output, keep || audioOnly ? "one.m4a" : "one.mp4");
        string? part = null;
        string? preserved = null;
        long prefixLength = 0;
        if (transfer)
        {
            part = Assert.Single(Directory.GetFiles(settings.Current.TemporaryDirectory, "*.part", SearchOption.AllDirectories));
            var receipt = Assert.Single(Directory.GetFiles(settings.Current.TemporaryDirectory, "verified-http.json", SearchOption.AllDirectories));
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(receipt, token));
            prefixLength = json.RootElement.GetProperty("bytes").GetInt64();
            var bytes = await File.ReadAllBytesAsync(part, token);
            Assert.Equal(initial.AsSpan(0, bytes.Length).ToArray(), bytes);
            if (point == DownloadRecoveryPoint.HttpPrefixSaved) Assert.Equal(prefixLength, bytes.LongLength);
            else Assert.True(bytes.LongLength > prefixLength);
            Assert.Equal("\"generation-a\"", json.RootElement.GetProperty("eTag").GetString());
            if (scenario == "changed-prefix")
            {
                bytes[^1] ^= 0xff;
                await File.WriteAllBytesAsync(part, bytes, token);
            }
            preserved = Hash(bytes);
            Volatile.Write(ref replaced, scenario == "changed");
        }
        else if (point == DownloadRecoveryPoint.JournalSaved)
        {
            var path = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications"), "*.json"));
            using var journal = JsonDocument.Parse(await File.ReadAllBytesAsync(path, token));
            Assert.Equal(1, journal.RootElement.GetProperty("version").GetInt32());
            Assert.All(journal.RootElement.GetProperty("entries").EnumerateArray().ToArray(),
                entry => Assert.False(entry.TryGetProperty("identity", out _)));
        }
        else if (scenario == "tamper")
        {
            var bytes = await File.ReadAllBytesAsync(finalPath, token);
            bytes[^1] ^= 0xff;
            await File.WriteAllBytesAsync(finalPath, bytes, token);
            preserved = Hash(bytes);
        }
        else if (keep)
        {
            var original = Assert.Single(Directory.GetFiles(output, "*.original.mp4"), path =>
                scenario != "keep-collision" || path != previousOriginal);
            Assert.Equal(Hash(initial), Hash(await File.ReadAllBytesAsync(original, token)));
            Assert.Empty(Directory.GetFiles(output, "*.m4a"));
            if (scenario == "missing-original") File.Move(original, Path.Combine(directory, "removed-original.mp4"));
            if (scenario == "keep") Volatile.Write(ref replaced, true);
        }
        else if (scenario == "collision")
        {
            var bytes = "unrelated destination"u8.ToArray();
            await File.WriteAllBytesAsync(finalPath, bytes, token);
            preserved = Hash(bytes);
        }
        else if (scenario == "blocked")
        {
            var oldHistory = Path.Combine(directory, "history-before-obstruction.json");
            var blocked = await Observe("blocked");
            Assert.NotEqual(DownloadStatus.Completed, blocked.After);
            Assert.True(blocked.ShutdownBlocked);
            Assert.Empty(blocked.History);
            Assert.Empty(blocked.Archive);
            Assert.Equal(seenBefore, requests.Count);
            Directory.Move(paths.HistoryFile, Path.Combine(directory, "retained-history-obstacle"));
            if (File.Exists(oldHistory)) File.Copy(oldHistory, paths.HistoryFile);
        }

        var recovered = await Observe("retry");
        var reopened = await Observe("again");
        Assert.Equal(item.JobSessionId, reopened.Session);
        if (scenario is "tamper" or "collision" or "missing-original")
        {
            Assert.NotEqual(DownloadStatus.Completed, recovered.After);
            Assert.NotEqual(DownloadStatus.Completed, reopened.After);
            Assert.Empty(reopened.History);
            Assert.Empty(reopened.Archive);
            if (scenario == "missing-original") Assert.Empty(Directory.GetFiles(output));
            else Assert.Equal(preserved, Hash(await File.ReadAllBytesAsync(finalPath, token)));
        }
        else
        {
            Assert.True(recovered.After == DownloadStatus.Completed, recovered.Error ?? recovered.After.ToString());
            Assert.Equal(DownloadStatus.Completed, reopened.After);
            Assert.Equal(recovered.Final, reopened.Final);
            if (!keep && !audioOnly)
                Assert.Equal(Hash(replaced ? replacement : initial), Hash(await File.ReadAllBytesAsync(reopened.Final!, token)));
            var row = Assert.Single(reopened.History, row => row.QueueItemId == item.Id && row.FinalPath == reopened.Final);
            if (point is DownloadRecoveryPoint.HistorySaved or DownloadRecoveryPoint.ArchiveSaved)
                Assert.Equal(Assert.Single(observed.History).CompletedAt, row.CompletedAt);
            Assert.Equal(archive ? 1 : 0, reopened.Archive.Length);
            if (archive)
            {
                var entry = Assert.Single(reopened.Archive);
                Assert.Equal(item.Id, entry.JobId);
                Assert.Equal(DownloadArchiveOrigin.VerifiedPublication, entry.Origin);
                Assert.Equal(new("html5mediaembed", "origin-1"), entry.Identity);
                if (point == DownloadRecoveryPoint.ArchiveSaved) Assert.Equal(Assert.Single(observed.Archive), entry);
            }
            Assert.Equal(playlistMetadata ? 4 : scenario == "keep-collision" || commentSidecar ? 3 : point == DownloadRecoveryPoint.CompanionPublished || audioOnly ? 2 : 1,
                Directory.GetFiles(output).Length);
            if (commentSidecar)
            {
                Assert.Equal("foreign file", await File.ReadAllTextAsync(Path.Combine(output, "foreign.json"), token));
                using var sidecar = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(output, "one.json"), token));
                Assert.Equal("unsupported", sidecar.RootElement.GetProperty("comments").GetProperty("status").GetString());
                Assert.Equal(0, sidecar.RootElement.GetProperty("comments").GetProperty("count").GetInt32());
                Assert.Single(row.Artifacts!.Value, artifact => artifact.Kind == DownloadArtifactKind.Metadata);
            }
            if (playlistPlan is not null)
            {
                Assert.Equal("foreign file", await File.ReadAllTextAsync(Path.Combine(output, playlistPlan.BaseName + ".json"), token));
                Assert.Equal("A description for the playlist.", await File.ReadAllTextAsync(
                    Path.Combine(output, playlistPlan.BaseName + " (2).description"), token));
                using var playlistOutput = JsonDocument.Parse(await File.ReadAllTextAsync(
                    Path.Combine(output, playlistPlan.BaseName + " (2).json"), token));
                Assert.Equal(item.VideoId, playlistOutput.RootElement.GetProperty("entries")[0].GetProperty("id").GetString());
                Assert.Single(playlistOutput.RootElement.GetProperty("entries").EnumerateArray());
            }
            if (audioOnly || scenario == "keep-collision")
                Assert.Equal("Existed before this job.", await File.ReadAllTextAsync(previousOriginal, token));
            if (keep || audioOnly)
            {
                var artifacts = row.Artifacts!.Value;
                var audio = Assert.Single(artifacts, artifact => artifact.Kind == DownloadArtifactKind.PrimaryMedia);
                Assert.Equal("m4a", audio.Format);
                await VerifyStreams(audio.Path!, "audio");
                if (keep)
                {
                    var original = Assert.Single(artifacts, artifact => artifact.Kind == DownloadArtifactKind.AdditionalMedia);
                    Assert.True(original.Required);
                    Assert.NotEqual(original.Id, audio.Id);
                    Assert.Equal(initial.LongLength, original.Bytes);
                    Assert.Equal(Hash(initial), original.Sha256);
                    Assert.Equal(Hash(initial), Hash(await File.ReadAllBytesAsync(original.Path!, token)));
                    Assert.Equal("h264", original.MediaProbe?.VideoCodec);
                    Assert.Equal("aac", original.MediaProbe?.AudioCodec);
                    await VerifyStreams(original.Path!, "audio", "video");
                }
                else Assert.Single(artifacts);
            }
        }
        var subsequent = requests.Skip(seenBefore).ToArray();
        if (worker)
        {
            Assert.NotEmpty(workerPids);
            Assert.Equal("", Assert.Single(subsequent, request => request is ("/movie.mp4", "GET", _)).Range);
        }
        else if (!transfer) Assert.Empty(subsequent);
        else
        {
            var useRange = point == DownloadRecoveryPoint.HttpPrefixSaved && scenario != "changed-prefix";
            Assert.Equal(useRange ? $"bytes={prefixLength}-" : "", Assert.Single(subsequent).Range);
            Assert.Equal(useRange ? "\"generation-a\"" : "", Assert.Single(validators.Skip(validatorsBefore)));
            if (scenario is "changed" or "changed-prefix" || point == DownloadRecoveryPoint.HttpBeyondPrefix)
                Assert.Equal(preserved, Hash(await File.ReadAllBytesAsync(part!, token)));
        }
        await File.WriteAllTextAsync(Path.Combine(directory, "evidence.json"), JsonSerializer.Serialize(new
        {
            controller = Environment.ProcessId, killed, reopened = new[] { observed.Pid, recovered.Pid, reopened.Pid },
            item.Id, item.JobSessionId, checkpoint = worker ? "Native HTTP response in progress" : checkpoint,
            scenario, archive, metadataCutPid, metadataCheckpoint = metadataPoint?.ToString(), prefixLength, retainedSha256 = preserved, workerPids,
            expectedMediaSha256 = Hash(replaced ? replacement : initial), requestsBefore = seenBefore,
            requestsAfter = subsequent.Select(entry => new { entry.Path, entry.Method, entry.Range }),
            ifRangeAfter = validators.Skip(validatorsBefore),
            state = reopened.After.ToString(), history = reopened.History.Length, archiveCount = reopened.Archive.Length
        }, new JsonSerializerOptions { WriteIndented = true }), token);

        async Task<Stage3FProcessHost.Observation> Observe(string operation)
        {
            await Run(operation, null);
            var row = JsonSerializer.Deserialize<Stage3FProcessHost.Observation>(
                await File.ReadAllTextAsync(Path.Combine(directory, operation + ".json"), token))!;
            Assert.NotEqual(Environment.ProcessId, row.Pid);
            Assert.Equal(item.Id, row.Job);
            Assert.Equal(item.JobSessionId, row.Session);
            return row;
        }

        async Task<int> Run(string operation, NamedPipeServerStream? channel, DownloadRecoveryPoint? metadataCut = null, string? metadataPipeName = null)
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true
            };
            foreach (var argument in new[] { typeof(Stage3FProcessHost).Assembly.Location,
                metadataCut is null ? "--stage3f-child" : "--stage3f5-child", directory, operation,
                metadataPipeName ?? item.Id.ToString("N") })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync(token);
            var trace = process.StandardOutput.ReadToEndAsync(token);
            try
            {
                var exited = process.WaitForExitAsync(token);
                if (channel is not null)
                {
                    var connected = channel.WaitForConnectionAsync(token);
                    Assert.Same(connected, await Task.WhenAny(connected, exited));
                    await connected;
                    if (worker)
                    {
                        if (await Task.WhenAny(activeNativeRequest.Task, exited).WaitAsync(token) == exited)
                            throw new InvalidOperationException($"Fixture exited before the native HTTP response: {await errors}");
                    }
                    else
                    {
                        using var reader = new StreamReader(channel, leaveOpen: true);
                        var ready = reader.ReadLineAsync(token).AsTask();
                        if (await Task.WhenAny(ready, exited) == exited)
                            throw new InvalidOperationException($"Fixture exited before {metadataCut ?? point}: {await errors}");
                        Assert.Equal($"{process.Id}:{metadataCut ?? point}", await ready);
                    }
                    var children = ChildrenOf(process.Id);
                    if (metadataCut is null) workerPids = children.Select(child => child.Id).ToArray();
                    process.Kill();
                    await exited;
                    foreach (var child in children)
                        using (child)
                        {
                            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                            await child.WaitForExitAsync(deadline.Token);
                        }
                    Assert.NotEqual(0, process.ExitCode);
                }
                else
                {
                    await exited;
                    Assert.True(process.ExitCode == 0, await errors);
                }
                var logName = metadataCut is null ? operation : "metadata-cut";
                await File.WriteAllTextAsync(Path.Combine(directory, logName + ".log"), (await trace) + (await errors), token);
                return process.Id;
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    await process.WaitForExitAsync(CancellationToken.None);
                }
            }
        }

        async Task<byte[]> CreateMedia(string title, string size)
        {
            var path = Path.Combine(directory, title + ".mp4");
            var command = new AsyncProcessRunner(new NullAppLogger());
            var generated = await command.RunAsync(new(Tool("FFMPEG"),
                ["-v", "error", "-f", "lavfi", "-i", $"testsrc2=s={size}:r=10:d=1",
                 "-f", "lavfi", "-i", "sine=frequency=440:duration=1", "-threads", "1",
                 "-c:v", "libx264", "-c:a", "aac", "-movflags", "faststart", path]), token);
            Assert.True(generated.IsSuccess, generated.StandardErrorText);
            var bytes = await File.ReadAllBytesAsync(path, token);
            if (!transfer && !worker) return bytes;
            var box = bytes.Length;
            Array.Resize(ref bytes, 17 * 1024 * 1024);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(box, 4), bytes.Length - box);
            "free"u8.CopyTo(bytes.AsSpan(box + 4, 4));
            return bytes;
        }

        async Task VerifyStreams(string path, params string[] expected)
        {
            var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(new(Tool("FFPROBE"),
                ["-v", "error", "-show_entries", "stream=codec_type", "-of", "csv=p=0", path]), token);
            Assert.True(result.IsSuccess, result.StandardErrorText);
            Assert.Equal(expected, result.StandardOutput.Order(StringComparer.Ordinal));
        }
    }

    private static string Tool(string kind) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + kind));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static Process[] ChildrenOf(int parent)
    {
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot.IsInvalid) throw new InvalidOperationException("Could not inspect fixture child processes.");
        var owners = new List<(int Pid, int Parent)>();
        var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
        if (Process32First(snapshot, ref entry))
            do { owners.Add((entry.ProcessId, entry.ParentId)); } while (Process32Next(snapshot, ref entry));
        var matched = new HashSet<int> { parent };
        while (owners.Where(entry => matched.Contains(entry.Parent)).Count(entry => matched.Add(entry.Pid)) > 0) { }
        matched.Remove(parent);
        return matched.Select(pid =>
        {
            try { return Process.GetProcessById(pid); }
            catch (ArgumentException) { return null; }
        }).OfType<Process>().ToArray();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size, Usage, ProcessId;
        public nint HeapId;
        public int ModuleId, Threads, ParentId, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW")]
    private static extern bool Process32First(Microsoft.Win32.SafeHandles.SafeFileHandle snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW")]
    private static extern bool Process32Next(Microsoft.Win32.SafeHandles.SafeFileHandle snapshot, ref ProcessEntry entry);
}
