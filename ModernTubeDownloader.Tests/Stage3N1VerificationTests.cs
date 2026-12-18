using System.Security.Cryptography;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Fact]
    [Trait("Fixture", "Stage3N1Verification")]
    public void PackagingResourcesAndOldResultsDoNotRequireAProbe()
    {
        var text = new LocalizationService("en");
        Assert.Equal(16, text.AvailableLanguages.Count());
        foreach (var language in text.AvailableLanguages)
            foreach (var suffix in new[] { "Expected", "Verified", "CodecPreference", "M4aRequired" })
                Assert.False(string.IsNullOrWhiteSpace(text.GetResources(language)["MediaOptions." + suffix]));
        var old = new DownloadQueueItem { FinalFile = "offline.m4a", Status = DownloadStatus.Completed };
        Assert.Equal(old.FinalFile, DownloadsView.CompletedMediaDetails(old, text));
        Assert.Contains("MP4 (.m4a)", PresetPresentation.Forecast(new(Audio: YtDlpAudioFormat.M4a), text));
        Assert.DoesNotContain("ADTS", PresetPresentation.Forecast(new(Audio: YtDlpAudioFormat.M4a), text));
    }

    [PresetNativeTheory]
    [InlineData(FileConflictBehavior.Rename)]
    [InlineData(FileConflictBehavior.Fail)]
    [Trait("Fixture", "Stage3N1Verification")]
    public async Task PackagingCollisionReservesTheResolvedExtensionAndJson(FileConflictBehavior conflict)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var token = limit.Token;
        var paths = await PresetProfileAsync(conflict.ToString(), token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            app.Settings.Current.ConflictBehavior = conflict;
            var folder = Directory.CreateDirectory(app.Settings.Current.FinalOutputDirectory).FullName;
            var original = RandomNumberGenerator.GetBytes(41);
            foreach (var name in new[] { "Zażółć.m4a", "Zażółć.aac", "Zażółć (2).json" })
                await File.WriteAllBytesAsync(Path.Combine(folder, name), original, token);
            AdmitPackage(app, "clip.mp4", $"{Origin}/{Guid.NewGuid():N}/clip.mp4", "aac");
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            while (Assert.Single(app.Queue.Snapshot()).Status is not (DownloadStatus.Completed or DownloadStatus.Failed))
                await Task.Delay(50, token);
            var job = Assert.Single(app.Queue.Snapshot());
            foreach (var name in new[] { "Zażółć.m4a", "Zażółć.aac", "Zażółć (2).json" })
                Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(folder, name), token));
            if (conflict == FileConflictBehavior.Fail)
            {
                Assert.Equal(DownloadStatus.Failed, job.Status);
                Assert.Equal("OutputOptions.OutputCollision", job.FailureMessageKey);
                Assert.Equal(3, Directory.GetFiles(folder).Length);
                Assert.Empty(app.History.Snapshot());
                Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
                Assert.Single(Directory.GetFiles(app.Settings.Current.TemporaryDirectory, "source.m4a", SearchOption.AllDirectories));
                return;
            }
            Assert.Equal(DownloadStatus.Completed, job.Status);
            Assert.Equal(Path.Combine(folder, "Zażółć (3).aac"), job.FinalFile);
            Assert.Equal(job.FinalFile, Assert.Single(app.History.Snapshot()).FinalPath);
            Assert.True(File.Exists(Path.ChangeExtension(job.FinalFile, "json")));
            Assert.Equal(5, Directory.GetFiles(folder).Length);
            Assert.Single(await app.Archives.SearchAsync("fixture", "", 20, token));
        }
        finally { await app.ShutdownAsync(); }
    }

    [PresetNativeTheory]
    [InlineData("clip.mp4")]
    [Trait("Fixture", "Stage3N1Verification")]
    public async Task VerifyRealPackagingAndLosslessM4aFallback(string file)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var paths = await PresetProfileAsync("wrap", token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var ffmpeg = new FfmpegService(new(app.Logger), app.Tools, app.Logger);
            var folder = Directory.CreateDirectory(app.Settings.Current.TemporaryDirectory).FullName;
            var raw = Path.Combine(folder, "misleading.m4a");
            var clip = Path.Combine(MediaRoot, file);
            var track = Path.Combine(MediaRoot, "aac.m4a");
            var aac = new YtDlpMediaIntent(Audio: YtDlpAudioFormat.Aac);
            var m4a = aac with { Audio = YtDlpAudioFormat.M4a };
            async Task<MediaProbeResult> Probe(string path) => Assert.IsType<MediaProbeResult>(
                await ffmpeg.TryProbeMediaAsync(path, token, localArtifact: true));
            await PackageToolAsync("FFMPEG", ["-v", "error", "-n", "-i", clip, "-map", "0:a:0", "-c:a", "copy", "-f", "adts", raw], token);
            var before = File.ReadAllBytes(raw);
            var probe = await Probe(raw);
            Assert.Equal("aac", MediaPackaging.Resolve(raw, aac, probe, token));
            var refuse = Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(raw, m4a, probe, token));
            Assert.Equal(MediaPackaging.M4aRequired, DownloadFailureClassifier.Classify(refuse).UserMessageKey);
            await Assert.ThrowsAsync<InvalidDataException>(() => ffmpeg.WrapAdtsAsync(raw, folder, aac, token));
            var wrapped = await ffmpeg.WrapAdtsAsync(raw, folder, m4a, token);
            Assert.Equal("m4a", MediaPackaging.Resolve(wrapped, m4a, await Probe(wrapped), token));
            await AssertAacCopyAsync(raw, wrapped, paths, token);
            await Assert.ThrowsAsync<InvalidDataException>(() => ffmpeg.HashAudioPacketsAsync(wrapped, token, 44100));
            Assert.Equal(before, File.ReadAllBytes(raw));
            var unsupported = Path.Combine(folder, "unsupported.m4a");
            var mpeg2 = (byte[])before.Clone();
            mpeg2[1] |= 8;
            File.WriteAllBytes(unsupported, mpeg2);
            var unsafeWrap = await Assert.ThrowsAsync<InvalidDataException>(() => ffmpeg.WrapAdtsAsync(unsupported, folder, m4a, token));
            Assert.Equal(MediaPackaging.M4aRequired, unsafeWrap.Message);
            Assert.Equal(mpeg2, File.ReadAllBytes(unsupported));
            Assert.Single(Directory.GetFiles(folder, "wrapped-*.m4a"));

            var reversed = Path.Combine(folder, "audio.aac");
            File.Copy(track, reversed);
            Assert.Equal("m4a", MediaPackaging.Resolve(reversed, aac, await Probe(reversed), token));
            var truncated = Path.Combine(folder, "truncated.m4a");
            File.WriteAllBytes(truncated, before[..^1]);
            var truncatedProbe = await Probe(truncated);
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(truncated, aac, truncatedProbe, token));
            var boxed = await Probe(track);
            File.WriteAllBytes(truncated, File.ReadAllBytes(track)[..^1]);
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(truncated, aac, boxed, token));
            var badBrand = File.ReadAllBytes(track);
            var typeSize = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(badBrand);
            badBrand.AsSpan(8, typeSize - 8).Fill((byte)'?');
            File.WriteAllBytes(truncated, badBrand);
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(truncated, aac, boxed, token));
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(raw, aac, boxed, token));
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(raw, aac, probe with { HasProbeErrors = true }, token));
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(raw, aac, probe with { AudioCodecs = ["opus"] }, token));
            var movie = await Probe(clip);
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(clip, aac, movie, token));
            var two = Path.Combine(folder, "two.m4a");
            await PackageToolAsync("FFMPEG", ["-v", "error", "-n", "-i", track, "-map", "0:a", "-map", "0:a", "-c", "copy", two], token);
            var pair = await Probe(two);
            Assert.Throws<InvalidDataException>(() => MediaPackaging.Resolve(two, aac, pair, token));
            var cover = Path.Combine(folder, "cover.m4a");
            await PackageToolAsync("FFMPEG", ["-v", "error", "-n", "-i", clip, "-map", "0:a", "-map", "0:v",
                "-c:a", "copy", "-c:v", "mjpeg", "-frames:v", "1", "-disposition:v", "attached_pic", cover], token);
            var covered = await Probe(cover);
            Assert.False(covered.HasVideo);
            Assert.Equal("m4a", MediaPackaging.Resolve(cover, m4a, covered, token));
            Assert.Empty(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }
}
