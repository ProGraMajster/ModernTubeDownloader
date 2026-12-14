using System.Text.Json;

namespace ModernTubeDownloader.Android.Runtime;

public sealed partial class RuntimeSession
{
    public Task CheckHttpsAsync() => PerformAsync(RuntimeOperation.Diagnostic, "", async token =>
    {
        await ReadyAsync(token);
        await RunAsync(new("https"), token);
    });

    public Task FixtureSuiteAsync() => PerformAsync(RuntimeOperation.Diagnostic, "", async token =>
    {
        await ReadyAsync(token);
        var metadata = await AnalyzeSourceAsync(null, "media", token);
        if (!metadata.Title.Contains("gęślą", StringComparison.Ordinal) || metadata.Formats.Count < 2)
            throw new InvalidDataException("FIXTURE_METADATA_INVALID");
        Record("FIXTURE_METADATA_UNICODE");
        var exact = metadata.Formats.First(format => format.HasVideo && !format.HasAudio).Id;
        var video = await DownloadSourceAsync(metadata, null, "media", false, exact, false, token);
        RequireCodec(video, "video", "h264");
        RequireContainer(video, "mp4");
        if (StreamTypes(video).Contains("audio")) throw new InvalidDataException("FIXTURE_VIDEO_FORMAT");
        Record("FIXTURE_EXACT_VIDEO");

        var merged = await DownloadSourceAsync(metadata, null, "media", false, "", false, token);
        RequireCodec(merged, "video", "h264");
        RequireCodec(merged, "audio", "aac");
        RequireContainer(merged, "mp4");
        Record("FIXTURE_MP4_MERGE");

        var combined = await AnalyzeSourceAsync(null, "combined", token);
        if (!combined.Formats.Any(format => format.HasAudio && format.HasVideo))
            throw new InvalidDataException("FIXTURE_MUXED_INPUT_MISSING");
        var audio = await DownloadSourceAsync(combined, null, "combined", true, "", false, token);
        RequireCodec(audio, "audio", "aac");
        if (StreamTypes(audio).Contains("video")) throw new InvalidDataException("FIXTURE_AUDIO_FORMAT");
        Record("FIXTURE_EXTRACT_AUDIO");

        var subtitled = await DownloadSourceAsync(metadata, null, "media", false, "", true, token);
        RequireCodec(subtitled, "subtitle", "subrip");
        RequireContainer(subtitled, "matroska");
        if (subtitled.Subtitles is not ["media.en.srt"] ||
            !File.ReadAllText(Path.Combine(subtitled.Directory, subtitled.Subtitles[0])).Contains("Zażółć", StringComparison.Ordinal))
            throw new InvalidDataException("FIXTURE_SUBTITLE_CONVERSION");
        Publish(Snapshot with { Output = subtitled });
        Record("FIXTURE_MKV_CONVERSION_EMBEDDING");

        var cancelledDirectory = NewDirectory("operations");
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            cancellation.CancelAfter(TimeSpan.FromSeconds(15));
            var sawTransfer = false;
            try
            {
                await worker!.RunAsync(new("download", Fixture: "slow"), cancelledDirectory, row =>
                {
                    if (row.GetProperty("event").GetString() != "progress" ||
                        !row.TryGetProperty("downloaded", out var bytes) || bytes.ValueKind != JsonValueKind.Number ||
                        !bytes.TryGetInt64(out var count) || count == 0 || Number(row, "speed") is not > 0) return;
                    sawTransfer = true;
                    Record("FIXTURE_TRANSFER_PROGRESS", row.Clone());
                    cancellation.Cancel();
                }, cancellation.Token);
                throw new InvalidOperationException("FIXTURE_CANCEL_COMPLETED");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && sawTransfer)
            {
                if (File.Exists(Path.Combine(cancelledDirectory, "media.mp4")))
                    throw new InvalidDataException("FIXTURE_CANCEL_PUBLISHED");
                Record("FIXTURE_CANCEL_AND_REAP");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("FIXTURE_NO_TRANSFER_PROGRESS");
            }
        }
        _ = await AnalyzeSourceAsync(null, "media", token);
        Record("FIXTURE_REUSE_AFTER_CANCEL");
        Record("FIXTURE_PASS");
    });

    public Task WorkerLifetimeSuiteAsync() => PerformAsync(RuntimeOperation.Diagnostic, "", async token =>
    {
        await ReadyAsync(token);
        var metadata = await AnalyzeSourceAsync(null, "delayed", token);
        if (metadata.Formats.Count < 2) throw new InvalidDataException("LIFETIME_ANALYSIS_FORMATS");
        Record("LIFETIME_LONG_ANALYSIS_PASS");

        var transfer = NewDirectory("operations");
        var observed = false;
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            try
            {
                await RunAsync(new("download", Fixture: "slow"), cancellation.Token, row =>
                {
                    if (row.GetProperty("event").GetString() != "progress" || Number(row, "downloaded") is not >= 8 * 1024 * 1024) return;
                    observed = true;
                    cancellation.Cancel();
                }, transfer, TimeSpan.FromSeconds(25));
            }
            catch (OperationCanceledException) when (observed && !token.IsCancellationRequested) { }
        }
        if (!observed || File.Exists(Path.Combine(transfer, "media.mp4")))
            throw new InvalidDataException("LIFETIME_TRANSFER_INVALID");
        Record("LIFETIME_TRANSFER_CANCEL_PASS");

        var ffmpeg = new WorkerRequest("lifecycle", Fixture: "ffmpeg");
        await RunAsync(ffmpeg, token, timeout: TimeSpan.FromSeconds(80));
        Record("LIFETIME_LONG_FFMPEG_PASS");
        var childStarted = false;
        var childCancelled = false;
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            try
            {
                await RunAsync(ffmpeg, cancellation.Token, row =>
                {
                    if (row.GetProperty("event").GetString() != "fixture-ffmpeg") return;
                    childStarted = true;
                    cancellation.CancelAfter(TimeSpan.FromSeconds(2));
                });
            }
            catch (OperationCanceledException) when (childStarted && cancellation.IsCancellationRequested && !token.IsCancellationRequested)
            { childCancelled = true; }
        }
        if (!childCancelled) throw new InvalidDataException("LIFETIME_FFMPEG_CANCEL_MISSING");
        Record("LIFETIME_FFMPEG_CANCEL_PASS");

        try
        {
            await RunAsync(new("lifecycle", Fixture: "wait"), token, timeout: TimeSpan.FromSeconds(2));
            throw new InvalidDataException("LIFETIME_TIMEOUT_MISSING");
        }
        catch (TimeoutException error) when (error.Message == "WORKER_TIMEOUT") { }
        Record("LIFETIME_TIMEOUT_PASS");
        _ = await AnalyzeSourceAsync(null, "media", token);
        Record("LIFETIME_FIXTURE_PASS");
    });

}
