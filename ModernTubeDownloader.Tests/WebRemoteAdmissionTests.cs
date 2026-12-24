using System.Collections.Immutable;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Tests;

public sealed class WebRemoteAdmissionTests : IDisposable
{
    private readonly AppPaths paths = AppPaths.Create(Path.Combine(Path.GetTempPath(), "mtd-admission-" + Guid.NewGuid().ToString("N")));
    private readonly NullAppLogger logger = new();
    private static readonly WebRemoteHost.AddRequest Command = new(
        "https://www.youtube.com/watch?v=fixture&token=private-canary", "best", "Auto", "full", null, null);
    private static QueueAdmissionKey Key() => WebRemoteAdmission.Key(Guid.CreateVersion7(), Command);
    private static DownloadQueueItem Job(string name) => new() { VideoId = name, Title = name };

    public WebRemoteAdmissionTests() => paths.EnsureCreated();
    public void Dispose() => Directory.Delete(paths.RootDirectory, recursive: true);

    private async Task<DownloadQueueService> OpenAsync()
    {
        var queue = new DownloadQueueService(new QueuePersistenceService(paths, logger), logger);
        await queue.LoadAsync();
        return queue;
    }

    private static Task<QueueAdmissionResult> Admit(DownloadQueueService queue, QueueAdmissionKey key,
        params DownloadQueueItem[] candidates) => queue.AdmitAsync(key, candidates, true, () => true, default);

