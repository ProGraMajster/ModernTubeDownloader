using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    private const long TransferMiB = 1L << 20;

    private sealed class TransferVolume(long available) : IQueueStorageProbe
    {
        public long Available = available;
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
        public long? AvailableBytes(string directory) => Interlocked.Read(ref Available);
        public string VolumeKey(string directory) => "one-volume";
    }

    private sealed class TransferMetadata(string url, long length) : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.Contains("--dump-single-json", request.Arguments);
            var manifest = $"#EXTM3U\n#EXTINF:4,\n#EXT-X-BYTERANGE:{length / 2}@0\nmedia.ts\n" +
                $"#EXTINF:4,\n#EXT-X-BYTERANGE:{length / 2}\nmedia.ts\n#EXT-X-ENDLIST";
            var metadata = JsonSerializer.Serialize(new
            {
                id = "synthetic", title = "Fixture", webpage_url = url, duration = 8,
                formats = new[] { new { format_id = "22", ext = "mp4", vcodec = "h264", acodec = "aac",
                    height = 720, filesize = length, protocol = "m3u8_native", url, hls_media_playlist_data = manifest } }
            });
            return Task.FromResult(new ProcessRunResult(0, [metadata], [], TimeSpan.Zero));
        }
    }

    [Fact]
    public void TransferReservationReplacementAndAdditionalSpaceAreDifferent()
    {
        var storage = new QueueStorageSafety(new TransferVolume(400 * TransferMiB));
        using var owner = storage.OpenReservation();
        owner.Refresh(new StorageAllocation(root, 300 * TransferMiB));
        var check = Assert.Single(storage.Space([new(root, 100 * TransferMiB)]));
        output.WriteLine($"free={check.Free} required={check.Required} others={check.Others}");
        Assert.Equal(164 * TransferMiB, check.Required);
        Assert.Equal(300 * TransferMiB, check.Others);
        Assert.Throws<StorageCommitmentException>(() => storage.Preflight(root, 100 * TransferMiB));
        owner.Refresh(new StorageAllocation(root, 100 * TransferMiB));
        Assert.Equal(100 * TransferMiB, Assert.Single(storage.Space([new(root, 0)])).Others);
        using var concurrent = storage.OpenReservation();
        concurrent.Refresh(new StorageAllocation(root, 236 * TransferMiB));
        Assert.Throws<StorageCommitmentException>(() => owner.Refresh(new StorageAllocation(root, 100 * TransferMiB + 1)));
        Assert.Equal(336 * TransferMiB, Assert.Single(storage.Space([new(root, 0)])).Others);
        Assert.False(storage.State.IsBlocked);
    }

    [Theory]
    [InlineData("cancel")] [InlineData("remux")] [InlineData("competing")] [InlineData("drop")]
    public async Task TransferReservationHlsChecksActualAllocationAndReleasesIt(string mode)
    {
        const long margin = 64 * TransferMiB;
        var length = mode == "cancel" ? 100 * TransferMiB : 1024;
        var volume = new TransferVolume(mode == "cancel" ? 400 * TransferMiB : margin + 3 * length);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var requests = 0;
        server.MapGet("/media.ts", async (HttpContext http) =>
        {
            var index = Interlocked.Increment(ref requests);
            if (mode == "cancel") { stop.Cancel(); return; }
            if (index == 2) Interlocked.Exchange(ref volume.Available, margin + 2 * length - (mode == "drop" ? 1 : 0));
            http.Response.StatusCode = 206;
            http.Response.Headers.ETag = "\"synthetic\"";
            http.Response.Headers.ContentRange = $"bytes {(index - 1) * 512}-{index * 512 - 1}/1024";
            http.Response.ContentLength = 512;
            await http.Response.Body.WriteAsync(new byte[512]);
        });
        await server.StartAsync(stop.Token);
        var url = server.Urls.Single() + "/fixture.m3u8";
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        await SaveCustomToolSettingsAsync(paths);
        using var app = AppServices.CreateCore(paths, new HttpClient(new LiveOffline()), null, null, null, true,
            AppBranding.Version, storageProbe: volume, ytDlpInvocations: new TransferMetadata(url, length));
        await app.Tools.Initialization;
        app.Settings.Current.TemporaryDirectory = Path.Combine(root, "scratch");
        app.Settings.Current.FinalOutputDirectory = Path.Combine(root, "output");
        var item = new DownloadQueueItem { SourceUrl = url, VideoId = "synthetic", QualityPresetId = "720", AttemptCount = 1 };
        var storage = app.Queue.Storage;
        using var other = storage.OpenReservation();
        if (mode == "competing") other.Refresh(new StorageAllocation(root, 1));
        long Observed() => Assert.Single(storage.Space([new(root, 0)])).Others;
        long initial = -1, remux = -1;
        var failure = await Record.ExceptionAsync(() => app.VODExecutor.ExecuteAsync(item, (apply, persist) =>
        {
            apply(item);
            if (!persist) return;
            if (item.Status == DownloadStatus.DownloadingVideo) initial = Observed();
            if (item.Status == DownloadStatus.Merging)
            {
                remux = Observed();
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }
        }, stop.Token));
        output.WriteLine($"mode={mode} requests={requests} reserved={initial} remux={remux} remaining={Observed()} " +
            $"free={volume.Available} blocked={storage.State.Kind} failure={failure}");
        await app.ShutdownAsync();
        Assert.Equal(mode == "competing" ? 1 : 0, Observed());
        Assert.Equal(mode == "drop", storage.State.IsBlocked);
        if (mode == "competing")
        {
            Assert.IsType<StorageCommitmentException>(failure);
            Assert.Equal(0, requests);
            return;
        }
        Assert.Equal(3 * length, initial);
        Assert.Equal(mode == "cancel" ? 1 : 2, requests);
        if (mode == "drop") Assert.IsType<StorageSpaceException>(failure);
        else Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(mode == "remux" ? 2 * length : -1, remux);
    }
}
