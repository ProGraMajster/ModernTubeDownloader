using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    private sealed class TransferAudio(string url, string adts, long length, TransferVolume volume) : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            if (request.Arguments.Contains("--dump-single-json"))
                return new TransferMetadata(url, length).RunAsync(request, token);
            Assert.Contains("--extract-audio", request.Arguments);
            var directory = request.Arguments.SkipWhile(value => value != "-P").Skip(1).First();
            var raw = Path.Combine(directory, "fixture.m4a");
            File.Copy(adts, raw);
            Interlocked.Add(ref volume.Available, -length);
            request.StandardOutputLine!.Invoke("MTD_FILE|" + raw);
            return Task.FromResult(new ProcessRunResult(0, [], [], TimeSpan.Zero));
        }
    }

    [Stage3JMediaFact]
    public async Task TransferReservationAudioWrapUsesRemainingSpace()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var home = Stage3JPlaylistJoinTests.CreateFixture(Stage3JQualification.RequireEvidence(), "transfer-audio");
        var paths = await Stage3JPlaylistJoinTests.MakeProfileAsync(home, token);
        var adts = Path.Combine(home, "fixture.aac");
        var generated = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
            new(Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG")!,
                ["-v", "error", "-nostdin", "-n", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo",
                    "-t", "2", "-c:a", "aac", "-f", "adts", adts]), token);
        Assert.True(generated.IsSuccess, generated.StandardErrorText);
        var length = new FileInfo(adts).Length;
        const string url = "https://example.test/fixture";
        var volume = new TransferVolume(64 * TransferMiB + 3 * length);
        var replay = new TransferAudio(url, adts, length, volume);
        using var app = AppServices.CreateCore(paths, new HttpClient(new LiveOffline()), null, null, null, true,
            AppBranding.Version, storageProbe: volume, ytDlpInvocations: replay);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var item = new DownloadQueueItem
            {
                SourceUrl = url, VideoId = "synthetic", QualityPresetId = "720", AttemptCount = 1,
                YtDlpOptionSnapshot = YtDlpJobOptions.Capture(new(), YtDlpConfigurationLevel.Job,
                    app.Settings.Current.LegacyArguments, new YtDlpMediaIntent(Audio: YtDlpAudioFormat.M4a))
            };
            long Observed() => Assert.Single(app.Queue.Storage.Space([new(home, 0)])).Others;
            long initial = -1, wrap = -1;
            var failure = await Record.ExceptionAsync(() => app.VODExecutor.ExecuteAsync(item, (apply, persist) =>
            {
                apply(item);
                if (!persist || item.Status != DownloadStatus.DownloadingAudio) return;
                if (item.TemporaryFiles.Count == 0) initial = Observed();
                else
                {
                    wrap = Observed();
                    limit.Cancel();
                    token.ThrowIfCancellationRequested();
                }
            }, token));
            output.WriteLine($"audio bytes={length} reserved={initial} wrap={wrap} free={volume.Available} remaining={Observed()} failure={failure}");
            Assert.Equal(0, Observed());
            Assert.Equal(3 * length, initial);
            Assert.IsAssignableFrom<OperationCanceledException>(failure);
            Assert.Equal(2 * length, wrap);
        }
        finally { await app.ShutdownAsync(); }
    }
}