    private async Task WithHttpAsync(Func<AppServices, HttpClient, Task> test)
    {
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            app.Settings.Current.WebRemoteBindAddress = "127.0.0.1";
            app.Settings.Current.WebRemotePort = WebRemoteIntegrationTests.FreeLoopbackPort();
            app.Settings.Current.EnableWebRemote = true;
            app.Settings.Current.FinalOutputDirectory = Path.Combine(paths.RootDirectory, "output");
            app.Settings.Current.TemporaryDirectory = Path.Combine(paths.RootDirectory, "temp");
            await app.WebRemote.ReconcileAsync();
            Assert.True(app.WebRemote.IsRunning, app.WebRemote.LastError);
            await app.Tools.Initialization;
            using var client = new HttpClient { BaseAddress = new Uri(app.WebRemote.Address!), Timeout = TimeSpan.FromSeconds(20) };
            await test(app, client);
        }
        finally { await app.ShutdownAsync(); }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, Guid key, object command)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/queue/add")
        {
            Content = command is string json ? new StringContent(json, Encoding.UTF8, "application/json") : JsonContent.Create(command)
        };
        request.Headers.Add("Idempotency-Key", key.ToString("D"));
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task HttpDuplicateHasStableResponseAcrossTokenRotationDesktopRemovalAndApplicationRestart()
    {
        await WebRemoteIntegrationTests.ConfigureFakeToolsAsync(paths);
        var id = Guid.CreateVersion7();
        var request = Command with { Url = "https://www.youtube.com/watch?v=fixture-preset" };
        string? acknowledgement = null;
        string? oldCredential = null;
        await WithHttpAsync(async (app, client) =>
        {
            using var unauthorized = await PostAsync(client, id, request);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            oldCredential = app.WebRemote.Token;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldCredential);
            var embeddedUser = new UriBuilder("https://www.youtube.com/watch?v=fixture-preset")
                { UserName = "synthetic-user", Password = "dummy" }.Uri.AbsoluteUri;
            using var refusedV1 = await PostAsync(client, id, request with { Url = embeddedUser });
            using var refusedLegacy = await client.PostAsJsonAsync("/api/queue/add", request with { Url = embeddedUser });
            using var refusedLive = await client.PostAsJsonAsync("/api/live/analyze", new { url = embeddedUser });
            foreach (var refused in new[] { refusedV1, refusedLegacy, refusedLive })
            {
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.DoesNotContain("synthetic-user", await refused.Content.ReadAsStringAsync());
            }
            Assert.Empty(app.Live.Snapshot());
            foreach (var invalid in new[]
            {
                """{"url":"https://youtu.be/example","quality":"best","container":"Auto","rangeMode":"full","output":"local"}""",
                """{"url":"https://youtu.be/example","quality":"best","quality":"720","container":"Auto","rangeMode":"full"}""",
                """{"url":"https://example.test/other","quality":"best","container":"Auto","rangeMode":"full"}"""
            })
            {
                using var rejected = await PostAsync(client, id, invalid);
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            }
            using var oversized = await PostAsync(client, id, new string('a', 8193));
            Assert.Equal(413, (int)oversized.StatusCode);
            Assert.Empty(app.Queue.Snapshot());
            using var response = await PostAsync(client, id, request);
            acknowledgement = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, acknowledgement);
            using var parsed = JsonDocument.Parse(acknowledgement);
            Assert.Equal(id, parsed.RootElement.GetProperty("requestId").GetGuid());
            Assert.Equal(1, parsed.RootElement.GetProperty("added").GetInt32());
            Assert.DoesNotContain("fingerprint", acknowledgement);
            Assert.DoesNotContain("youtube.com", acknowledgement);
            var accepted = Assert.Single(app.Queue.Snapshot());
            Assert.NotNull(accepted.YtDlpOptionSnapshot);
            using var same = await PostAsync(client, id, request);
            Assert.Equal(acknowledgement, await same.Content.ReadAsStringAsync());
            using var mismatch = await PostAsync(client, id, request with { Quality = "720" });
            Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
            Assert.True(app.Queue.Remove(accepted.Id));
            await app.Queue.SaveAsync();
            app.WebRemote.RegenerateToken();
            using var revoked = await PostAsync(client, id, request);
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        });
        await WithHttpAsync(async (app, client) =>
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldCredential);
            using var old = await PostAsync(client, id, request);
            Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
            client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            client.DefaultRequestHeaders.Add("X-MTD-Request", "1");
            client.DefaultRequestHeaders.Authorization = null;
            using var paired = await client.PostAsJsonAsync("/api/pair", new { code = app.WebRemote.Pairing.Snapshot.Code });
            paired.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Remove("X-MTD-Request");
            using var denied = await PostAsync(client, id, request);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            client.DefaultRequestHeaders.Add("X-MTD-Request", "1");
            using var replay = await PostAsync(client, id, request);
            replay.EnsureSuccessStatusCode();
            Assert.Equal(acknowledgement, await replay.Content.ReadAsStringAsync());
            Assert.Empty(app.Queue.Snapshot());
        });
    }

    [Fact]
    public async Task ExpiredReceiptIsRejectedBeforeReevaluatingAnUnavailablePreset()
    {
        await WebRemoteIntegrationTests.ConfigureFakeToolsAsync(paths);
        var issued = DateTimeOffset.UtcNow.AddHours(-25);
        var id = Guid.CreateVersion7(issued);
        var request = Command with { PresetId = Guid.NewGuid() };
        var key = WebRemoteAdmission.Key(id, request);
        var ledger = QueueAdmissions.Empty.Append(new(key.RequestId, key.Fingerprint, 1, 0, false), issued.ToUnixTimeMilliseconds());
        await new QueuePersistenceService(paths, logger).SaveAdmissionAsync([], ledger, () => { }, default);
        await WithHttpAsync(async (app, client) =>
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.WebRemote.Token);
            for (var index = 0; index < 2; index++)
            {
                using var response = await PostAsync(client, id, request);
                Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
                Assert.Contains("idempotency-expired", await response.Content.ReadAsStringAsync());
            }
            using var fresh = await PostAsync(client, Guid.CreateVersion7(), request);
            Assert.Equal(HttpStatusCode.Conflict, fresh.StatusCode);
            Assert.Contains("presetUnavailable", await fresh.Content.ReadAsStringAsync());
            Assert.Empty(app.Queue.Snapshot());
        });
    }

    internal static async Task<int> CutAsync(string fixture, string stage, string requestId, string channel)
    {
        if (!Guid.TryParseExact(fixture, "N", out _) || !Guid.TryParseExact(requestId, "D", out var id) ||
            !Guid.TryParseExact(channel, "N", out _) || stage is not ("MetadataReady" or "MetadataCommitted")) return 2;
        var profile = AppPaths.Create(Path.Combine(Path.GetTempPath(), "mtd-admission-" + fixture));
        if (!File.Exists(profile.QueueFile)) return 2;
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var pipe = new NamedPipeClientStream(".", channel, PipeDirection.InOut);
        await Stage3FProcessHost.AcknowledgeCutAsync(pipe, Enum.Parse<DownloadRecoveryPoint>(stage), lifetime.Token);
        var log = new NullAppLogger();
        var queue = new DownloadQueueService(new QueuePersistenceService(profile, log), log);
        await queue.LoadAsync(lifetime.Token);
        await queue.AdmitAsync(WebRemoteAdmission.Key(id, Command), [Job("committed")], true, () => true, lifetime.Token);
        return 3; // The parent must terminate this process at the acknowledged checkpoint.
    }

    [Theory]
    [InlineData("MetadataReady")]
    [InlineData("MetadataCommitted")]
    public async Task ProcessCutBeforeOrAfterAtomicReplaceRecoversExactlyOneAdmission(string stage)
    {
        await AtomicJsonFile.WriteAsync(paths.QueueFile, Array.Empty<DownloadQueueItem>());
        var before = await File.ReadAllBytesAsync(paths.QueueFile);
        var key = Key();
        var fixture = Path.GetFileName(paths.RootDirectory)["mtd-admission-".Length..];
        var channel = Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(channel, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { typeof(Stage3FProcessHost).Assembly.Location, "--remote-admission-cut",
                     fixture, stage, key.RequestId.ToString("D"), channel })
            start.ArgumentList.Add(argument);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var token = timeout.Token;
        using var child = Process.Start(start)!;
        var errors = child.StandardError.ReadToEndAsync(token);
        try
        {
            var exited = child.WaitForExitAsync(token);
            var connected = pipe.WaitForConnectionAsync(token);
            if (await Task.WhenAny(exited, connected) == exited)
                throw new InvalidOperationException("Admission child exited early. " + await errors);
            await connected;
            using var reader = new StreamReader(pipe, leaveOpen: true);
            Assert.Equal($"{child.Id}:{stage}", await reader.ReadLineAsync(token));
            child.Kill();
            await exited;
            Assert.NotEqual(0, child.ExitCode);
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); }
        }
        Assert.Equal(before, await File.ReadAllBytesAsync(paths.QueueFile + ".legacy", token));
        if (stage == "MetadataReady") Assert.Equal(before, await File.ReadAllBytesAsync(paths.QueueFile, token));
        var reopened = await OpenAsync();
        var retry = await Admit(reopened, key, Job("committed"));
        Assert.Equal(stage == "MetadataReady" ? QueueAdmissionState.Accepted : QueueAdmissionState.Replayed, retry.State);
        var retained = Assert.Single(reopened.Snapshot());
        var again = await OpenAsync();
        Assert.Equal(QueueAdmissionState.Replayed, (await Admit(again, key, Job("retry"))).State);
        Assert.Equal(retained.Id, Assert.Single(again.Snapshot()).Id);
    }

    [Fact]
    public void FingerprintDependsOnAllTypedRequestFieldsIncludingInheritAndOverride()
    {
        var key = Key();
        var reordered = JsonSerializer.Deserialize<WebRemoteHost.AddRequest>(
            """{"rangeMode":"full","container":"Auto","quality":"best","url":"https://www.youtube.com/watch?v=fixture&token=private-canary"}""",
            JsonSerializerOptions.Web)!;
        Assert.Equal(key, WebRemoteAdmission.Key(key.RequestId, reordered));
        foreach (var other in new[]
        {
            Command with { Url = "https://youtu.be/other" }, Command with { Quality = "720" },
            Command with { Container = "Mkv" }, Command with { RangeMode = "custom" },
            Command with { From = "00:00:01" }, Command with { To = "00:00:06" },
            Command with { UseSubtitleDefaults = false }, Command with { UseSponsorBlockDefaults = true },
            Command with { PresetId = Guid.NewGuid() }
        })
            Assert.NotEqual(key.Fingerprint, WebRemoteAdmission.Key(key.RequestId, other).Fingerprint);
    }

    [Fact]
    public async Task ConcurrentRedeliveryCommitsOneBatchAndKeepsTheOriginalReceiptAfterDeletionAndRestart()
    {
        var queue = await OpenAsync();
        var key = Key();
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Admit(queue, key, Job("a"), Job("b"), Job("a"))));
        var accepted = Assert.Single(responses, response => response.State == QueueAdmissionState.Accepted);
        Assert.Equal(2, accepted.Receipt!.Added);
        Assert.Equal(1, accepted.Receipt.DuplicatesSkipped);
        Assert.True(accepted.Receipt.SponsorWarning);
        Assert.All(responses.Where(result => result != accepted), result =>
        {
            Assert.Equal(QueueAdmissionState.Replayed, result.State);
            Assert.Equal(accepted.Receipt, result.Receipt);
        });
        Assert.Equal(new[] { "a", "b" }, queue.Snapshot().Select(item => item.VideoId));
        var conflict = WebRemoteAdmission.Key(key.RequestId, Command with { Quality = "720" });
        Assert.Equal(QueueAdmissionState.Conflict, (await Admit(queue, conflict, Job("other"))).State);
        Assert.Equal(QueueAdmissionState.Denied, queue.CheckAdmission(key, () => false).State);

        var duplicate = Key();
        var skipped = await Admit(queue, duplicate, Job("b"));
        Assert.Equal(0, skipped.Receipt!.Added);
        Assert.Equal(1, skipped.Receipt.DuplicatesSkipped);
        Assert.Equal(2, queue.RemoveAllPending());
        await queue.SaveAsync();
        var document = await File.ReadAllTextAsync(paths.QueueFile);
        Assert.DoesNotContain("private-canary", document);
        Assert.DoesNotContain("youtube.com", document);
        var reopened = await OpenAsync();
        Assert.False(reopened.IsReadOnly);
        foreach (var original in new[] { accepted, skipped })
        {
            var replay = await Admit(reopened, new(original.Receipt!.RequestId, original.Receipt.Fingerprint), Job("c"));
            Assert.Equal(QueueAdmissionState.Replayed, replay.State);
            Assert.Equal(original.Receipt, replay.Receipt);
        }
        Assert.Empty(reopened.Snapshot());
        Assert.Equal(document, await File.ReadAllTextAsync(paths.QueueFile));
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("cancelled")]
    [InlineData("write-failure")]
    public async Task InterruptedBeforeReplaceExposesNeitherCandidateNorReceiptAndRetryCanSucceed(string cause)
    {
        var existing = Job("original");
        await AtomicJsonFile.WriteAsync(paths.QueueFile, new[] { existing });
        var before = await File.ReadAllBytesAsync(paths.QueueFile);
        var queue = await OpenAsync();
        var key = Key();
        using var lifetime = new CancellationTokenSource();
        bool authorized = true, reached = false;
        var previous = StoreWriteTrace.Observer;
        StoreWriteTrace.Observer = (file, _) =>
        {
            if (file != ".queue-tmp") return;
            reached = true;
            Assert.Equal(existing.Id, Assert.Single(queue.Snapshot()).Id);
            Assert.False(queue.Remove(existing.Id));
            Assert.Equal(QueueAdmissionState.New, queue.CheckAdmission(key, () => true).State);
            if (cause == "revoked") authorized = false;
            if (cause == "cancelled") lifetime.Cancel();
            if (cause == "write-failure") throw new IOException("Synthetic interruption before replace.");
        };
        try
        {
            Task<QueueAdmissionResult> Attempt() => queue.AdmitAsync(key, [Job("pending")], false, () => authorized, lifetime.Token);
            if (cause == "revoked") Assert.Equal(QueueAdmissionState.Denied, (await Attempt()).State);
            else if (cause == "cancelled") await Assert.ThrowsAnyAsync<OperationCanceledException>(Attempt);
            else await Assert.ThrowsAsync<IOException>(Attempt);
        }
        finally { StoreWriteTrace.Observer = previous; }
        Assert.True(reached);
        Assert.Equal(cause == "write-failure", queue.Storage.State.PersistenceDegraded);
        Assert.Equal(before, await File.ReadAllBytesAsync(paths.QueueFile));
        Assert.Equal(before, await File.ReadAllBytesAsync(paths.QueueFile + ".legacy"));
        var reopened = await OpenAsync();
        Assert.Equal(existing.Id, Assert.Single(reopened.Snapshot()).Id);
        Assert.Equal(QueueAdmissionState.New, reopened.CheckAdmission(key, () => true).State);
        Assert.Equal(QueueAdmissionState.Accepted, (await Admit(reopened, key, Job("retry"))).State);
        Assert.Equal(QueueAdmissionState.Replayed, (await Admit(await OpenAsync(), key, Job("retry"))).State);
    }

    [Fact]
    public async Task LostResponseAfterPublicationKeepsACompleteReceiptAndTheOriginalQueueIdentity()
    {
        var queue = await OpenAsync();
        var key = Key();
        var job = Job("once");
        queue.Changed += (_, change) =>
        {
            if (change.ItemId == job.Id) throw new OperationCanceledException("Synthetic lost acknowledgement.");
        };
        await Assert.ThrowsAsync<OperationCanceledException>(() => Admit(queue, key, job));
        Assert.Equal(job.Id, Assert.Single(queue.Snapshot()).Id);
        var reopened = await OpenAsync();
        Assert.Equal(QueueAdmissionState.Replayed, (await Admit(reopened, key, Job("retry"))).State);
        Assert.Equal(job.Id, Assert.Single(reopened.Snapshot()).Id);
    }

    [Fact]
    public async Task ExistingVersionedMetadataUnknownFieldsAndConcurrentDesktopProgressSurviveAdmission()
    {
        var original = Job("legacy");
        var payload = Stage3F5QueueTests.Payload('w');
        original.RawMetadataJson = payload;
        original.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(new { schemaVersion = 999, future = "unchanged" });
        original.AdditionalData = new() { ["futureQueueField"] = JsonSerializer.SerializeToElement(47) };
        var store = new QueuePersistenceService(paths, logger);
        await store.SaveAsync([original]);
        var bytes = await File.ReadAllBytesAsync(paths.QueueFile);
        var queue = await OpenAsync();
        Assert.Equal(bytes, await File.ReadAllBytesAsync(paths.QueueFile));
        var previous = StoreWriteTrace.Observer;
        var updated = false;
        StoreWriteTrace.Observer = (file, _) =>
        {
            if (file != ".queue-tmp" || updated) return;
            updated = true;
            queue.Update(original.Id, item => item.ProgressPercent = 42, persist: true, saveInBackground: false);
        };
        try { Assert.Equal(QueueAdmissionState.Accepted, (await Admit(queue, Key(), Job("new"))).State); }
        finally { StoreWriteTrace.Observer = previous; }
        await queue.SaveAsync();
        var reopened = await OpenAsync();
        Assert.False(reopened.IsReadOnly);
        var retained = reopened.Find(original.Id)!;
        Assert.Equal(42, retained.ProgressPercent);
        Assert.Equal(original.JobSessionId, retained.JobSessionId);
        Assert.True(JsonElement.DeepEquals(original.YtDlpOptionSnapshot!.Value, retained.YtDlpOptionSnapshot!.Value));
        Assert.Equal(47, retained.AdditionalData!["futureQueueField"].GetInt32());
        Assert.Equal(payload, await reopened.ReadRawMetadataAsync(retained));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("negative-count")]
    [InlineData("invalid-hash")]
    [InlineData("repeated-id")]
    [InlineData("unsupported-field")]
    [InlineData("old-version")]
    public async Task DamagedReceiptsForceReadOnlyAndNeverRewriteTheDamagedBytes(string cause)
    {
        var key = Key();
        var queue = await OpenAsync();
        await Admit(queue, key, Job("retain"));
        var document = JsonNode.Parse(await File.ReadAllTextAsync(paths.QueueFile))!.AsObject();
        var entries = document["admissions"]!["entries"]!.AsArray();
        switch (cause)
        {
            case "missing": document.Remove("admissions"); break;
            case "null": document["admissions"] = null; break;
            case "negative-count": entries[0]!["added"] = -1; break;
            case "invalid-hash": entries[0]!["fingerprint"] = "invalid"; break;
            case "repeated-id": entries.Add(entries[0]!.DeepClone()); break;
            case "unsupported-field": entries[0]!["unknown"] = true; break;
            case "old-version": document["storeVersion"] = 1; break;
        }
        await File.WriteAllTextAsync(paths.QueueFile, document.ToJsonString());
        var damaged = await File.ReadAllBytesAsync(paths.QueueFile);
        var reopened = await OpenAsync();
        Assert.True(reopened.IsReadOnly);
        Assert.Equal(QueueAdmissionState.Blocked, (await Admit(reopened, key, Job("reject"))).State);
        await Assert.ThrowsAsync<IOException>(() => reopened.SaveAsync());
        Assert.Equal(damaged, await File.ReadAllBytesAsync(paths.QueueFile));
    }

    [Fact]
    public void LedgerBoundNeverEvictsLiveKeysAndRetirementSurvivesClockRollback()
    {
        var now = DateTimeOffset.UtcNow;
        var time = now.ToUnixTimeMilliseconds();
        var key = Key() with { RequestId = Guid.CreateVersion7(now) };
        var entries = Enumerable.Range(0, QueueAdmissions.Capacity).Select(_ =>
            new QueueAdmissionReceipt(Guid.CreateVersion7(now), key.Fingerprint, 1, 0, false)).ToImmutableArray();
        var ledger = new QueueAdmissions(time - QueueAdmissions.LifetimeMs, entries);
        ledger.Validate();
        Assert.Equal(QueueAdmissionState.Full, ledger.Lookup(key, time).State);
        var first = key with { RequestId = entries[0].RequestId };
        Assert.Equal(QueueAdmissionState.Replayed, ledger.Lookup(first, time).State);
        Assert.Equal(QueueAdmissionState.Invalid, ledger.Lookup(key with { RequestId = Guid.NewGuid() }, time).State);
        Assert.Equal(QueueAdmissionState.Invalid, ledger.Lookup(key with { RequestId = Guid.CreateVersion7(now.AddMinutes(6)) }, time).State);
        var later = now.AddDays(1);
        var replacement = key with { RequestId = Guid.CreateVersion7(later) };
        Assert.Equal(QueueAdmissionState.New, ledger.Lookup(replacement, later.ToUnixTimeMilliseconds()).State);
        var pruned = ledger.Append(new(replacement.RequestId, replacement.Fingerprint, 1, 0, false), later.ToUnixTimeMilliseconds());
        pruned.Validate();
        Assert.Single(pruned.Entries);
        Assert.Equal(QueueAdmissionState.Expired, pruned.Lookup(first, time).State);
    }
}
