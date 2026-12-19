using System.Collections.Concurrent;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [SponsorReplay, Trait("Fixture", "Stage3Q3Classic")]
    [InlineData("Off")]
    [InlineData("Disabled")]
    [InlineData("MarkA")]
    [InlineData("MarkB")]
    [InlineData("RemoveA")]
    [InlineData("RemoveB")]
    [InlineData("Both")]
    [InlineData("Offset")]
    [InlineData("Empty")]
    [InlineData("Html")]
    [InlineData("Invalid")]
    [InlineData("Timeout")]
    [InlineData("Force")]
    [InlineData("Negative")]
    public Task ClassicDefaultServer(string scenario) => BuiltInScenarioAsync(false, scenario);

    [SponsorReplay, Trait("Fixture", "Stage3Q3Modern")]
    [InlineData("Off")]
    [InlineData("Disabled")]
    [InlineData("MarkA")]
    [InlineData("MarkB")]
    [InlineData("RemoveA")]
    [InlineData("RemoveB")]
    [InlineData("Both")]
    [InlineData("Offset")]
    [InlineData("Empty")]
    [InlineData("Html")]
    [InlineData("Invalid")]
    [InlineData("Timeout")]
    [InlineData("Force")]
    [InlineData("Negative")]
    public Task ModernDefaultServer(string scenario) => BuiltInScenarioAsync(true, scenario);

    private static Task BuiltInScenarioAsync(bool modern, string scenario) => RunSponsorEditorAsync(
        scenario is "Off" or "Disabled" ? SponsorBlockMode.Off : scenario.StartsWith("Mark") ? SponsorBlockMode.Mark : SponsorBlockMode.Remove,
        scenario.EndsWith('B') ? 14 : 4, modern, scenario,
        scenario == "Force" ? true : scenario == "Negative" ? false : null);

    private static async Task RunBuiltInAsync(AppPaths paths, string home, NativeReplay replay,
        ConcurrentQueue<(bool Profile, bool Language, bool Source)> analyzer,
        ConcurrentQueue<(bool Service, bool Language, bool Browser, bool Source)> events,
        bool modern, string scenario, SponsorBlockMode mode, bool? force, CancellationToken token)
    {
        var isolated = force is null && mode != SponsorBlockMode.Off;
        var keep = scenario is "Html" or "Invalid" or "Timeout";
        var cut = scenario is "RemoveA" or "RemoveB" or "Both" or "Offset";
        var mark = mode == SponsorBlockMode.Mark;
        await using var server = new Stage3QServers { DefaultOnly = true };
        var intervals = scenario switch
        {
            "Both" => new double[] { 4, 14 },
            "Offset" => [4.4],
            _ => [scenario.EndsWith('B') ? 14 : 4]
        };
        server.Fault = scenario switch
        {
            "Empty" => "404", "Html" => "html", "Invalid" => "{", "Timeout" => "delay",
            _ => JsonSerializer.Serialize(new[] { new { videoID = Id, segments = intervals.Select(start =>
                new { category = "sponsor", actionType = "skip", videoDuration = 24, segment = new[] { start, start + 4 } }) } })
        };
        await server.StartAsync(token);
        AppServices Open()
        {
            var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: replay);
            app.VODExecutor.SponsorApi = server.Api;
            return app;
        }
        Guid id;
        using (var app = Open())
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                app.Settings.Current.PreferredVideoContainer = PreferredVideoContainer.Mp4;
                Submit(app, modern, mode, Url, force is null, builtIn: true, force: force, keep: keep, disable: scenario == "Disabled");
                var queued = Assert.Single(app.Queue.Snapshot());
                id = queued.Id;
                Assert.Equal(isolated, queued.LocalSponsor is not null);
                Assert.Equal(force == true, queued.NativeSponsorCut is not null);
                Assert.Empty(await new SponsorServers(paths).ReadAsync(token));
                Assert.Empty(server.Calls);
                Assert.DoesNotContain(events, row => row.Service);
                Assert.DoesNotContain(replay.Calls, row => row.Download);
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }

        var counts = new ConcurrentQueue<DownloadRecoveryPoint>();
        var status = scenario switch
        {
            "Html" => "SponsorCut.Kept404", "Timeout" => "SponsorCut.KeptTimeout", "Invalid" => "SponsorServer.KeptInvalid",
            "Empty" => "SponsorServer.Empty", "Off" or "Disabled" => "Queue.Detail.Completed",
            "Force" or "Negative" => "SponsorBlock.RemoveExperimentalWarning",
            _ => mark ? "SponsorServer.Marked" : "SponsorServer.Removed"
        };
        for (int pass = 0; pass < 2; pass++)
        {
            using var app = Open();
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                DownloadRecoveryCheckpoint.Observer = counts.Enqueue;
                if (pass == 0) await Stage3OReplayTests.RunAsync(app, [id], token);
                var result = app.Queue.Find(id)!;
                Assert.Equal(status, result.StatusMessageKey);
                Assert.Equal(keep || force is not null, result.HasPostProcessingWarnings);
                Assert.Equal(id, Assert.Single(app.History.Snapshot()).QueueItemId);
                Assert.Equal(".mp4", Path.GetExtension(result.FinalFile));
                Assert.Single(replay.Calls, row => row.Download);
                Assert.Equal(isolated ? 1 : 0, server.Calls.Count);
                Assert.All(server.Calls, origin => Assert.Equal(SponsorServer.DefaultOrigin, origin));
                Assert.Equal(force is null ? 0 : 1, events.Count(e => e.Service));
                Assert.Equal(cut ? 1 : 0, counts.Count(c => c == DownloadRecoveryPoint.IntervalEncodingStarted));
                Assert.Equal(mark ? 1 : 0, counts.Count(c => c == DownloadRecoveryPoint.SponsorChaptersStarted));
                Assert.Contains(analyzer, a => !a.Profile && !a.Language && !a.Source);
                if (isolated) Assert.Contains(analyzer, a => a.Profile && a.Language && !a.Source);
                Assert.Contains(events, e => !e.Service);
                Assert.All(events, e =>
                {
                    Assert.False(e.Source);
                    Assert.Equal(force is null, e.Language);
                });
                if (keep || scenario == "Empty")
                    Assert.Equal(File.ReadAllBytes(Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE")!, "p021.mp4")),
                        File.ReadAllBytes(result.FinalFile!));
                if (pass == 0) await app.Queue.SaveAsync(token);
                if (pass == 1) File.WriteAllText(Path.Combine(home, "editor.json"), JsonSerializer.Serialize(new
                {
                    scenario, modern, result.FinalFile, result.StatusMessageKey, result.HasPostProcessingWarnings,
                    Method = result.SponsorApproval?.Processor?.ToString() ?? mode.ToString(),
                    Approved = result.SponsorApproval is not null, Reencode = result.SponsorApproval?.Mode == SponsorBlockMode.Remove,
                    Keep = result.LocalSponsor?.KeepFull, Format = YtDlpJobOptions.MediaForEditing(result)?.Format ?? replay.Selector ?? result.SelectedFormats?.VideoFormatId,
                    Transfers = replay.Calls.Count(row => row.Download), Api = server.Calls.Count + events.Count(e => e.Service),
                    Encodes = replay.NativeEncodes + counts.Count(c => c == DownloadRecoveryPoint.IntervalEncodingStarted),
                    ProfileLanguage = analyzer.Any(a => a.Profile && a.Language), MediaLanguage = events.Any(e => !e.Service && e.Language)
                }));
            }
            finally { DownloadRecoveryCheckpoint.Observer = null; await app.ShutdownAsync(); }
        }
    }
}
