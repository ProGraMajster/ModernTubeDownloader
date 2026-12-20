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

public sealed partial class ExperiencePresentationTests
{
    private sealed record Exchange(int Call, string Path, string Range, string IfRange, string Tag, int Status, int Offset, int Size);

    private sealed class ContinuityOrigin(string home, string scenario) : IProcessRunner
    {
        private static string Root => Environment.GetEnvironmentVariable("MTD_3R1")!;
        internal readonly bool Wide = scenario.StartsWith("wide");
        internal readonly int Cut = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(Root, "reference.json")))
            .GetProperty("cut").GetInt32();
        internal byte[] Read(string name) => File.ReadAllBytes(Path.Combine(Root, (Wide ? "wide" : "") + name + ".mp4"));
        private readonly AsyncProcessRunner processes = new(new NullAppLogger());
        private Stage3OReplay? replay;
        private int call, current, transfers;
        internal readonly ConcurrentQueue<Exchange> Events = new();
        internal readonly ConcurrentQueue<string[]> Downloads = new();
        internal bool Armed;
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
                const string page = """<title>Clip</title><video src="/clip.mp4" width="160" height="96"></video>""";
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
                        if (scenario == "bad") { tag = "\"A\""; start--; }
                        response.Headers.ContentRange = $"bytes {start}-{end}/{data.Length}";
                    }
                }
                response.ContentType = "video/mp4";
                response.ContentLength = end - start + 1;
                if (tag != "") response.Headers.ETag = tag;
                var cut = attempt == 1 && !Wide;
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
                replay = new Stage3OReplay(home);
                replay.Prepare(site.Urls.Single());
            }
            return site;
        }

        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments.ToArray();
            Assert.True(args[^1].StartsWith("http://127.0.0.1:") || Wide && args[^1] == Stage3OCommentTests.Url);
            if (args.Contains("--no-simulate")) Downloads.Enqueue(args);
            current = Interlocked.Increment(ref call);
            File.WriteAllText(Path.Combine(home, $"call-{current}.json"), JsonSerializer.Serialize(args));
            try
            {
                if (replay is not null) return await replay.RunAsync(request, token);
                return await processes.RunAsync(request with
                {
                    Arguments = ["--no-plugin-dirs", "--no-remote-components", "--no-cache-dir", .. args]
                }, token);
            }
            finally { current = 0; }
        }

        internal AppServices Open(AppPaths paths) =>
            AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: this);
    }

    private static void AdmitContinuity(AppServices app, bool modern, string url, bool typed)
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
            Show("--download-archive");
            Ui(host, () => Find<ComboBox>(root, "Archive.Mode").SelectedIndex = (int)DownloadArchiveMode.SkipExisting);
            Click(host, root, "AdvancedOptionsApply");
            if (!modal.IsClosed) Assert.Fail(string.Join(" / ", root.Controls.OfType<Label>().Select(l => l.Text)));
        }
        Click(host, view, "AddToQueueButton");
        Pump(host, () => app.Queue.Snapshot().Count == 1);
        host.Dispatcher.ThrowUnhandledExceptions();
    }

    [Stage3JMediaTheory, Trait("Fixture", "Stage3R1Extractor")]
    [InlineData(false, "wide")]
    [InlineData(true, "wideTyped")]
    public async Task ExtractorDefaultsCannotSpliceRepresentations(bool modern, string scenario)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), scenario);
        var paths = await MakeProfileAsync(home, token);
        var origin = new ContinuityOrigin(home, scenario);
        await using var server = await origin.StartAsync(token);
        using var app = origin.Open(paths);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            AdmitContinuity(app, modern, Stage3OCommentTests.Url, scenario == "wideTyped");
            var job = Assert.Single(app.Queue.Snapshot());
            origin.Armed = true;
            await RunOriginalAsync(app, job.Id, DownloadStatus.Completed, token);
            var file = File.ReadAllBytes(job.FinalFile!);
            var matches = new[] { "A", "B", "mixed" }.SingleOrDefault(k => file.AsSpan().SequenceEqual(origin.Read(k)));
            var history = app.History.Snapshot();
            var archive = await app.Archives.SearchAsync("default", "", 20, token);
            var result = new { job.Status, job.AttemptCount, matches, hash = Convert.ToHexStringLower(SHA256.HashData(file)),
                history = history.Count, archive = archive.Count, origin.Events };
            File.WriteAllText(Path.Combine(home, "result.json"), JsonSerializer.Serialize(result));
            Assert.True(matches is "A" or "B", JsonSerializer.Serialize(result));
            Assert.Single(history);
            Assert.Equal(scenario == "wideTyped" ? 1 : 0, archive.Count);
        }
        finally { await app.ShutdownAsync(); }
    }
}
