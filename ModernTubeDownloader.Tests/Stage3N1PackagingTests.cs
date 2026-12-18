using System.Security.Cryptography;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [PresetNativeTheory]
    [InlineData("combined", "clip.mp4", "aac", "mp4", "aac", "aac")]
    [InlineData("manual", "clip.mp4", "manual-aac", "mp4", "aac", "aac")]
    [InlineData("container", "clip.mp4", "manual-m4a", "mp4", "m4a", "aac")]
    [InlineData("track", "split.mpd", "aac", "aac", "m4a", "aac")]
    [InlineData("convert", "fallback.mpd", "aac", "fopus", "m4a", "aac")]
    [InlineData("fallback", "fallback.mpd", "mp4", "vp9+fopus", "mp4", "vp9,opus")]
    [InlineData("mp4", "mix.mpd", "mp4", "avc+aac", "mp4", "h264,aac")]
    [InlineData("mkv", "mix.mpd", "mkv", "vp9+fopus", "mkv", "vp9,opus")]
    [InlineData("forward", "mix.mpd", "mp4 mkv", "avc+aac", "mkv", "h264,aac")]
    [InlineData("reverse", "mix.mpd", "mkv mp4", "avc+aac", "mp4", "h264,aac")]
    [Trait("Fixture", "Stage3N1Service")]
    public Task PackagingThroughQueue(string name, string file, string choice, string selected, string extension, string codecs) =>
        CheckPackageAsync(name, file, choice, selected, extension, codecs, null);

    [PresetNativeTheory]
    [InlineData(false, "combined", "combined.html", "aac", "mp4", "aac", "aac")]
    [InlineData(true, "combined", "combined.html", "aac", "mp4", "aac", "aac")]
    [InlineData(false, "fallback", "fallback.mpd", "mp4", "vp9+fopus", "mp4", "vp9,opus")]
    [InlineData(true, "fallback", "fallback.mpd", "mp4", "vp9+fopus", "mp4", "vp9,opus")]
    [Trait("Fixture", "Stage3N1Controls")]
    public Task PackagingFromMainWindow(bool modern, string name, string file, string choice, string selected,
        string extension, string codecs) => CheckPackageAsync(name, file, choice, selected, extension, codecs, modern);

    private static void AddFromShell(AppServices app, bool modern, string url, string choice, bool archive = false)
    {
        using var host = ModernFormsTestHost.Create();
        var view = OpenLocalDownloads(app, modern, host);
        StartLocalAnalysis(host, view, modern, url);
        WaitForTool(host, () => Find<Button>(view, "AddToQueueButton").Enabled);
        Click(host, view, "AdvancedOptionsButton");
        TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
        Pump(host, () => Dialog() is not null);
        var modal = Dialog()!;
        var root = Root(Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot));
        if (archive)
        {
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "--download-archive");
            Click(host, root, "AdvancedOptionFind");
            Ui(host, () => Find<ComboBox>(root, "Archive.Mode").SelectedIndex = (int)DownloadArchiveMode.DownloadAgain);
            Ui(host, () => Find<TextBox>(root, "Archive.Name").Text = "fixture");
        }
        if (choice == "manual-m4a")
        {
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "--audio-format");
            Click(host, root, "AdvancedOptionFind");
            Ui(host, () => Find<ComboBox>(root, "MediaOptions.Audio").SelectedIndex = 1 + (int)YtDlpAudioFormat.M4a);
        }
        else if (choice != "original") ApplyBuiltIn(app, host, root, choice);
        Click(host, root, "AdvancedOptionsApply");
        Pump(host, () => modal.IsClosed);
        Assert.Empty(app.Queue.Snapshot());
        Click(host, view, "AddToQueueButton");
        Pump(host, () => app.Queue.Snapshot().Count == 1);
    }

    private static void ApplyBuiltIn(AppServices app, ModernFormsTestHost host, Control root, string choice)
    {
        Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "--preset-alias");
        Click(host, root, "AdvancedOptionFind");
        Ui(host, () => Find<ComboBox>(root, "BuiltInPreset").SelectedIndex = YtDlpBuiltInPresets.Names.IndexOf(choice));
        Click(host, root, "BuiltInReview");
        Pump(host, () => Find<Button>(root, "BuiltInReview").Enabled);
        Assert.True(Find<Button>(root, "BuiltInConfirm").Enabled, Find<TextBox>(root, "BuiltInDiff").Text);
        var forecast = Find<TextBox>(root, "BuiltInDiff").Text;
        Assert.Contains(app.Localization["MediaOptions.Expected"], forecast);
        Assert.Contains(choice == "aac" ? "ADTS (.aac) / MP4 (.m4a)" : app.Localization["MediaOptions.CodecPreference"], forecast);
        Click(host, root, "BuiltInConfirm");
        Pump(host, () => Find<Button>(root, "BuiltInReview").Enabled);
        Assert.StartsWith($"✓ {choice}", Find<TextBox>(root, "BuiltInDiff").Text);
    }

    private static void AdmitPackage(AppServices app, string file, string url, string choice, bool defaultName = false)
    {
        var media = choice switch
        {
            "manual-aac" => new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.Aac),
            "manual-m4a" => new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a),
            _ => choice.Split(' ').Aggregate(YtDlpMediaIntent.Default, (current, preset) =>
                YtDlpBuiltInPresets.Single(app.Tools.YtDlp.InstalledVersion, preset).ForVideo(current))
        };
        if (!defaultName)
            media = media with { Output = new("Zażółć.%(ext)s", Metadata: true),
                Workflow = new(Archive: new("fixture", DownloadArchiveMode.DownloadAgain)) };
        var metadata = new VideoMetadata { Id = Path.GetFileNameWithoutExtension(file), Title = "Clip", WebpageUrl = url };
        app.Queue.Add(DownloadPreparation.PrepareVideo(metadata, QualityPreset.Find("best"),
            PreferredVideoContainer.Auto, media: media, hasExplicitMedia: true));
    }

    private static async Task CheckPackageAsync(string name, string file, string choice, string selected,
        string extension, string codecs, bool? modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = limit.Token;
        var paths = await PresetProfileAsync(name + (modern?.ToString() ?? ""), token);
        var key = Guid.NewGuid().ToString("N");
        var url = $"{Origin}/{key}/{file}";
        YtDlpMediaIntent? frozen;
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                if (modern.HasValue) AddFromShell(app, modern.Value, url, choice);
                else AdmitPackage(app, file, url, choice);
                var queued = Assert.Single(app.Queue.Snapshot());
                Assert.Equal(modern.HasValue ? 2 : 6, queued.YtDlpOptionSnapshot!.Value.GetProperty("schemaVersion").GetInt32());
                frozen = YtDlpJobOptions.MediaForEditing(queued);
                Assert.NotNull(frozen);
                Assert.DoesNotContain("preset-alias", queued.YtDlpOptionSnapshot.ToString());
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        var working = new Dictionary<string, string>();
        static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                var job = Assert.Single(app.Queue.Snapshot());
                Assert.Equal(frozen, YtDlpJobOptions.Read(job, app.Settings.Current.LegacyArguments)!.Media);
                DownloadRecoveryCheckpoint.Observer = point =>
                {
                    if (point != DownloadRecoveryPoint.JournalSaved) return;
                    foreach (var source in Directory.GetFiles(app.Settings.Current.TemporaryDirectory, "*", SearchOption.AllDirectories))
                        working[Path.GetFileName(source)] = Hash(source);
                };
                app.Queue.SetPaused(false);
                await app.StartWorkAsync();
                while (app.Queue.Find(job.Id) is { } row && row.Status != DownloadStatus.Completed)
                {
                    Assert.True(row.Status is not (DownloadStatus.Cancelled or DownloadStatus.Failed),
                        $"{row.FailureMessageKey} {row.FailureTechnicalSummary}");
                    await Task.Delay(50, token);
                }
            }
            finally { DownloadRecoveryCheckpoint.Observer = null; await app.ShutdownAsync(); }
        }
        using var verified = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            var job = Assert.Single(verified.Queue.Snapshot());
            Assert.Equal(DownloadStatus.Completed, job.Status);
            var result = Assert.Single(verified.History.Snapshot()).FinalPath;
            Assert.Equal(result, job.FinalFile);
            var sha256 = Hash(result);
            var probe = await PackageToolAsync("FFPROBE", ["-v", "error", "-show_entries",
                "stream=codec_name,codec_type:format=format_name,duration", "-of", "json", result], token);
            using var json = JsonDocument.Parse(probe);
            var info = json.RootElement;
            var requested = Requests(key);
            var ids = requested.Select(line => Path.GetFileName(JsonDocument.Parse(line).RootElement[0].GetString()) switch
            {
                "avc.mp4" => "avc", "vp9.webm" => "vp9", "aac.m4a" => "aac", "opus.webm" => "fopus",
                "clip.mp4" => "mp4", "mpeg.mp3" => "mpeg", _ => null
            }).OfType<string>().Distinct().ToArray();
            await File.WriteAllTextAsync(Path.Combine(paths.RootDirectory, "proof.json"), JsonSerializer.Serialize(new
                { name, modern, choice, frozen, result, sha256, working, info, ids, requested }), token);
            Assert.Equal(selected, string.Join("+", ids));
            Assert.Equal(codecs, string.Join(",", info.GetProperty("streams").EnumerateArray().Select(s => s.GetProperty("codec_name").GetString())));
            var format = info.GetProperty("format").GetProperty("format_name").GetString()!;
            Assert.Contains(name is "combined" or "manual" ? "aac" : extension == "mkv" ? "matroska" : extension, format.Split(','));
            Assert.EndsWith("." + extension, result);
            Assert.Contains(sha256, working.Values);
            var primary = Assert.Single(job.Artifacts!.Value, a => a.Kind == DownloadArtifactKind.PrimaryMedia);
            Assert.Equal(result, primary.Path);
            Assert.Equal(extension, primary.Format);
            Assert.Equal(sha256, primary.Sha256, ignoreCase: true);
            Assert.Equal(primary, Assert.Single(verified.History.Snapshot().Single().Artifacts!.Value,
                a => a.Kind == DownloadArtifactKind.PrimaryMedia));
            var details = DownloadsView.CompletedMediaDetails(job, verified.Localization);
            Assert.Contains(result, details);
            Assert.Contains(extension == "aac" ? "ADTS" : extension.ToUpperInvariant(), details);
            foreach (var codec in codecs.Split(',')) Assert.Contains(codec, details);
            var journal = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications"), "*.json"));
            using var saved = JsonDocument.Parse(File.ReadAllText(journal));
            var plan = saved.RootElement.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("artifact")
                .GetProperty("kind").GetInt32() == (int)DownloadArtifactKind.PrimaryMedia);
            Assert.Equal(result, plan.GetProperty("artifact").GetProperty("path").GetString());
            Assert.Equal(sha256, working[Path.GetFileName(plan.GetProperty("source").GetString()!)]);
            if (name is "combined" or "manual" or "track" or "container")
                await AssertAacCopyAsync(Path.Combine(MediaRoot, name == "track" ? "aac.m4a" : "clip.mp4"), result, paths, token);
            if (modern is null)
            {
                Assert.Equal("Zażółć." + extension, Path.GetFileName(result));
                Assert.True(File.Exists(Path.ChangeExtension(result, "json")));
                Assert.Single(await verified.Archives.SearchAsync("fixture", "", 20, token));
            }
            else Assert.Equal(name == "combined" ? "Clip (1) [combined-1].aac" : "fallback [fallback].mp4", Path.GetFileName(result));
        }
        finally { await verified.ShutdownAsync(); }
    }

    [PresetNativeTheory]
    [InlineData("JournalSaved", "aac", false)]
    [InlineData("PrimaryMediaRenamed", "aac", false)]
    [InlineData("JournalSaved", "mp4", false)]
    [InlineData("PrimaryMediaRenamed", "mp4", false)]
    [InlineData("PrimaryMediaRenamed", "aac", true)]
    [Trait("Fixture", "Stage3N1Cut")]
    public async Task PackagingCut(string point, string target, bool defaultName)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var token = limit.Token;
        var paths = await PresetProfileAsync(point, token);
        var home = Path.GetDirectoryName(paths.RootDirectory)!;
        var key = Guid.NewGuid().ToString("N");
        Guid id;
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            await app.Tools.Initialization.WaitAsync(token);
            var file = target == "aac" ? "clip.mp4" : "fallback.mpd";
            AdmitPackage(app, file, $"{Origin}/{key}/{file}", target, defaultName);
            id = Assert.Single(app.Queue.Snapshot()).Id;
            app.Queue.SetPaused(false);
            await app.Queue.SaveAsync(token);
            await app.Settings.SaveAsync(token);
            await app.ShutdownAsync();
        }
        var cut = Enum.Parse<DownloadRecoveryPoint>(point);
        var trace = Path.Combine(home, "packaging-checkpoints.txt");
        await File.WriteAllTextAsync(trace, "", token);
        await WriteChildRequestAsync(home, id, cut, token);
        await RunChildAsync(home, id, "cut", token, cut);
        var journal = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications"), "*.json"));
        File.Copy(journal, Path.Combine(home, "at-cut.json"));
        using var atCut = JsonDocument.Parse(File.ReadAllText(journal));
        var entry = atCut.RootElement.GetProperty("entries")
            .EnumerateArray().Single(e => e.GetProperty("artifact").GetProperty("required").GetBoolean());
        var primary = entry.GetProperty("artifact");
        var final = primary.GetProperty("path").GetString()!;
        Assert.EndsWith("." + target, final);
        if (!defaultName) Assert.Equal("Zażółć." + target, Path.GetFileName(final));
        Assert.Equal(cut == DownloadRecoveryPoint.PrimaryMediaRenamed, File.Exists(final));
        Assert.NotEmpty(Requests(key));
        await File.WriteAllTextAsync(Path.Combine(home, "request-key.txt"), key, token);
        var requests = Requests(key);
        var before = await ChildObserveAsync(home, id, "observe", token);
        Assert.Equal(DownloadStatus.Interrupted, before.After);
        if (cut == DownloadRecoveryPoint.PrimaryMediaRenamed)
        {
            var bytes = await File.ReadAllBytesAsync(final, token);
            var other = Enumerable.Repeat((byte)0x2a, bytes.Length).ToArray();
            await File.WriteAllBytesAsync(final, other, token);
            var refused = await ChildObserveAsync(home, id, "retry", token);
            Assert.Equal(DownloadStatus.Failed, refused.After);
            Assert.Empty(refused.History);
            Assert.Empty(refused.Archive);
            Assert.Equal(other, await File.ReadAllBytesAsync(final, token));
            await File.WriteAllBytesAsync(final, bytes, token);
        }
        var retry = await ChildObserveAsync(home, id, "retry", token);
        var again = await ChildObserveAsync(home, id, "again", token);
        Assert.Equal(DownloadStatus.Completed, retry.After);
        Assert.Equal(DownloadStatus.Completed, again.After);
        Assert.Equal(final, retry.Final);
        Assert.Equal(final, again.Final);
        Assert.Equal(final, Assert.Single(again.History).FinalPath);
        Assert.Equal(Assert.Single(retry.History).CompletedAt, again.History.Single().CompletedAt);
        var checkpoints = File.ReadAllLines(trace);
        Assert.Single(checkpoints, c => c == "HistorySaved");
        Assert.Single(checkpoints, c => c == "JournalSaved");
        Assert.Single(checkpoints, c => c == "PrimaryMediaRenamed");
        if (defaultName)
        {
            Assert.Empty(again.Archive);
            Assert.DoesNotContain("ArchiveSaved", checkpoints);
        }
        else
        {
            Assert.Single(checkpoints, c => c == "ArchiveSaved");
            Assert.Equal(id, Assert.Single(again.Archive).JobId);
            Assert.Equal(Assert.Single(retry.Archive), again.Archive.Single());
            Assert.True(File.Exists(Path.ChangeExtension(final, "json")));
        }
        Assert.Equal(requests, Requests(key));
        Assert.Equal(primary.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(final))));
        Assert.Equal(defaultName ? 1 : 2, Directory.GetFiles(Path.GetDirectoryName(final)!).Length);
    }

    private static async Task AssertAacCopyAsync(string source, string destination, AppPaths paths, CancellationToken token)
    {
        async Task<(string Hash, double Duration, double[] Pts, double[] Dts)> Read(string path)
        {
            var normalized = Path.Combine(paths.RootDirectory, Guid.NewGuid().ToString("N") + ".aac");
            await PackageToolAsync("FFMPEG", ["-v", "error", "-nostdin", "-n", "-i", path, "-map", "0:a:0",
                "-c:a", "copy", "-f", "adts", normalized], token);
            using var document = JsonDocument.Parse(await PackageToolAsync("FFPROBE", ["-v", "error", "-select_streams",
                "a:0", "-show_packets", "-show_entries", "packet=pts_time,dts_time:format=duration", "-of", "json", path], token));
            var root = document.RootElement;
            static double Value(JsonElement field) => double.Parse(field.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            double[] Times(string key) => root.GetProperty("packets").EnumerateArray().Select(p => Value(p.GetProperty(key))).ToArray();
            return (Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(normalized))),
                Value(root.GetProperty("format").GetProperty("duration")), Times("pts_time"), Times("dts_time"));
        }
        var a = await Read(source);
        var b = await Read(destination);
        Assert.Equal(a.Hash, b.Hash);
        Assert.Equal(48, a.Pts.Length);
        Assert.Equal(a.Pts.Length, b.Pts.Length);
        // The 48 kHz MP4 edit list trims encoder priming and the final padded packet.
        Assert.InRange(Math.Abs(a.Duration - b.Duration), 0, 0.025);
        foreach (var (left, right) in new[] { (a.Pts, b.Pts), (a.Dts, b.Dts) })
        {
            var delta = right[0] - left[0];
            Assert.InRange(Math.Abs(delta), 0, 1024d / 48000 + 0.000002);
            Assert.All(left.Zip(right), pair => Assert.InRange(Math.Abs(pair.Second - pair.First - delta), 0, 0.000002));
        }
    }

    private static async Task<string> PackageToolAsync(string role, string[] arguments, CancellationToken token)
    {
        var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
            new(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + role)!, arguments), token);
        Assert.True(result.IsSuccess, result.StandardErrorText);
        return result.StandardOutputText;
    }
}
