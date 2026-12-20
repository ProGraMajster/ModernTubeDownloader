using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class ContinuityTheoryAttribute : TheoryAttribute
{
    public ContinuityTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_3R1") is null)
            Skip = "Generate local references with Qualify-HttpContinuity.py.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    [Fact, Trait("Fixture", "Stage3R1Policy")]
    public void GuardUsesOnlyFreshSingleVideoResultsAndPreservesTransferPolicy()
    {
        const string source = "https://youtu.be/mtd3o000001";
        Assert.True(YoutubeHttpContinuity.Applies(source));
        Assert.True(YoutubeHttpContinuity.Applies("https://m.youtube.com/watch?v=mtd3o000001"));
        Assert.False(YoutubeHttpContinuity.Applies("https://notyoutube.com/clip.mp4"));
        Assert.False(YoutubeHttpContinuity.Applies("https://youtu.be.example.org/clip.mp4"));
        Assert.Throws<Utilities.CustomArgumentException>(() =>
            Utilities.CommandLineArgumentTokenizer.ParseSafeYtDlpArguments("--load-info-json -"));
        var request = new ProcessRunRequest("test", ["--ignore-config", "--no-simulate", "--no-overwrites",
            "--format", "18", "--limit-rate", "30000", "--print", "after_move:file", "--ies", "youtube", "--", source]);
        var probe = YoutubeHttpContinuity.Resolve(request);
        Assert.True(probe.StopOnCaptureLimit);
        Assert.Contains("--simulate", probe.Arguments);
        Assert.DoesNotContain("--no-simulate", probe.Arguments);
        Assert.DoesNotContain("--print", probe.Arguments);
        Assert.Equal(source, probe.Arguments[^1]);
        var original = new ProcessRunResult(0, ["""
            {"id":"mtd3o000001","downloader_options":{"http_chunk_size":1},"formats":[
            {"format_id":"18","url":"https://example.invalid/private","downloader_options":{"http_chunk_size":2,"other":3}},
            {"format_id":"19","downloader_options":{"http_chunk_size":4}}],
            "requested_formats":[{"downloader_options":{"http_chunk_size":5}}],"requested_downloads":[{}]}
            """], [], TimeSpan.Zero);
        foreach (var invalid in new[] { original with { ExitCode = 1 }, original with { OutputTruncated = true },
            original with { StandardOutput = ["{"] }, original with { StandardOutput = ["{}"] },
            original with { StandardOutput = ["""{"_type":"playlist","formats":[{}],"id":"x"}"""] } })
            Assert.Throws<InvalidDataException>(() => YoutubeHttpContinuity.Transfer(request, invalid));
        var transfer = YoutubeHttpContinuity.Transfer(request, original);
        Assert.Equal(request.Arguments.SkipLast(2), transfer.Arguments.SkipLast(4));
        Assert.Equal(new[] { "--use-extractors", "-all,end", "--load-info-json", "-" }, transfer.Arguments.TakeLast(4));
        using var result = JsonDocument.Parse(transfer.StandardInputBytes);
        Assert.DoesNotContain("http_chunk_size", result.RootElement.GetRawText());
        Assert.Equal(3, result.RootElement.GetProperty("formats")[0].GetProperty("downloader_options").GetProperty("other").GetInt32());
        Assert.Equal("https://example.invalid/private", result.RootElement.GetProperty("formats")[0].GetProperty("url").GetString());
    }

    private sealed record Exchange(int Call, string Path, string Range, string IfRange, string Tag, int Status, int Offset, int Size);

    private sealed class ContinuityOrigin(string home, string scenario) : IProcessRunner
    {
        private static string Root => Environment.GetEnvironmentVariable("MTD_3R1")!;
        internal readonly bool Wide = scenario.StartsWith("wide");
        internal readonly int Cut = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(Root, "reference.json")))
            .GetProperty("cut").GetInt32();
        internal byte[] Read(string name) => File.ReadAllBytes(Path.Combine(Root, (Wide ? "wide" : "") + name + ".mp4"));
        private readonly AsyncProcessRunner processes = new(new NullAppLogger());
        private string? replayOrigin;
        private int call, current, transfers;
        internal readonly ConcurrentQueue<Exchange> Events = new();
        internal readonly ConcurrentQueue<string[]> Downloads = new();
        internal volatile bool Armed;
        internal readonly TaskCompletionSource Paused = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal async Task<WebApplication> StartAsync(CancellationToken token)
        {
            var a = Read("A");
            var b = Read("B");
            var builder = WebApplication.CreateSlimBuilder([]);
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var site = builder.Build();
            site.MapGet("/watch", async (HttpContext http) =>
            {
                const string page = """<html><title>Clip</title><video><source src="/clip.mp4" width="160" height="96" type="video/mp4"></video></html>""";
                Events.Enqueue(new(current, "/watch", "", "", "", 200, 0, page.Length));
                await Results.Text(page, "text/html").ExecuteAsync(http);
            });
            async Task Send(HttpContext http)
            {
                var response = http.Response;
                var headers = http.Request.Headers;
                var range = headers.Range.ToString();
                var condition = headers.IfRange.ToString();
                var attempt = Armed ? Interlocked.Increment(ref transfers) : 0;
                var original = attempt <= 1 || scenario == "same";
                var data = original ? a : b;
                var tag = original ? scenario switch { "weak" => "W/\"A\"", "missing" => "", _ => "\"A\"" } : "\"B\"";
                var start = 0;
                var end = data.Length - 1;
                if (range != "" && (condition == "" || condition == tag || scenario is "bad" or "416" or "etag"))
                {
                    var requested = System.Net.Http.Headers.RangeHeaderValue.Parse(range).Ranges.Single();
                    start = (int)requested.From!.Value;
                    if (requested.To is { } to) end = (int)Math.Min(end, to);
                    if (start > end || scenario == "416")
                    {
                        response.StatusCode = 416;
                        response.Headers.ContentRange = $"bytes */{data.Length}";
                        end = start - 1;
                    }
                    else
                    {
                        response.StatusCode = 206;
                        if (scenario == "wideCap" && attempt == 1) end = Cut - 1;
                        if (scenario == "bad") { tag = "\"A\""; start--; }
                        response.Headers.ContentRange = $"bytes {start}-{end}/{data.Length}";
                    }
                }
                response.ContentType = "video/mp4";
                response.ContentLength = end - start + 1;
                if (tag != "") response.Headers.ETag = tag;
                var cut = attempt == 1 && (!Wide || scenario.StartsWith("wideBreak"));
                var size = cut ? Cut : end - start + 1;
                var e = new Exchange(current, http.Request.Path, range, condition, tag, response.StatusCode, start, size);
                Events.Enqueue(e);
                File.AppendAllText(Path.Combine(home, "origin.jsonl"), JsonSerializer.Serialize(e) + Environment.NewLine);
                if (size > 0) await response.Body.WriteAsync(data.AsMemory(start, size), http.RequestAborted);
                if (!cut) return;
                await response.Body.FlushAsync(http.RequestAborted);
                Paused.TrySetResult();
                await Task.Delay(scenario == "cancel" ? 15000 : 350, http.RequestAborted);
                http.Abort();
            }
            site.MapGet("/clip.mp4", Send);
            site.MapGet("/p021.mp4", Send);
            await site.StartAsync(token);
            if (Wide)
            {
                replayOrigin = site.Urls.Single();
                new Stage3OReplay(home).Prepare(replayOrigin);
            }
            return site;
        }

        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments.ToArray();
            Assert.True(args[^1].StartsWith("http://127.0.0.1:") || Wide && (args[^1] == Stage3OCommentTests.Url || !request.StandardInputBytes.IsEmpty));
            if (args.Contains("--no-simulate")) Downloads.Enqueue(args);
            current = Interlocked.Increment(ref call);
            File.WriteAllText(Path.Combine(home, $"call-{current}.json"), JsonSerializer.Serialize(args));
            try
            {
                if (!request.StandardInputBytes.IsEmpty)
                {
                    Assert.True(Wide);
                    Assert.Equal(new[] { "--use-extractors", "-all,end", "--load-info-json", "-" }, args.TakeLast(4));
                    using var document = JsonDocument.Parse(request.StandardInputBytes);
                    Assert.Equal(Stage3OCommentTests.Url, document.RootElement.GetProperty("webpage_url").GetString());
                    Assert.DoesNotContain("http_chunk_size", document.RootElement.GetRawText());
                }
                string[] route = replayOrigin is null ? ["--proxy", ""] : ["--load-pages", "--proxy", replayOrigin];
                var result = await processes.RunAsync(request with
                {
                    WorkingDirectory = Wide ? Path.Combine(home, "pages") : request.WorkingDirectory,
                    Arguments = ["--no-plugin-dirs", "--no-remote-components", "--no-cache-dir", .. route, .. args]
                }, token);
                Assert.DoesNotContain("Unable to load request", result.StandardErrorText);
                return result;
            }
            finally { current = 0; }
        }

        internal AppServices Open(AppPaths paths) =>
            AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: this);
    }

    private static void AdmitContinuity(AppServices app, bool modern, string url, bool typed, string? segment = null)
    {
        using var host = ModernFormsTestHost.Create();
        var view = OpenLocalDownloads(app, modern, host);
        StartLocalAnalysis(host, view, modern, url);
        WaitForTool(host, () => Find<Button>(view, "AddToQueueButton").Enabled);
        if (typed)
        {
            Click(host, view, "AdvancedOptionsButton");
            TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
            Pump(host, () => Dialog() is not null);
            var modal = Dialog()!;
            var root = Root(Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot));
            void Show(string query)
            {
                Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = query);
                Click(host, root, "AdvancedOptionFind");
            }
            Show("--http-chunk-size");
            Assert.False(Find<TextBox>(root, "Transfer.Chunk").Enabled);
            Show("--continue");
            Assert.False(Find<TextBox>(root, "Transfer.HttpRetries").Enabled);
            Assert.False(Find<TextBox>(root, "Transfer.FragmentRetries").Enabled);
            Ui(host, () => Find<ComboBox>(root, "Transfer.Continue").SelectedIndex = 1);
            if (segment is not null)
            {
                Show("--concurrent-fragments");
                Ui(host, () => Find<TextBox>(root, "Transfer.Fragments").Text = segment is "reverse" or "parallel" ? "4" : "1");
                Show("--continue");
                if (segment.StartsWith("skip-"))
                    Ui(host, () => Find<ComboBox>(root, "Transfer.SkipFragments").SelectedIndex = 1);
                if (segment is "kill" or "cancel")
                    Ui(host, () => Find<ComboBox>(root, "Transfer.KeepFragments").SelectedIndex = 1);
            }
            if (segment?.StartsWith("skip-") != true)
            {
                Show("--download-archive");
                Ui(host, () => Find<ComboBox>(root, "Archive.Mode").SelectedIndex = (int)DownloadArchiveMode.SkipExisting);
            }
            Click(host, root, "AdvancedOptionsApply");
            if (!modal.IsClosed) Assert.Fail(string.Join(" / ", root.Controls.OfType<Label>().Select(l => l.Text)));
        }
        Click(host, view, "AddToQueueButton");
        Pump(host, () => app.Queue.Snapshot().Count == 1);
        host.Dispatcher.ThrowUnhandledExceptions();
    }

    [ContinuityTheory, Trait("Fixture", "Stage3R1Recovery")]
    [InlineData("wideBreakClassic")]
    [InlineData("wideBreakModernTyped")]
    [InlineData("pageClassic")]
    [InlineData("pageModern")]
    [InlineData("pageClassicTyped")]
    [InlineData("pageModernTyped")]
    [InlineData("same")]
    [InlineData("changed")]
    [InlineData("weak")]
    [InlineData("missing")]
    [InlineData("corrupt")]
    [InlineData("bad")]
    [InlineData("etag")]
    [InlineData("416")]
    [InlineData("cancel")]
    public async Task ReopenAndRetryRequiresConfirmedBytes(string scenario)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), scenario);
        var paths = await MakeProfileAsync(home, token);
        var origin = new ContinuityOrigin(home, scenario);
        await using var server = await origin.StartAsync(token);
        var managed = !origin.Wide && !scenario.StartsWith("page");
        var archive = scenario.EndsWith("Typed");
        var address = server.Urls.Single();
        var cancel = scenario == "cancel";
        var interrupted = cancel ? DownloadStatus.Cancelled : DownloadStatus.Failed;
        Guid id, session;
        using (var app = origin.Open(paths))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                if (managed)
                    app.Queue.Add(DownloadPreparation.PrepareVideo(
                        new() { Id = "direct", Title = "direct", WebpageUrl = address + "/clip.mp4" },
                        QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                        media: new(YtDlpFormatMode.Native, "b", Workflow: new(Transfer: new(Continue: true),
                            Network: new(Proxy: YtDlpProxyMode.Direct, WithoutCredentials: true))), hasExplicitMedia: true));
                else
                    AdmitContinuity(app, scenario.Contains("Modern"), origin.Wide ? Stage3OCommentTests.Url : address + "/watch", archive);
                var queued = Assert.Single(app.Queue.Snapshot());
                id = queued.Id;
                session = queued.JobSessionId;
                Assert.Equal(managed || archive, queued.MediaIntent?.Workflow?.Transfer?.Continue == true);
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }

        string retained;
        byte[] prefix;
        var baseline = origin.Events.Count;
        origin.Armed = true;
        using (var app = origin.Open(paths))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                Assert.Equal(session, app.Queue.Find(id)?.JobSessionId);
                var run = RunOriginalAsync(app, id, interrupted, token);
                if (cancel)
                {
                    await origin.Paused.Task.WaitAsync(token);
                    while (!Directory.EnumerateFiles(home, "*.part", SearchOption.AllDirectories).Any(p => new FileInfo(p).Length > 0))
                        await Task.Delay(20, token);
                    Assert.True(app.Processor.CancelActive(id));
                }
                await run;
                Assert.Null(app.Queue.Find(id)!.FinalFile);
                Assert.Empty(app.History.Snapshot());
                Assert.Empty(await app.Archives.SearchAsync("default", "", 20, token));
                Assert.Empty(Directory.GetFiles(home, "*.mp4", SearchOption.AllDirectories));
                retained = Assert.Single(Directory.GetFiles(home, "*.part", SearchOption.AllDirectories));
                prefix = File.ReadAllBytes(retained);
                Assert.InRange(prefix.Length, 1, origin.Cut);
                Assert.True(origin.Read("A").AsSpan(0, prefix.Length).SequenceEqual(prefix));
                var first = Assert.Single(origin.Events.Skip(baseline), e => e.Path != "/watch");
                Assert.Equal(origin.Cut, first.Size);
                Assert.Equal("", first.Range);
                if (!managed) AssertNativeGuard(Assert.Single(origin.Downloads), "0");
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        if (scenario == "corrupt")
        {
            prefix = origin.Read("B")[..prefix.Length];
            File.WriteAllBytes(retained, prefix);
        }

        var before = origin.Events.Count;
        var expected = origin.Read(scenario == "same" ? "A" : "B");
        using (var app = origin.Open(paths))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                var saved = app.Queue.Find(id)!;
                Assert.Equal(session, saved.JobSessionId);
                Assert.Equal(interrupted, saved.Status);
                Assert.Equal(managed || archive, saved.YtDlpOptionSnapshot is { } snapshot &&
                    snapshot.TryGetProperty("media", out var media) && media.ValueKind == JsonValueKind.Object &&
                    media.GetProperty("workflow").GetProperty("transfer").GetProperty("continue").GetBoolean());
                Assert.True(app.Queue.Retry(id));
                await RunOriginalAsync(app, id, DownloadStatus.Completed, token);
                var row = app.Queue.Find(id)!;
                var file = File.ReadAllBytes(row.FinalFile!);
                var resumed = origin.Events.Skip(before).Where(e => e.Path != "/watch").ToArray();
                var records = await app.Archives.SearchAsync("default", "", 20, token);
                File.WriteAllText(Path.Combine(home, "result.json"), JsonSerializer.Serialize(new
                {
                    scenario, row.AttemptCount, origin.Events, retainedBytes = prefix.Length,
                    hash = Convert.ToHexStringLower(SHA256.HashData(file)), archive = records.Count, history = app.History.Snapshot().Count
                }));
                Assert.True(expected.AsSpan().SequenceEqual(file));
                Assert.Equal(id, Assert.Single(app.History.Snapshot()).QueueItemId);
                Assert.Equal(archive ? 1 : 0, records.Count);
                if (scenario == "same")
                {
                    Assert.False(File.Exists(retained));
                    var suffix = Assert.Single(resumed);
                    Assert.Equal(206, suffix.Status);
                    Assert.Equal(expected.Length - prefix.Length, suffix.Size);
                }
                else
                {
                    Assert.True(prefix.AsSpan().SequenceEqual(File.ReadAllBytes(retained)));
                    Assert.Equal(200, resumed.Last().Status);
                    Assert.Equal(expected.Length, resumed.Last().Size);
                }
                var reject = scenario is "bad" or "416" or "etag";
                var conditional = managed && scenario is not ("weak" or "missing" or "corrupt");
                Assert.Equal(reject ? 2 : 1, resumed.Length);
                Assert.Equal(conditional ? $"bytes={prefix.Length}-" : "", resumed[0].Range);
                Assert.Equal(conditional ? "\"A\"" : "", resumed[0].IfRange);
                if (reject)
                {
                    Assert.Equal(scenario == "416" ? 416 : 206, resumed[0].Status);
                    Assert.Equal("", resumed[1].Range);
                }
                if (managed)
                {
                    Assert.Empty(origin.Downloads);
                    Assert.All(origin.Events, e => Assert.Equal(0, e.Call));
                }
                else
                {
                    Assert.Equal(2, origin.Downloads.Count);
                    Assert.Equal(2, origin.Downloads.Select(a => a[Array.IndexOf(a, "-P") + 1]).Distinct().Count());
                    Assert.All(origin.Downloads, a => AssertNativeGuard(a, "0"));
                }
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        await VerifyReopens(origin, paths, home, id, expected, archive, token);
    }

    private static void AssertNativeGuard(string[] args, string size)
    {
        Assert.Contains("--no-overwrites", args);
        Assert.Contains("--no-continue", args);
        Assert.DoesNotContain("--continue", args);
        foreach (var key in new[] { "--retries", "--fragment-retries", "--http-chunk-size" })
        {
            Assert.Single(args, x => x == key);
            Assert.Equal(key == "--http-chunk-size" ? size : "0", args[Array.IndexOf(args, key) + 1]);
        }
    }

    private static async Task VerifyReopens(ContinuityOrigin origin, AppPaths paths, string home, Guid id, byte[] expected,
        bool archive, CancellationToken token)
    {
        var calls = origin.Events.Count;
        var published = Assert.Single(Directory.GetFiles(Path.Combine(home, "output"), "*.mp4", SearchOption.AllDirectories));
        var stamp = File.GetLastWriteTimeUtc(published);
        for (var i = 0; i < 2; i++)
        {
            using var app = origin.Open(paths);
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                await app.StartWorkAsync();
                Assert.Equal(DownloadStatus.Completed, app.Queue.Find(id)?.Status);
                Assert.Equal(id, Assert.Single(app.History.Snapshot()).QueueItemId);
                Assert.Equal(archive ? 1 : 0, (await app.Archives.SearchAsync("default", "", 20, token)).Count);
                Assert.Equal(published, Assert.Single(Directory.GetFiles(Path.Combine(home, "output"), "*.mp4", SearchOption.AllDirectories)));
                Assert.Equal(stamp, File.GetLastWriteTimeUtc(published));
                Assert.True(expected.AsSpan().SequenceEqual(File.ReadAllBytes(published)));
            }
            finally { await app.ShutdownAsync(); }
        }
        Assert.Equal(calls, origin.Events.Count);
    }

    [ContinuityTheory, Trait("Fixture", "Stage3R1Extractor")]
    [InlineData(false, "wide")]
    [InlineData(true, "wideTyped")]
    [InlineData(false, "wideCap")]
    [InlineData(true, "wideModern")]
    [InlineData(false, "wideClassicTyped")]
    public async Task ExtractorDefaultsCannotSpliceRepresentations(bool modern, string scenario)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), scenario);
        var paths = await MakeProfileAsync(home, token);
        var origin = new ContinuityOrigin(home, scenario);
        await using var server = await origin.StartAsync(token);
        Guid id;
        var typed = scenario.EndsWith("Typed");
        using (var app = origin.Open(paths))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                AdmitContinuity(app, modern, Stage3OCommentTests.Url, typed);
                var job = Assert.Single(app.Queue.Snapshot());
                id = job.Id;
                origin.Armed = true;
                await RunOriginalAsync(app, job.Id, DownloadStatus.Completed, token);
                var file = File.ReadAllBytes(job.FinalFile!);
                var matches = new[] { "A", "B", "mixed" }.SingleOrDefault(k => file.AsSpan().SequenceEqual(origin.Read(k)));
                var history = app.History.Snapshot();
                var archive = await app.Archives.SearchAsync("default", "", 20, token);
                var result = new { job.Status, job.AttemptCount, matches, hash = Convert.ToHexStringLower(SHA256.HashData(file)),
                    history = history.Count, archive = archive.Count, origin.Events };
                File.WriteAllText(Path.Combine(home, "result.json"), JsonSerializer.Serialize(result));
                Assert.True(matches == "A", JsonSerializer.Serialize(result));
                Assert.Single(history);
                Assert.Equal(typed ? 1 : 0, archive.Count);
                var media = Assert.Single(origin.Events);
                Assert.Equal("", media.Range);
                Assert.Equal(200, media.Status);
                Assert.Equal(file.Length, media.Size);
                var invocation = Assert.Single(origin.Downloads);
                AssertNativeGuard(invocation, "0");
                Assert.Equal("-", invocation[^1]);
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        await VerifyReopens(origin, paths, home, id, origin.Read("A"), typed, token);
    }
}
