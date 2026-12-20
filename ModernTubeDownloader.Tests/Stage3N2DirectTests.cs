using System.Reflection;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    private static DownloadsView OpenLocalDownloads(AppServices app, bool modern, ModernFormsTestHost host)
    {
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        app.Localization.SetLanguage(modern ? "pl" : "en");
        var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
        var shell = host.Show(owner, 1410, 960);
        var view = Assert.Single(Descendants(owner.Controls.Owner).OfType<DownloadsView>());
        view.ShowJsonDetails = (form, _) => host.ShowDialog(form, shell, new TestViewport(740, 600)).DialogCompletion!;
        view.ShowAdvancedOptions = (form, _) => host.ShowDialog(form, shell, new TestViewport(690, 690)).DialogCompletion!;
        return view;
    }

    private static void StartLocalAnalysis(ModernFormsTestHost host, DownloadsView view, bool modern, string url)
    {
        Ui(host, () => Find<TextBox>(view, "DownloadUrlInput").Text = url);
        Assert.True(Find<Button>(view, "AnalyzeButton").Enabled);
        Click(host, view, modern ? "DashboardChipVideo" : "AnalyzeButton");
    }

    // Observe the actual parsed response after the event. Never supply metadata or change the view's state.
    private static VideoMetadata? ObservedMetadata(DownloadsView view) =>
        (VideoMetadata?)typeof(DownloadsView).GetField("analyzedMetadata", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view);

    [PresetNativeTheory]
    [InlineData(false, "clip.mp4")]
    [InlineData(true, "clip.mp4")]
    [InlineData(false, "combined.html")]
    [InlineData(true, "combined.html")]
    [Trait("Fixture", "Stage3N2Analysis")]
    public async Task CompareDirectAndHtmlAnalysis(bool modern, string file)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var paths = await PresetProfileAsync("analysis" + modern + Path.GetFileNameWithoutExtension(file), limit.Token);
        var key = Guid.NewGuid().ToString("N");
        var url = $"{Origin}/{key}/{file}";
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            using var host = ModernFormsTestHost.Create();
            var view = OpenLocalDownloads(app, modern, host);
            StartLocalAnalysis(host, view, modern, url);
            WaitForTool(host, () => Find<Button>(view, "DetailsButton").Enabled);
            var parsed = Assert.IsType<VideoMetadata>(ObservedMetadata(view));
            var format = Assert.Single(parsed.Formats);
            var state = MediaAvailabilityPolicy.Classify(parsed);
            var options = FormatSelector.GetAvailablePresets(parsed, allowDirectOriginal: true).Select(p => p.Id).ToArray();
            var combo = Find<ComboBox>(view, "QualitySelector");
            var choices = combo.Items.Cast<LocalizedOption<QualityPreset>>().Select(o => o.Label).ToArray();
            var add = Find<Button>(view, "AddToQueueButton").Enabled;
            var traffic = Requests(key, "bytes.jsonl")
                .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
            File.WriteAllText(Path.Combine(paths.RootDirectory, "analysis.json"), JsonSerializer.Serialize(new
            {
                modern, file, url, raw = JsonSerializer.Deserialize<JsonElement>(parsed.RawJson), parsed.MetadataOnly,
                format.Id, format.Width, format.Height, format.VideoCodec, format.AudioCodec,
                availability = state.ToString(), options, choices, add, traffic
            }));
            var request = Assert.Single(traffic);
            Assert.Equal("GET", request[1].GetString());
            Assert.Equal(new FileInfo(Path.Combine(MediaRoot, file)).Length, request[2].GetInt64());
            Assert.False(parsed.MetadataOnly);
            Assert.Equal(MediaAvailabilityKind.Ready, state);
            Assert.Null(format.VideoCodec);
            Assert.Null(format.AudioCodec);
            var direct = file == "clip.mp4";
            Assert.Equal(direct ? "mp4" : "0", format.Id);
            Assert.Equal(direct ? null : 160, format.Width);
            Assert.Equal(direct ? null : 90, format.Height);
            Assert.Equal(direct ? "original" : "best", Assert.Single(options));
            Assert.Equal(app.Localization["Quality." + options[0]], Assert.Single(choices));
            Assert.True(add);
            Click(host, view, "AddToQueueButton");
            Pump(host, () => app.Queue.Snapshot().Count == 1);
            var job = Assert.Single(app.Queue.Snapshot());
            Assert.Equal(url, job.SourceUrl);
            Assert.Equal(format.Id, job.SelectedFormats!.VideoFormatId);
            Assert.True(job.SelectedFormats.RequiresStreamProbe);
        }
        finally { await app.ShutdownAsync(); }
    }

    [PresetNativeTheory]
    [InlineData(false, "original", "mp4")]
    [InlineData(true, "original", "mp4")]
    [InlineData(false, "aac", "aac")]
    [InlineData(true, "aac", "aac")]
    [InlineData(false, "manual-m4a", "m4a")]
    [InlineData(true, "manual-m4a", "m4a")]
    [Trait("Fixture", "Stage3N2Controls")]
    public async Task OriginalThroughReopenedDownloads(bool modern, string choice, string extension)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = limit.Token;
        var paths = await PresetProfileAsync(choice + modern, token);
        var key = Guid.NewGuid().ToString("N");
        var url = $"{Origin}/{key}/clip.mp4";
        YtDlpMediaIntent? media;
        Guid id;
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                app.Settings.Current.AllowMetadataOnlyAnalysis = modern;
                AddFromShell(app, modern, url, choice, archive: true);
                var queued = Assert.Single(app.Queue.Snapshot());
                id = queued.Id;
                AssertSource(queued);
                media = YtDlpJobOptions.MediaForEditing(queued);
                Assert.Equal("fixture", media?.Workflow?.Archive?.Name);
                Assert.Equal(choice == "aac" ? YtDlpFormatMode.Native : YtDlpFormatMode.Mtd, media!.Mode);
                Assert.Equal(choice switch { "aac" => YtDlpAudioFormat.Aac, "manual-m4a" => YtDlpAudioFormat.M4a, _ => (YtDlpAudioFormat?)null }, media.Audio);
                Assert.Single(Requests(key));
                Assert.Empty(app.History.Snapshot());
                Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                var job = Assert.Single(app.Queue.Snapshot());
                AssertSource(job);
                Assert.Equal(media, YtDlpJobOptions.Read(job, app.Settings.Current.LegacyArguments)!.Media);
                Assert.Single(Requests(key));
                await RunOriginalAsync(app, id, DownloadStatus.Completed, token);
            }
            finally { await app.ShutdownAsync(); }
        }
        using var reopened = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            var job = Assert.Single(reopened.Queue.Snapshot());
            AssertSource(job);
            Assert.Equal(DownloadStatus.Completed, job.Status);
            var history = Assert.Single(reopened.History.Snapshot());
            var result = history.FinalPath;
            Assert.Equal(result, job.FinalFile);
            Assert.EndsWith("." + extension, result);
            Assert.Equal(result, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(result)!),
                path => Path.GetExtension(path) is ".aac" or ".mp4" or ".m4a"));
            var primary = Assert.Single(job.Artifacts!.Value, a => a.Kind == DownloadArtifactKind.PrimaryMedia);
            Assert.Equal(primary, Assert.Single(history.Artifacts!.Value, a => a.Kind == DownloadArtifactKind.PrimaryMedia));
            Assert.Equal(extension, primary.Format);
            Assert.Equal(id, primary.JobId);
            var receipt = Assert.Single(await reopened.Archives.SearchAsync("fixture", "", 20, token));
            Assert.Equal(id, receipt.JobId);
            Assert.Equal(DownloadArchiveOrigin.VerifiedPublication, receipt.Origin);
            Assert.Equal(new DownloadArchiveIdentity("generic", "clip"), receipt.Identity);
            var probe = await PackageToolAsync("FFPROBE", ["-v", "error", "-show_entries",
                "stream=codec_name,codec_type,width,height:format=format_name,duration", "-of", "json", result], token);
            var info = JsonSerializer.Deserialize<JsonElement>(probe);
            var format = info.GetProperty("format").GetProperty("format_name").GetString()!;
            var streams = info.GetProperty("streams").EnumerateArray().ToArray();
            Assert.Contains(extension == "aac" ? "aac" : "mp4", format.Split(','));
            Assert.Equal(extension == "mp4" ? "h264,aac" : "aac",
                string.Join(",", streams.Select(s => s.GetProperty("codec_name").GetString())));
            var details = DownloadsView.CompletedMediaDetails(job, reopened.Localization);
            Assert.Contains(extension == "aac" ? "ADTS" : extension.ToUpperInvariant(), details);
            Assert.Contains("aac", details);
            Assert.Contains(result, details);
            var source = Path.Combine(MediaRoot, "clip.mp4");
            if (extension == "mp4")
            {
                Assert.Equal(160, streams[0].GetProperty("width").GetInt32());
                Assert.Equal(90, streams[0].GetProperty("height").GetInt32());
                Assert.Contains("h264", details);
                Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(result));
            }
            else await AssertAacCopyAsync(source, result, paths, token);
            var sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(result)));
            Assert.Equal(sha256, primary.Sha256, ignoreCase: true);
            await File.WriteAllTextAsync(Path.Combine(paths.RootDirectory, "proof.json"), JsonSerializer.Serialize(new
                { modern, choice, job.SourceUrl, job.SelectedFormats, job.QualityPresetId, media, result, sha256,
                    primary, receipt, info, requests = Requests(key) }), token);
        }
        finally { await reopened.ShutdownAsync(); }

        void AssertSource(DownloadQueueItem item)
        {
            Assert.Equal(id, item.Id);
            Assert.Equal(url, item.SourceUrl);
            Assert.Equal("original", item.QualityPresetId);
            Assert.Equal(new FormatSelection("mp4", null, "mp4", null, false, false) { RequiresStreamProbe = true }, item.SelectedFormats);
        }
    }

    private static async Task RunOriginalAsync(AppServices app, Guid id, DownloadStatus expected, CancellationToken token)
    {
        app.Queue.SetPaused(false);
        await app.StartWorkAsync();
        while (true)
        {
            var job = Assert.IsType<DownloadQueueItem>(app.Queue.Find(id));
            if (job.Status == expected) return;
            Assert.True(job.Status is not (DownloadStatus.Cancelled or DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Partial),
                $"{job.Status} {job.FailureMessageKey} {job.FailureTechnicalSummary}");
            await Task.Delay(50, token);
        }
    }

    [PresetNativeTheory]
    [InlineData("error.mp4", false)]
    [InlineData("broken.mp4", false)]
    [InlineData("sound.mp4", false)]
    [InlineData("sound.mp4", true)]
    [InlineData("switch.mp4", true)]
    [InlineData("switch.mp4", false)]
    [Trait("Fixture", "Stage3N2Rejection")]
    public async Task InvalidOriginalCannotPublish(string file, bool audio)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var token = limit.Token;
        var paths = await PresetProfileAsync("reject" + audio + Path.GetFileNameWithoutExtension(file), token);
        var key = Guid.NewGuid().ToString("N");
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            app.Settings.Current.RetryFailedDownloads = false;
            Directory.CreateDirectory(app.Settings.Current.FinalOutputDirectory);
            var url = $"{Origin}/{key}/{file}";
            var metadata = await app.Metadata.AnalyzeLocalAsync(url, token);
            var refresh = file == "switch.mp4" && !audio;
            var media = new YtDlpMediaIntent(Workflow: new(Archive: new("fixture", DownloadArchiveMode.DownloadAgain),
                Network: refresh ? new(Proxy: YtDlpProxyMode.Direct, WithoutCredentials: true) : null));
            if (audio) media = YtDlpBuiltInPresets.Single(app.Tools.YtDlp.InstalledVersion, "aac").ForVideo(media);
            var job = DownloadPreparation.PrepareVideo(metadata, QualityPreset.Original, PreferredVideoContainer.Auto,
                media: media, hasExplicitMedia: true);
            app.Queue.Add(job);
            await RunOriginalAsync(app, job.Id, DownloadStatus.Failed, token);
            var failed = Assert.Single(app.Queue.Snapshot());
            Assert.Null(failed.FinalFile);
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
            Assert.Empty(Directory.GetFiles(app.Settings.Current.FinalOutputDirectory, "*", SearchOption.AllDirectories));
            Assert.True(Requests(key).Length >= 2);
            Assert.Equal(file switch
            {
                "switch.mp4" => "MediaOptions.OriginalChanged",
                "sound.mp4" when audio => "MediaOptions.KeepVideoMissing",
                _ => "MediaOptions.InvalidArtifact"
            }, failed.FailureMessageKey);
            if (file == "switch.mp4")
            {
                Assert.Equal(2, Requests(key).Length);
                Assert.DoesNotContain(Requests(key), line => line.Contains("clip.mp4"));
                Assert.Equal("mp4", failed.SelectedFormats?.VideoFormatId);
                Assert.Equal(url, failed.SourceUrl);
            }
            await File.WriteAllTextAsync(Path.Combine(paths.RootDirectory, "rejection.json"), JsonSerializer.Serialize(new
                { file, audio, failed.FailureMessageKey, failed.FailureCategory, traffic = Requests(key) }), token);
        }
        finally { await app.ShutdownAsync(); }
    }

    [PresetNativeTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3N2Input")]
    public async Task ReplacingPendingAndCompletedUrlsDropsTheOldChoice(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var paths = await PresetProfileAsync("replace" + modern, limit.Token);
        var key = Guid.NewGuid().ToString("N");
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            app.Settings.Current.AllowMetadataOnlyAnalysis = modern;
            app.Settings.Current.DefaultQualityPresetId = "720";
            using var host = ModernFormsTestHost.Create();
            var view = OpenLocalDownloads(app, modern, host);
            var input = Find<TextBox>(view, "DownloadUrlInput");
            var analyze = Find<Button>(view, "AnalyzeButton");
            var add = Find<Button>(view, "AddToQueueButton");
            StartLocalAnalysis(host, view, modern, $"{Origin}/{key}/slow.mp4");
            WaitForTool(host, () => Requests(key).Length > 0);
            Ui(host, () => input.Text = "");
            Assert.False(add.Enabled);
            StartLocalAnalysis(host, view, modern, $"{Origin}/{key}/clip.mp4");
            WaitForTool(host, () => Find<Button>(view, "DetailsButton").Enabled);
            var quality = Find<ComboBox>(view, "QualitySelector");
            Assert.False(add.Enabled);
            Ui(host, () => quality.SelectedIndex = 0);
            Assert.True(add.Enabled);
            Assert.Equal("clip", ObservedMetadata(view)?.Id);
            Assert.Equal("original", Assert.IsType<LocalizedOption<QualityPreset>>(Find<ComboBox>(view, "QualitySelector").SelectedItem).Value.Id);
            StartLocalAnalysis(host, view, modern, $"{Origin}/{key}/aac.m4a");
            Assert.False(add.Enabled);
            WaitForTool(host, () => analyze.Enabled && ObservedMetadata(view) is not null);
            Assert.Equal("none", Assert.Single(ObservedMetadata(view)!.Formats).VideoCodec);
            Assert.False(add.Enabled);
            StartLocalAnalysis(host, view, modern, $"{Origin}/{key}/redirect.mp4");
            WaitForTool(host, () => analyze.Enabled);
            Assert.False(add.Enabled);
            StartLocalAnalysis(host, view, modern, $"{Origin}/{key}/missing.mp4");
            WaitForTool(host, () => analyze.Enabled);
            Assert.Null(ObservedMetadata(view));
            Assert.False(add.Enabled);
            var responses = Requests(key, "status.jsonl").Select(line => JsonSerializer.Deserialize<JsonElement>(line)[1].GetInt32());
            Assert.Equal([302, 404], responses);
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3N2Policy")]
    public void NoFormatCannotUseOriginalOrNative(bool allow)
    {
        const string url = "https://example.invalid/empty";
        var parsed = YtDlpMetadataReader.ReadVideo(["""{"id":"empty","title":"Empty","formats":[]}"""], url, allow);
        Assert.Equal(allow, parsed.MetadataOnly);
        Assert.Empty(FormatSelector.GetAvailablePresets(parsed, allowDirectOriginal: true));
        foreach (var quality in new[] { QualityPreset.Original, QualityPreset.Find("best") })
            foreach (var media in new YtDlpMediaIntent?[] { null, new(YtDlpFormatMode.Native, "b") })
                Assert.Throws<MediaAvailabilityException>(() => DownloadPreparation.PrepareVideo(parsed, quality,
                    PreferredVideoContainer.Auto, media: media, hasExplicitMedia: true));
    }

    [Fact]
    [Trait("Fixture", "Stage3N2Policy")]
    public void DirectSelectionRequiresUnambiguousIdentityAndHonorsConstraints()
    {
        const string url = "https://example.invalid/stream";
        static VideoMetadata Source() => YtDlpMetadataReader.ReadVideo(["""
            {"_type":"video","id":"stream","title":"Test","direct":true,"extractor":"generic","extractor_key":"Generic",
             "url":"https://example.invalid/stream","formats":[{"format_id":"mp4","ext":"mp4","video_ext":"mp4",
             "protocol":"https","url":"https://example.invalid/stream","vcodec":null}]}
            """], url);
        var original = QualityPreset.Original;
        var source = Source();
        Assert.Equal(original, Assert.Single(FormatSelector.GetAvailablePresets(source, allowDirectOriginal: true)));
        Assert.Empty(FormatSelector.GetAvailablePresets(source));
        Assert.DoesNotContain(original, QualityPreset.All);
        Assert.Equal("b*[format_id=mp4]", YtDlpMediaPolicy.ExactFormatSelector("mp4"));
        Assert.True(Utilities.CommandLineArgumentTokenizer.UsesMatchFilters("--match-filter duration>1"));
        Assert.False(Utilities.CommandLineArgumentTokenizer.UsesMatchFilters("--match-filters duration>1 --no-match-filters"));
        var exact = new YtDlpMediaIntent(YtDlpFormatMode.FormatId, "mp4");
        var selected = DownloadPreparation.SelectFormats(source, original, PreferredVideoContainer.Auto, exact);
        Assert.True(selected.RequiresStreamProbe);
        Assert.Equal("mp4", selected.VideoFormatId);
        Assert.Throws<ArgumentException>(() => DownloadPreparation.SelectFormats(source, original,
            PreferredVideoContainer.Auto, exact with { Format = "22" }));
        Assert.Throws<ArgumentException>(() => YtDlpMediaPolicy.ExactFormatSelector("mp4]/b"));
        Assert.False(source.Formats[0].HasVideo);
        Assert.False(source.Formats[0].HasAudio);
        Assert.Null(source.Formats[0].Height);
        foreach (var preset in QualityPreset.All)
            Assert.Throws<InvalidOperationException>(() => FormatSelector.Select(source, preset));
        foreach (var container in new[] { PreferredVideoContainer.Mp4, PreferredVideoContainer.WebM })
            Assert.Empty(FormatSelector.GetAvailablePresets(source, container, allowDirectOriginal: true));
        foreach (var change in new Action<VideoMetadata>[]
        {
            m => m.Formats.Clear(), m => m.Formats.Add(m.Formats[0]), m => m.MetadataOnly = true,
            m => m.MediaType = "playlist", m => m.LiveStatus = "is_live", m => m.Availability = "private",
            m => m.Availability = "unavailable", m => m.ExtractorKey = "Other", m => m.AdditionalData.Clear(),
            m => m.OriginalUrl = "https://example.invalid/redirect", m => m.MediaUrl = "file:///test.mp4",
            m => m.Formats[0].Id = "other", m => m.Formats[0].Protocol = "m3u8_native",
            m => m.Formats[0].VideoCodec = "none", m => m.Formats[0].AudioCodec = "none",
            m => m.Formats[0].Height = 0, m => m.Formats[0].Extension = "bin",
            m => m.Formats[0].AdditionalData["url"] = JsonSerializer.SerializeToElement("https://else.invalid/test"),
            m => m.Formats[0].AdditionalData["video_ext"] = JsonSerializer.SerializeToElement("none"),
            m => m.Formats[0].AdditionalData["has_drm"] = JsonSerializer.SerializeToElement(true),
            m => m.AdditionalData["_has_drm"] = JsonSerializer.SerializeToElement(true)
        })
        {
            var altered = Source();
            change(altered);
            Assert.DoesNotContain(original, FormatSelector.GetAvailablePresets(altered, allowDirectOriginal: true));
            Assert.ThrowsAny<InvalidOperationException>(() => FormatSelector.Select(altered, original));
        }
    }

    [Fact]
    [Trait("Fixture", "Stage3N2Policy")]
    public void DirectSelectionResourcesCoverActiveLanguages()
    {
        var catalog = new LocalizationService("en");
        foreach (var language in catalog.AvailableLanguages)
            foreach (var key in new[] { "Quality.original", "Downloads.OriginalHint", "MediaOptions.OriginalConstraints", "MediaOptions.OriginalChanged" })
                Assert.True(catalog.GetResources(language).TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                    $"{language} {key}");
    }

    [PresetNativeTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3N2Service")]
    public async Task OriginalWithoutArchiveKeepsIdentityAcrossRetry(bool permissive)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var paths = await PresetProfileAsync("retry" + permissive, limit.Token);
        var key = Guid.NewGuid().ToString("N");
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            app.Settings.Current.AllowMetadataOnlyAnalysis = permissive;
            var url = $"{Origin}/{key}/slow.mp4";
            var metadata = await app.Metadata.AnalyzeLocalAsync(url, limit.Token);
            var job = DownloadPreparation.PrepareVideo(metadata, QualityPreset.Original, PreferredVideoContainer.Auto);
            var approved = job.SelectedFormats;
            app.Queue.Add(job);
            Assert.Single(Requests(key));
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            while (Requests(key).Length < 2) await Task.Delay(20, limit.Token);
            Assert.True(app.Processor.CancelActive(job.Id));
            while (app.Queue.Find(job.Id)?.Status != DownloadStatus.Cancelled) await Task.Delay(20, limit.Token);
            // Cancelled is visible before the final durable save releases queue admission.
            // Observe that boundary without issuing any extra Retry command.
            var selected = new HashSet<Guid> { job.Id };
            QueueBatchSkip RetryState() => Assert.Single(app.Queue.PreviewBatch(
                QueueBatchAction.Retry, job.Priority, selected).Entries).Skip;
            while (RetryState() == QueueBatchSkip.Active) await Task.Delay(20, limit.Token);
            Assert.Equal(QueueBatchSkip.None, RetryState());
            Assert.Empty(app.History.Snapshot());
            Assert.Null(app.Queue.Find(job.Id)!.FinalFile);
            Assert.True(app.Queue.Retry(job.Id));
            Assert.Equal(approved, app.Queue.Find(job.Id)!.SelectedFormats);
            await RunOriginalAsync(app, job.Id, DownloadStatus.Completed, limit.Token);
            var completed = Assert.Single(app.Queue.Snapshot());
            Assert.Equal(approved, completed.SelectedFormats);
            Assert.Equal(url, completed.SourceUrl);
            Assert.Equal(File.ReadAllBytes(Path.Combine(MediaRoot, "clip.mp4")), File.ReadAllBytes(completed.FinalFile!));
            Assert.Equal(completed.FinalFile, Assert.Single(app.History.Snapshot()).FinalPath);
            Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, limit.Token));
        }
        finally { await app.ShutdownAsync(); }
    }
}
