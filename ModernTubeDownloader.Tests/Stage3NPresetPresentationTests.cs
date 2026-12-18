using System.Diagnostics;
using System.Security.Cryptography;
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
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class PresetNativeTheoryAttribute : TheoryAttribute
{
    public PresetNativeTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3N_SERVER") is null) Skip = "Start Qualify-YtDlpPresets.py --serve.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    private static string MediaRoot => Environment.GetEnvironmentVariable("MTD_STAGE3N_SERVER")!;
    private static string Origin => File.ReadAllText(Path.Combine(MediaRoot, "origin.txt"));
    private static string[] Requests(string key, string log = "server.jsonl")
    {
        var path = Path.Combine(MediaRoot, log);
        if (!File.Exists(path)) return [];
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var records = new List<string>();
        while (reader.ReadLine() is { } line)
            if (line.EndsWith(']') && line.Contains(key, StringComparison.Ordinal)) records.Add(line);
        return records.ToArray();
    }

    private static bool PageSent(string key)
    {
        return Requests(key, "sent.jsonl").Length != 0;
    }

    private static async Task<AppPaths> PresetProfileAsync(string name, CancellationToken token)
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), name);
        var paths = await MakeProfileAsync(home, token);
        await AtomicJsonFile.WriteAsync(paths.ToolStateFile, new ToolManagerState { LastToolUpdateCheck = DateTimeOffset.UtcNow }, token);
        return paths;
    }

    [Fact]
    [Trait("Fixture", "Stage3N")]
    public void BuiltInPresetResourcesHaveEveryTranslation()
    {
        var catalog = new LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(k => k.StartsWith("Expert.Preset", StringComparison.Ordinal)).ToArray();
        Assert.Equal(9, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
            Assert.All(keys, key => Assert.True(catalog.GetResources(language).TryGetValue(key, out var value) &&
                !string.IsNullOrWhiteSpace(value), $"{language} {key}"));
    }

    [PresetNativeTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3NExpert")]
    public async Task ExpertComparesBothOrdersAndCancelsDuringExtraction(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var paths = await PresetProfileAsync("expert", limit.Token);
        using var services = AppServices.Create(paths, deferWorkStart: true);
        await services.Tools.Initialization.WaitAsync(limit.Token);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        services.Localization.SetLanguage(modern ? "pl" : "en");
        var key = Guid.NewGuid().ToString("N");
        var version = services.Tools.YtDlp.InstalledVersion!;
        Directory.CreateDirectory(services.Settings.Current.FinalOutputDirectory);
        try
        {
            using (var host = ModernFormsTestHost.Create())
            using (var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true))
            using (var form = new YtDlpExpertForm(services))
            {
                var shell = host.Show(owner, 1100, 810);
                host.ShowDialog(form, shell, new TestViewport(910, 790));
                var controls = Root(form);
                var arguments = Find<TextBox>(controls, "ExpertArguments");
                var preview = Find<TextBox>(controls, "ExpertPreview");
                var run = Find<Button>(controls, "ExpertRun");
                var runtime = Find<ComboBox>(controls, "ExpertRuntime");
                Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(version));
                Ui(host, () => Find<TextBox>(controls, "ExpertOptionSearch").Text = "mp4");
                Click(host, controls, "ExpertInsert");
                Assert.Contains(YtDlpBuiltInPresets.Mp4Sort, preview.Text);
                Assert.False(run.Enabled);
                foreach (var (first, last) in new[] { ("mp4", "mkv"), ("mkv", "mp4") })
                {
                    var prefix = key + first;
                    Ui(host, () => arguments.Text = $"-t {first} --preset-alias {last} --no-cache-dir -- {Origin}/{prefix}/mix.mpd");
                    Assert.Contains(services.Localization["Expert.PresetReplaced"], preview.Text);
                    Assert.Contains($"--remux-video {last}", preview.Text);
                    Assert.Contains(YtDlpBuiltInPresets.Mp4Sort, preview.Text);
                    Assert.Empty(Requests(prefix));
                    Assert.True(run.Enabled, preview.Text);
                    Click(host, controls, "ExpertRun");
                    WaitForTool(host, () => run.Enabled);
                    Assert.Equal("avc+aac", Find<TextBox>(controls, "ExpertStdout").Text.Trim());
                    Assert.Single(Requests(prefix));
                }
                var cancelKey = key + "cancel";
                Ui(host, () => arguments.Text = $"-t sleep -- {Origin}/{cancelKey}/timing.html");
                Click(host, controls, "ExpertRun");
                WaitForTool(host, () => PageSent(cancelKey));
                var elapsed = Stopwatch.StartNew();
                WaitForTool(host, () => elapsed.ElapsedMilliseconds >= 200);
                Assert.True(Find<Button>(controls, "ExpertCancel").Enabled);
                Click(host, controls, "ExpertCancel");
                WaitForTool(host, () => run.Enabled);
                Ui(host, form.Close);
                Assert.Single(Requests(cancelKey));
            }

            var expert = new YtDlpExpertService(paths, services.Tools);
            foreach (var (preset, file, expected) in new[] { ("mp3", "mix", "mpeg"), ("aac", "mix", "aac"),
                ("mkv", "mix", "vp9+fopus"), ("aac", "fallback", "fopus"), ("mp4 -S res", "mix", "vp9+aac") })
            {
                var source = $"{Origin}/{key}-{Guid.NewGuid():N}/{file}.mpd";
                var result = await expert.RunAsync($"-t {preset} -- {source}", version, null, limit.Token);
                Assert.True(result.Process.IsSuccess, result.Process.StandardErrorText);
                Assert.Equal(expected, result.Process.StandardOutputText.Trim());
                Assert.Empty(result.Files);
            }
            Assert.Single(Requests(key + "cancel"));
            var config = Path.Combine(paths.RootDirectory, "test.conf");
            await File.WriteAllTextAsync(config, "--alias --mtd-four '-t mp4'\n--mtd-four\n--no-cache-dir");
            var reviewed = await YtDlpExpertConfiguration.PrepareAsync(config, $"-t sleep -- {Origin}/{key}timed/timing.html", limit.Token, version);
            await Assert.ThrowsAsync<InvalidOperationException>(() => expert.RunAsync(reviewed,
                version.EndsWith("06", StringComparison.Ordinal) ? "2026.12.12" : "2026.12.06", null, limit.Token));
            Assert.Empty(Requests(key + "timed"));
            var timed = await expert.RunAsync(reviewed, version, null, limit.Token, enableCache: true);
            Assert.Equal("avc+aac", timed.Process.StandardOutputText.Trim());
            var times = Requests(key + "timed").Select(line => JsonDocument.Parse(line).RootElement[1].GetDouble()).ToArray();
            Assert.Equal(2, times.Length);
            Assert.True(times[1] - times[0] >= 0.75);
            var clock = new DeadlineTestClock();
            var bounded = new YtDlpExpertService(paths, services.Tools, clock: clock);
            var pending = bounded.RunAsync($"-t sleep -- {Origin}/{key}timeout/timing.html", version, null, limit.Token);
            while (!pending.IsCompleted && !PageSent(key + "timeout")) await Task.Delay(10, limit.Token);
            await Task.Delay(200, limit.Token);
            Assert.True(PageSent(key + "timeout"));
            clock.Advance(TimeSpan.FromSeconds(44));
            Assert.False(pending.IsCompleted);
            clock.Advance(TimeSpan.FromSeconds(1));
            await Assert.ThrowsAsync<TimeoutException>(() => pending);
            await Task.Delay(1000, limit.Token);
            Assert.Single(Requests(key + "timeout"));
            Assert.Empty(services.Queue.Snapshot());
            Assert.Empty(services.History.Snapshot());
            Assert.Empty(await services.Archives.SearchAsync("fixture", "", 20, limit.Token));
            Assert.Empty(Directory.GetFiles(services.Settings.Current.FinalOutputDirectory));
        }
        finally { await services.ShutdownAsync(); }
    }

    private static void WaitForTool(ModernFormsTestHost host, Func<bool> completed)
    {
        var elapsed = Stopwatch.StartNew();
        while (!completed() && elapsed.Elapsed < TimeSpan.FromSeconds(30)) { host.ProcessPendingWork(); Thread.Sleep(10); }
        Assert.True(completed());
    }

    [PresetNativeTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3NReview")]
    public async Task ChangedDraftAndConflictingAudioRefuseTheWholePresetBeforeCancel(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var paths = await PresetProfileAsync("review", limit.Token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        await app.Tools.Initialization.WaitAsync(limit.Token);
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        var key = Guid.NewGuid().ToString("N");
        var original = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b");
        try
        {
            using (var host = ModernFormsTestHost.Create())
            using (var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true))
            using (var form = new AdvancedDownloadOptionsForm(app.Localization, app.Settings.Current,
                new VideoMetadata { Id = "clip", WebpageUrl = $"{Origin}/{key}/clip.mp4" },
                new(), new(), PreferredVideoContainer.Auto, original, presetTools: app.Tools))
            {
                var shell = host.Show(owner, 1100, 810);
                var modal = host.ShowDialog(form, shell, new TestViewport(690, 690));
                var root = Root(form);
                void Search(string term)
                {
                    Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = term);
                    Click(host, root, "AdvancedOptionFind");
                }
                Search("--preset-alias");
                var picker = Find<ComboBox>(root, "BuiltInPreset");
                var review = Find<Button>(root, "BuiltInReview");
                var apply = Find<Button>(root, "BuiltInConfirm");
                var diff = Find<TextBox>(root, "BuiltInDiff");
                Ui(host, () => picker.SelectedIndex = YtDlpBuiltInPresets.Names.IndexOf("mkv"));
                Click(host, root, "BuiltInReview");
                Pump(host, () => review.Enabled);
                Assert.True(apply.Enabled, diff.Text);
                Search("--format");
                Ui(host, () => Find<TextBox>(root, "MediaOptions.Format").Text = "bv+ba");
                Search("--preset-alias");
                Click(host, root, "BuiltInConfirm");
                Pump(host, () => review.Enabled);
                Assert.False(apply.Enabled);
                Assert.Equal(app.Localization["Expert.PresetChanged"], diff.Text);
                Search("--merge-output-format");
                Assert.Equal(0, Find<ComboBox>(root, "MediaOptions.Merge").SelectedIndex);
                Assert.Equal(0, Find<ComboBox>(root, "MediaOptions.Remux").SelectedIndex);
                Ui(host, () => Find<ComboBox>(root, "MediaOptions.Merge").SelectedIndex = 1);
                Search("--preset-alias");
                Ui(host, () => picker.SelectedIndex = YtDlpBuiltInPresets.Names.IndexOf("mp3"));
                Click(host, root, "BuiltInReview");
                Pump(host, () => review.Enabled);
                Assert.False(apply.Enabled);
                Assert.Equal(app.Localization["MediaOptions.AudioConflict"], diff.Text);
                Click(host, root, "AdvancedOptionsCancel");
                Pump(host, () => modal.IsClosed);
                Assert.Equal(original, form.Media);
                Assert.Empty(Requests(key));
            }
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, limit.Token));
        }
        finally { await app.ShutdownAsync(); }
    }

    [PresetNativeTheory]
    [InlineData(true, "mkv", "clip.mp4", "mkv", "h264,aac")]
    [InlineData(false, "mkv", "clip.mp4", "mkv", "h264,aac")]
    [InlineData(true, "mp3", "mix.mpd", "mp3", "mp3")]
    [InlineData(false, "mp3", "mix.mpd", "mp3", "mp3")]
    [InlineData(true, "mp4", "mix.mpd", "mp4", "h264,aac")]
    [InlineData(false, "aac", "fallback.mpd", "m4a", "aac")]
    [InlineData(false, "sleep", "clip.mp4", "mp4", "h264,aac")]
    [Trait("Fixture", "Stage3NVod")]
    public async Task ReviewedSingleVideoUsesFrozenValuesAfterReopening(bool modern, string name, string file,
        string extension, string codecs)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(98));
        var token = limit.Token;
        var paths = await PresetProfileAsync(name, token);
        var key = Guid.NewGuid().ToString("N");
        var original = Path.Combine(MediaRoot, file);
        var originalHash = SHA256.HashData(File.ReadAllBytes(original));
        var url = $"{Origin}/{key}/{file}";
        var media = new YtDlpMediaIntent(name == "sleep" ? YtDlpFormatMode.Native : YtDlpFormatMode.Mtd,
            name == "sleep" ? "b" : null, Output: new("result.%(ext)s", Metadata: false),
            Workflow: new(Archive: new("fixture", DownloadArchiveMode.DownloadAgain)));
        Guid id;
        using (var services = AppServices.Create(paths, deferWorkStart: true))
        {
            await services.Tools.Initialization.WaitAsync(token);
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Localization.SetLanguage(modern ? "pl" : "en");
            await services.DownloadPresets.SaveAsync(null, name, new("480"));
            var metadata = new VideoMetadata { Id = Path.GetFileNameWithoutExtension(file), Title = "Clip", WebpageUrl = url };
            try
            {
                using var host = ModernFormsTestHost.Create();
                using var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true);
                var shell = host.Show(owner, 1100, 810);
                using var form = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current, metadata, new(), new(),
                    PreferredVideoContainer.Auto, media, services.Archives, allowWorkingAudio: true, presetTools: services.Tools);
                var modal = host.ShowDialog(form, shell, new TestViewport(690, 690));
                var controls = Root(form);
                Ui(host, () => Find<TextBox>(controls, "AdvancedOptionSearch").Text = "--preset-alias");
                Click(host, controls, "AdvancedOptionFind");
                var picker = Find<ComboBox>(controls, "BuiltInPreset");
                var review = Find<Button>(controls, "BuiltInReview");
                var apply = Find<Button>(controls, "BuiltInConfirm");
                var preview = Find<TextBox>(controls, "BuiltInDiff");
                Ui(host, () => picker.SelectedIndex = YtDlpBuiltInPresets.Names.IndexOf(name));
                Click(host, controls, "BuiltInReview");
                Pump(host, () => review.Enabled);
                Assert.True(apply.Enabled, preview.Text);
                Assert.Contains("→", preview.Text);
                Assert.Equal(media, form.Media);
                Assert.Empty(Requests(key));
                Ui(host, () => picker.SelectedIndex = (picker.SelectedIndex + 1) % picker.Items.Count);
                Assert.False(apply.Enabled);
                Ui(host, () => picker.SelectedIndex = YtDlpBuiltInPresets.Names.IndexOf(name));
                Click(host, controls, "BuiltInReview");
                Pump(host, () => review.Enabled);
                Click(host, controls, "BuiltInConfirm");
                Assert.False(apply.Enabled);
                Click(host, controls, "BuiltInConfirm");
                Pump(host, () => review.Enabled);
                Assert.False(apply.Enabled);
                Assert.StartsWith($"✓ {name}", preview.Text);
                Click(host, controls, "AdvancedOptionsApply");
                Pump(host, () => modal.IsClosed);
                media = Assert.IsType<YtDlpMediaIntent>(form.Media);
                Assert.Empty(services.Queue.Snapshot());
                Assert.Empty(services.History.Snapshot());
                var item = DownloadPreparation.PrepareVideo(metadata, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                    subtitles: form.Subtitles, sponsorBlock: form.SponsorBlock, media: media, hasExplicitMedia: true);
                Assert.Empty(Requests(key));
                services.Queue.Add(item);
                id = item.Id;
                Assert.DoesNotContain("preset-alias", item.YtDlpOptionSnapshot.ToString());
                using var edit = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current, metadata,
                    new(), new(), PreferredVideoContainer.Auto, media);
                var editModal = host.ShowDialog(edit, shell, new TestViewport(690, 690));
                Ui(host, () => Find<TextBox>(Root(edit), "AdvancedOptionSearch").Text = "--format");
                Click(host, Root(edit), "AdvancedOptionFind");
                Ui(host, () => Find<TextBox>(Root(edit), "MediaOptions.Format").Text = "123");
                Click(host, Root(edit), "AdvancedOptionsApply");
                Pump(host, () => editModal.IsClosed);
                Assert.Equal("123", edit.Media!.Format);
                Assert.Equal(media, YtDlpJobOptions.MediaForEditing(services.Queue.Find(id)!));
            }
            finally { await services.ShutdownAsync(); }
        }
        using (var reopened = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                var existing = Assert.Single(await reopened.DownloadPresets.ReadAsync());
                Assert.Equal(name, existing.Name);
                Assert.Equal("480", existing.Options.Quality);
                Assert.Null(existing.Options.Media);
                var restored = Assert.Single(reopened.Queue.Snapshot());
                Assert.Equal(media, YtDlpJobOptions.Read(restored, reopened.Settings.Current.LegacyArguments)!.Media);
                reopened.Queue.SetPaused(false);
                await reopened.StartWorkAsync();
                if (name == "sleep")
                {
                    // First request refreshes metadata. The next one probes the MP4 in the transfer process.
                    while (Requests(key).Length < 2) await Task.Delay(20, token);
                    await Task.Delay(1000, token);
                    reopened.Processor.CancelActive(id);
                    while (reopened.Queue.Find(id)?.Status != DownloadStatus.Cancelled) await Task.Delay(20, token);
                    await Task.Delay(TimeSpan.FromSeconds(21), token);
                    Assert.Equal(2, Requests(key).Length);
                    Assert.Empty(reopened.History.Snapshot());
                    Assert.Empty(await reopened.Archives.SearchAsync("fixture", "", 20, token));
                    Assert.Equal(media, YtDlpJobOptions.Read(reopened.Queue.Find(id)!, reopened.Settings.Current.LegacyArguments)!.Media);
                    Assert.True(reopened.Queue.Retry(id));
                }
                while (reopened.Queue.Find(id) is { } row && row.Status != DownloadStatus.Completed)
                {
                    Assert.True(row.Status is not (DownloadStatus.Cancelled or DownloadStatus.Failed),
                        $"{row.FailureMessageKey} {row.FailureTechnicalSummary}");
                    await Task.Delay(50, token);
                }
            }
            finally { await reopened.ShutdownAsync(); }
        }
        using var verified = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            Assert.Equal(DownloadStatus.Completed, Assert.Single(verified.Queue.Snapshot()).Status);
            var result = Assert.Single(verified.History.Snapshot()).FinalPath;
            Assert.Single(await verified.Archives.SearchAsync("fixture", "", 20, token));
            Assert.EndsWith("." + extension, result);
            Assert.Single(Directory.GetFiles(verified.Settings.Current.FinalOutputDirectory, "*." + extension));
            var probe = await Invoke("FFPROBE", ["-v", "error", "-show_entries", "stream=codec_name:format=format_name,duration", "-of", "json", result]);
            using var json = JsonDocument.Parse(probe);
            var info = json.RootElement;
            Assert.Equal(codecs, string.Join(",", info.GetProperty("streams").EnumerateArray().Select(s => s.GetProperty("codec_name").GetString())));
            var format = info.GetProperty("format");
            Assert.Contains(extension == "mkv" ? "matroska" : extension, format.GetProperty("format_name").GetString());
            Assert.InRange(double.Parse(format.GetProperty("duration").GetString()!, System.Globalization.CultureInfo.InvariantCulture), 0.95, 1.05);
            if (name == "mkv") Assert.Equal(await Payloads(original), await Payloads(result));
            Assert.Equal(originalHash, SHA256.HashData(File.ReadAllBytes(original)));
            // Each representation in these manifests has its own fixed path.
            var requested = Requests(key);
            var ids = requested.Select(line => Path.GetFileName(JsonDocument.Parse(line).RootElement[0].GetString()) switch
            {
                "mpeg.mp3" => "mpeg", "avc.mp4" => "avc", "aac.m4a" => "aac", "opus.webm" => "fopus",
                "clip.mp4" => "mp4", _ => null
            }).OfType<string>().Distinct().ToArray();
            var selected = string.Join("+", ids);
            Assert.Equal(name switch { "mp3" => "mpeg", "mp4" => "avc+aac", "aac" => "fopus", _ => "mp4" }, selected);
            if (name == "sleep")
            {
                var times = Requests(key).Select(line => JsonDocument.Parse(line).RootElement[1].GetDouble()).ToArray();
                Assert.True(times.Length >= 4);
                Assert.InRange(times[^1] - times[^2], 10, 21);
            }
            await File.WriteAllTextAsync(Path.Combine(paths.RootDirectory, "proof.json"), JsonSerializer.Serialize(new
                { name, media, info, selected, requested, sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(result))) }), token);
        }
        finally { await verified.ShutdownAsync(); }

        async Task<string[]> Payloads(string fileName) => (await Invoke("FFMPEG",
            ["-v", "error", "-i", fileName, "-map", "0", "-c", "copy", "-f", "streamhash", "-hash", "sha256", "-"]))
            .Split('\n').Where(line => line.Length > 0 && char.IsDigit(line[0])).ToArray();

        async Task<string> Invoke(string role, string[] arguments)
        {
            var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
                new(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + role)!, arguments), token);
            Assert.True(result.IsSuccess, result.StandardErrorText);
            return result.StandardOutputText;
        }
    }
}
