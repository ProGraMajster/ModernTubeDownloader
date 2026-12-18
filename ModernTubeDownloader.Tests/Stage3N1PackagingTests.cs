using System.Security.Cryptography;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [PresetNativeTheory]
    [InlineData("combined", "clip.mp4", "aac", "mp4", "m4a", "aac")]
    [InlineData("manual", "clip.mp4", "manual-aac", "mp4", "m4a", "aac")]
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
    [InlineData(false, "combined", "combined.html", "aac", "mp4", "m4a", "aac")]
    [InlineData(true, "combined", "combined.html", "aac", "mp4", "m4a", "aac")]
    [InlineData(false, "fallback", "fallback.mpd", "mp4", "vp9+fopus", "mp4", "vp9,opus")]
    [InlineData(true, "fallback", "fallback.mpd", "mp4", "vp9+fopus", "mp4", "vp9,opus")]
    [Trait("Fixture", "Stage3N1Controls")]
    public Task PackagingFromMainWindow(bool modern, string name, string file, string choice, string selected,
        string extension, string codecs) => CheckPackageAsync(name, file, choice, selected, extension, codecs, modern);

    private static void AddFromShell(AppServices app, bool modern, string url, string choice)
    {
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        app.Localization.SetLanguage(modern ? "pl" : "en");
        using var host = ModernFormsTestHost.Create();
        var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
        var shell = host.Show(owner, 1410, 960);
        var view = Assert.Single(Descendants(owner.Controls.Owner).OfType<DownloadsView>());
        view.ShowAdvancedOptions = (form, _) => host.ShowDialog(form, shell, new TestViewport(690, 690)).DialogCompletion!;
        Ui(host, () => Find<TextBox>(view, "DownloadUrlInput").Text = url);
        Assert.True(Find<Button>(view, "AnalyzeButton").Enabled);
        // The dashboard arrow opens a menu. Its Video chip invokes the same AnalyzeAsync action directly.
        Click(host, view, modern ? "DashboardChipVideo" : "AnalyzeButton");
        WaitForTool(host, () => Find<Button>(view, "AddToQueueButton").Enabled);
        Click(host, view, "AdvancedOptionsButton");
        TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
        Pump(host, () => Dialog() is not null);
        var modal = Dialog()!;
        var root = Root(Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot));
        Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "--preset-alias");
        Click(host, root, "AdvancedOptionFind");
        Ui(host, () => Find<ComboBox>(root, "BuiltInPreset").SelectedIndex = YtDlpBuiltInPresets.Names.IndexOf(choice));
        Click(host, root, "BuiltInReview");
        Pump(host, () => Find<Button>(root, "BuiltInReview").Enabled);
        Assert.True(Find<Button>(root, "BuiltInConfirm").Enabled, Find<TextBox>(root, "BuiltInDiff").Text);
        Click(host, root, "BuiltInConfirm");
        Pump(host, () => Find<Button>(root, "BuiltInReview").Enabled);
        Assert.StartsWith($"✓ {choice}", Find<TextBox>(root, "BuiltInDiff").Text);
        Click(host, root, "AdvancedOptionsApply");
        Pump(host, () => modal.IsClosed);
        Assert.Empty(app.Queue.Snapshot());
        Click(host, view, "AddToQueueButton");
        Pump(host, () => app.Queue.Snapshot().Count == 1);
    }

    private static void AdmitPackage(AppServices app, string file, string url, string choice)
    {
        var media = choice switch
        {
            "manual-aac" => new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.Aac),
            "manual-m4a" => new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a),
            _ => choice.Split(' ').Aggregate(YtDlpMediaIntent.Default, (current, preset) =>
                YtDlpBuiltInPresets.Single(app.Tools.YtDlp.InstalledVersion, preset).ForVideo(current))
        };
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
            if (modern is null)
            {
                Assert.Equal("Zażółć." + extension, Path.GetFileName(result));
                Assert.True(File.Exists(Path.ChangeExtension(result, "json")));
                Assert.Single(await verified.Archives.SearchAsync("fixture", "", 20, token));
                Assert.Contains(sha256, working.Values);
                var primary = Assert.Single(job.Artifacts!.Value, a => a.Kind == DownloadArtifactKind.PrimaryMedia);
                Assert.Equal(result, primary.Path);
                Assert.Equal(extension, primary.Format);
                Assert.Equal(sha256, primary.Sha256, ignoreCase: true);
            }
        }
        finally { await verified.ShutdownAsync(); }
    }

    [PresetNativeTheory]
    [InlineData("JournalSaved")]
    [InlineData("PrimaryMediaRenamed")]
    [Trait("Fixture", "Stage3N1Cut")]
    public async Task PackagingCut(string point)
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
            AdmitPackage(app, "clip.mp4", $"{Origin}/{key}/clip.mp4", "aac");
            id = Assert.Single(app.Queue.Snapshot()).Id;
            app.Queue.SetPaused(false);
            await app.Queue.SaveAsync(token);
            await app.Settings.SaveAsync(token);
            await app.ShutdownAsync();
        }
        var cut = Enum.Parse<DownloadRecoveryPoint>(point);
        await WriteChildRequestAsync(home, id, cut, token);
        await RunChildAsync(home, id, "cut", token, cut);
        var journal = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications"), "*.json"));
        File.Copy(journal, Path.Combine(home, "at-cut.json"));
        var entry = JsonDocument.Parse(File.ReadAllText(journal)).RootElement.GetProperty("entries")
            .EnumerateArray().Single(e => e.GetProperty("artifact").GetProperty("required").GetBoolean());
        var primary = entry.GetProperty("artifact");
        var final = primary.GetProperty("path").GetString()!;
        Assert.EndsWith("Zażółć.m4a", final);
        Assert.Equal(cut == DownloadRecoveryPoint.PrimaryMediaRenamed, File.Exists(final));
        Assert.NotEmpty(Requests(key));
        await File.WriteAllTextAsync(Path.Combine(home, "request-key.txt"), key, token);
    }

    private static async Task<string> PackageToolAsync(string role, string[] arguments, CancellationToken token)
    {
        var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
            new(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + role)!, arguments), token);
        Assert.True(result.IsSuccess, result.StandardErrorText);
        return result.StandardOutputText;
    }
}
