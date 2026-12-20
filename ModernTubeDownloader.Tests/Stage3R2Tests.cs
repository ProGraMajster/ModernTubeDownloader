using System.Diagnostics;
using ModernTubeDownloader.Theming;
using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class SegmentTheoryAttribute : TheoryAttribute
{
    public SegmentTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_3R2") is null) Skip = "Start Qualify-SegmentContinuity.py serve.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    private sealed class PhaseFault(string phase, CancellationTokenSource stop) : IProcessRunner
    {
        public int Calls;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Calls++;
            if (Calls == 1)
            {
                Assert.DoesNotContain("--sponsorblock-mark", request.Arguments);
                Assert.DoesNotContain("--sponsorblock-remove", request.Arguments);
                Assert.True(request.StandardInputBytes.IsEmpty);
                if (phase is "resolve" or "boundary") stop.Cancel();
                if (phase == "resolve") token.ThrowIfCancellationRequested();
                return Task.FromResult(new ProcessRunResult(0, [phase switch
                {
                    "truncated" => "{\"id\":",
                    "malformed" => "invalid",
                    "generator" => """{"id":"test","format_id":"0","formats":[{"format_id":"0","protocol":"http_dash_segments","fragments":"generator"}]}""",
                    _ => """{"id":"test","title":"private","formats":[{"format_id":"0"}]}"""
                }], [], TimeSpan.Zero) { OutputTruncated = phase == "limit" });
            }
            Assert.Contains("--sponsorblock-mark", request.Arguments);
            Assert.DoesNotContain("private", string.Join(" ", request.Arguments));
            Assert.False(request.StandardInputBytes.IsEmpty);
            stop.Cancel();
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        }
    }

    [Theory, Trait("Fixture", "Stage3R2Policy")]
    [InlineData("resolve")]
    [InlineData("boundary")]
    [InlineData("transfer")]
    [InlineData("truncated")]
    [InlineData("malformed")]
    [InlineData("limit")]
    [InlineData("generator")]
    public async Task PrivateResolutionFailsClosed(string phase)
    {
        using var cancel = new CancellationTokenSource();
        var calls = new PhaseFault(phase, cancel);
        var request = new ProcessRunRequest("test", ["--sponsorblock-mark", "sponsor", "--no-simulate", "--", "https://example.invalid/a.mpd"]);
        Task Run() => YoutubeHttpContinuity.RunAsync(calls, request, cancel.Token);
        if (phase is "resolve" or "boundary" or "transfer") await Assert.ThrowsAnyAsync<OperationCanceledException>(Run);
        else Assert.Equal("Transfer.UnverifiedHttpResponse", (await Assert.ThrowsAsync<InvalidDataException>(Run)).Message);
        Assert.Equal(phase == "transfer" ? 2 : 1, calls.Calls);
    }

    [Fact, Trait("Fixture", "Stage3R2Policy")]
    public async Task EarlyStdinCloseAndOutputLimitDoNotYieldUsableMetadata()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var runner = new AsyncProcessRunner(new NullAppLogger());
        var request = new ProcessRunRequest(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/c", "exit 0"])
            { StandardInputBytes = new byte[1024 * 1024] };
        await Assert.ThrowsAsync<ExternalProcessException>(() => runner.RunAsync(request, limit.Token));
        var probe = YoutubeHttpContinuity.Resolve(new ProcessRunRequest("test", ["--", "https://example.invalid/test.mpd"]));
        Assert.Equal(8388608, probe.CaptureCharactersPerStream);
        var overflow = await runner.RunAsync(probe with { FileName = request.FileName,
            Arguments = ["/d", "/c", "for /l %i in (1,1,10000) do @echo " + new string('a', 1000)] }, limit.Token);
        Assert.True(overflow.OutputTruncated);
    }

    [Fact, Trait("Fixture", "Stage3R2Policy")]
    public void HlsSlicesAreOneContiguousObjectOnly()
    {
        const string text = "#EXTM3U\n#EXTINF:1,\n#EXT-X-BYTERANGE:20@5\na.ts\n#EXTINF:1,\n#EXT-X-BYTERANGE:15\na.ts\n#EXT-X-ENDLIST";
        VerifiedHttpTransfer.SpanPlan? Parse(string manifest) =>
            VerifiedHttpTransfer.ParsePlaylist(new Uri("http://127.0.0.1/list.m3u8"), manifest, 4);
        var plan = Assert.IsType<VerifiedHttpTransfer.SpanPlan>(Parse(text));
        Assert.Equal(25, plan.Parts[1].Start);
        foreach (var other in new[] { text.Replace("@5", ""), text.Replace(":15", ":15@28"),
            text.Replace(":15", ":9223372036854775807"), text.Replace("#EXT-X-ENDLIST", ""),
            text.Replace("a.ts", "http://localhost/b.ts"), text.Replace("a.ts", "b.ts?query=1"),
            text.Replace("a.ts\n#EXTINF", "b.ts\n#EXTINF"), text.Replace("#EXTINF", "#EXT-X-DISCONTINUITY\n#EXTINF"),
            text.Replace("#EXTINF", "#EXT-X-KEY:METHOD=AES-128\n#EXTINF"), text.Replace("#EXTINF", "#EXT-X-MAP:URI=a\n#EXTINF") })
            Assert.Null(Parse(other));
    }

    private sealed class SegmentTrace(string home, string folder, string code, string source) : IProcessRunner
    {
        private readonly AsyncProcessRunner processes = new(new NullAppLogger());
        private int call;
        internal string Phase = "analysis";
        internal void Arm(string phase) => File.WriteAllText(Path.Combine(folder, "phase"), code + " " + phase);

        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments.ToArray();
            if (request.StandardInputBytes.IsEmpty) Assert.Equal(source, args[^1]);
            else
            {
                using var info = JsonDocument.Parse(request.StandardInputBytes);
                Assert.Equal(source, info.RootElement.GetProperty("webpage_url").GetString());
                Assert.Equal("-", args[^1]);
            }
            var media = args.Contains("--no-simulate");
            var number = Interlocked.Increment(ref call);
            Arm(Phase + number);
            int? pid = null;
            var result = await processes.RunAsync(request with
            {
                Arguments = ["--proxy", "", "--no-plugin-dirs", "--no-remote-components", "--no-cache-dir", .. args],
                Started = () =>
                {
                    request.Started?.Invoke();
                    pid = ProcessActivity.Sample().SingleOrDefault(row => row.Tool == "yt-dlp")?.Pid;
                    File.WriteAllText(Path.Combine(home, $"pid-{number}.txt"), pid?.ToString());
                }
            }, token);
            string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i ? args[i + 1] : null;
            var summary = new
            {
                number, pid, media, result.ExitCode, seconds = result.Duration.TotalSeconds,
                selector = Option("-f") ?? Option("--format"), parallel = Option("-N") ?? Option("--concurrent-fragments"),
                keep = args.Contains("--keep-fragments"), skip = args.Contains("--skip-unavailable-fragments"),
                retries = Option("--retries"), fragmentRetries = Option("--fragment-retries"),
                chunk = Option("--http-chunk-size"), bytesIn = request.StandardInputBytes.Length
            };
            File.AppendAllText(Path.Combine(home, "processes.jsonl"), JsonSerializer.Serialize(summary) + Environment.NewLine);
            return result;
        }
    }

    [SegmentTheory, Trait("Fixture", "Stage3R2Views")]
    [InlineData(false, "ranges", "switch")]
    [InlineData(true, "ranges", "switch")]
    [InlineData(false, "ranges", "stable")]
    [InlineData(true, "ranges", "stable")]
    [InlineData(false, "ranges", "scene")]
    [InlineData(true, "ranges", "scene")]
    [InlineData(false, "ts", "mix")]
    [InlineData(true, "ts", "mix")]
    [InlineData(false, "ts", "stable")]
    [InlineData(true, "ts", "stable")]
    [InlineData(false, "index", "mix")]
    [InlineData(true, "index", "mix")]
    [InlineData(false, "index", "stable")]
    [InlineData(true, "index", "stable")]
    public Task SegmentedEditor(bool modern, string variant, string mode) => SegmentJob(modern, variant, mode);

    [SegmentTheory, Trait("Fixture", "Stage3R2Range")]
    [InlineData("reverse")]
    [InlineData("skip-switch")]
    [InlineData("parallel")]
    [InlineData("weak")]
    [InlineData("missing")]
    [InlineData("start")]
    [InlineData("end")]
    [InlineData("total")]
    [InlineData("short")]
    [InlineData("full")]
    [InlineData("416")]
    public Task SegmentedRanges(string mode) => SegmentJob(true, "ranges", mode);

    [SegmentTheory, Trait("Fixture", "Stage3R2Media")]
    [InlineData("ts", "planned")]
    [InlineData("map", "planned")]
    [InlineData("index", "planned")]
    [InlineData("map", "init")]
    [InlineData("map", "mix")]
    [InlineData("map", "stable")]
    [InlineData("disc", "disc")]
    [InlineData("ts", "during")]
    [InlineData("ts", "replace")]
    [InlineData("index", "duplicate")]
    [InlineData("index", "replace")]
    [InlineData("index", "representation")]
    [InlineData("index", "audio")]
    [InlineData("index", "init")]
    public Task SegmentedMedia(string variant, string mode) => SegmentJob(true, variant, mode);

    [SegmentTheory, Trait("Fixture", "Stage3R2Interrupt")]
    [InlineData("ts", "cancel")]
    [InlineData("ts", "kill")]
    [InlineData("index", "cancel")]
    [InlineData("index", "kill")]
    public Task SegmentedInterrupt(string variant, string mode) => SegmentJob(true, variant, mode);

    [SegmentTheory, Trait("Fixture", "Stage3R2Missing")]
    [InlineData("ts", "absent1")]
    [InlineData("ts", "absent2")]
    [InlineData("ts", "absent4")]
    [InlineData("ts", "short1")]
    [InlineData("ts", "short2")]
    [InlineData("ts", "short4")]
    [InlineData("index", "absent1")]
    [InlineData("index", "absent2")]
    [InlineData("index", "absent4")]
    [InlineData("index", "short1")]
    [InlineData("index", "short2")]
    [InlineData("index", "short4")]
    [InlineData("ts", "skip-short1")]
    [InlineData("ts", "skip-short2")]
    [InlineData("ts", "skip-short4")]
    [InlineData("index", "skip-short1")]
    [InlineData("index", "skip-short2")]
    [InlineData("index", "skip-short4")]
    [InlineData("ts", "skip-absent1")]
    [InlineData("ts", "skip-absent4")]
    [InlineData("index", "skip-absent1")]
    [InlineData("index", "skip-absent4")]
    [InlineData("ts", "skip-absent2")]
    [InlineData("index", "skip-absent2")]
    public Task SegmentedMissing(string variant, string mode) => SegmentJob(false, variant, mode);

    private static async Task SegmentJob(bool modern, string variant, string mode)
    {
        var lab = Environment.GetEnvironmentVariable("MTD_3R2")!;
        var key = Guid.NewGuid().ToString("N");
        var folder = Directory.CreateDirectory(Path.Combine(lab, key)).FullName;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), variant + "-" + mode + "-" + modern);
        var origin = File.ReadAllText(Path.Combine(lab, "address"));
        Assert.Equal("127.0.0.1", new Uri(origin).Host);
        var url = $"{origin}/{key}/" + (variant is "index" or "periods" ? variant + ".mpd" : variant + "-master.m3u8");
        var skip = mode.StartsWith("skip-");
        var interrupt = mode is "cancel" or "kill";
        var archive = modern && !skip;
        var trace = new SegmentTrace(home, folder, mode.Replace("skip-", ""), url);
        File.WriteAllText(Path.Combine(home, "key"), key);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(130));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        AppServices Open() => AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: trace);
        Guid id;
        using (var app = Open())
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                AdmitContinuity(app, modern, url, archive || skip, mode);
                var queued = Assert.Single(app.Queue.Snapshot());
                id = queued.Id;
                File.WriteAllText(Path.Combine(home, "selection.json"), JsonSerializer.Serialize(new
                {
                    queued.QualityPresetId, queued.SelectedFormats, queued.MediaIntent?.Workflow?.Transfer
                }));
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }

        Dictionary<string, string> retained = [];
        string? published = null;
        string? digest = null;
        DateTime stamp = default;
        var failed = mode is "representation" or "skip-switch" or "weak" or "missing" or "switch" or "reverse" or "start" or "end" or "total" or "full" or "416" or "duplicate" ||
                     mode.StartsWith("short") || mode.StartsWith("skip-short") || mode.StartsWith("absent");
        var retry = interrupt || mode == "switch";
        var expected = failed && !retry ? DownloadStatus.Failed : skip ? DownloadStatus.Partial : DownloadStatus.Completed;
        static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        var passCount = expected == DownloadStatus.Failed ? 1 : retry ? 4 : 3;
        for (var pass = 0; pass < passCount; pass++)
        {
            using var app = Open();
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                var active = pass == 0 || retry && pass == 1;
                if (active)
                {
                    trace.Phase = pass == 0 ? "run" : "retry";
                    trace.Arm(trace.Phase);
                    if (pass == 1) Assert.True(app.Queue.Retry(id));
                    app.Queue.SetPaused(false);
                    await app.StartWorkAsync();
                    if (interrupt && pass == 0)
                    {
                        while (!File.Exists(Path.Combine(folder, "paused"))) await Task.Delay(20, token);
                        if (mode == "cancel") Assert.True(app.Processor.CancelActive(id));
                        else
                        {
                            var tool = Assert.Single(ProcessActivity.Sample(), x => x.Tool == "yt-dlp");
                            var pid = File.ReadAllText(Directory.GetFiles(home, "pid-*.txt").Order().Last());
                            Assert.Equal(tool.Pid.ToString(), pid);
                            using var child = Process.GetProcessById(tool.Pid);
                            child.Kill(entireProcessTree: true);
                        }
                    }
                    while (app.Queue.Find(id)?.Status is not (DownloadStatus.Cancelled or DownloadStatus.Completed or
                        DownloadStatus.Partial or DownloadStatus.Failed)) await Task.Delay(40, token);
                    while (app.Processor.ActiveItemIds.Contains(id)) await Task.Delay(20, token);
                    await app.Queue.SaveAsync(token);
                }
                else await app.StartWorkAsync();

                var job = app.Queue.Find(id)!;
                var history = app.History.Snapshot();
                var records = await app.Archives.SearchAsync("default", "", 20, token);
                var files = Directory.GetFiles(home, "*", SearchOption.AllDirectories)
                    .Where(x => x.Contains(".part") || x.EndsWith(".ytdl") || x.Contains("-Frag")).ToDictionary(x => x, Hash);
                var result = new
                {
                    variant, mode, modern, pass, status = job.Status.ToString(), job.StatusMessageKey,
                    job.FailureMessageKey, history = history.Count, archive = records.Count, parts = files.Count,
                    bytes = job.FinalFile is null ? 0 : new FileInfo(job.FinalFile).Length,
                    hash = job.FinalFile is null ? null : Hash(job.FinalFile), events = File.ReadAllLines(Path.Combine(folder, "events.jsonl")).Length
                };
                File.AppendAllText(Path.Combine(home, "result.jsonl"), JsonSerializer.Serialize(result) + Environment.NewLine);
                var target = pass == 0 && retry ? mode == "cancel" ? DownloadStatus.Cancelled : DownloadStatus.Failed : expected;
                Assert.True(job.Status == target, JsonSerializer.Serialize(result) + " " + job.FailureTechnicalSummary);
                if (target is DownloadStatus.Failed or DownloadStatus.Cancelled)
                {
                    if (mode == "duplicate" || variant == "ranges")
                        Assert.Equal("Transfer.UnverifiedHttpResponse", job.FailureMessageKey);
                    Assert.Null(job.FinalFile);
                    Assert.Empty(history);
                    Assert.Empty(records);
                    retained = files;
                    if (interrupt) Assert.NotEmpty(retained);
                    continue;
                }
                Assert.Equal(skip, Assert.Single(history).WasPartial);
                if (skip) Assert.Equal("Transfer.PotentiallyIncomplete", job.StatusMessageKey);
                Assert.Equal(archive ? 1 : 0, records.Count);
                Assert.All(retained, old => Assert.Equal(old.Value, Hash(old.Key)));
                Assert.NotNull(job.FinalFile);
                var file = Assert.Single(Directory.GetFiles(Path.Combine(home, "output"), "*", SearchOption.AllDirectories));
                Assert.Equal(job.FinalFile, file);
                if (active)
                {
                    published = file;
                    digest = Hash(file);
                    stamp = File.GetLastWriteTimeUtc(file);
                }
                Assert.Equal(published, file);
                Assert.Equal(digest, Hash(file));
                Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
            }
            finally { await app.ShutdownAsync(); }
        }
    }
}
