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
            var options = FormatSelector.GetAvailablePresets(parsed).Select(p => p.Id).ToArray();
            var combo = Find<ComboBox>(view, "QualitySelector");
            var choices = combo.Items.Cast<LocalizedOption<QualityPreset>>().Select(o => o.Label).ToArray();
            var add = Find<Button>(view, "AddToQueueButton").Enabled;
            var traffic = File.ReadLines(Path.Combine(MediaRoot, "bytes.jsonl")).Where(line => line.Contains(key))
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
            Assert.Equal(direct ? 0 : 1, options.Length);
            Assert.Equal(options.Length, choices.Length);
            Assert.Equal(!direct, add);
            if (add)
            {
                Click(host, view, "AddToQueueButton");
                Pump(host, () => app.Queue.Snapshot().Count == 1);
            }
            Assert.Equal(direct ? 0 : 1, app.Queue.Snapshot().Count);
        }
        finally { await app.ShutdownAsync(); }
    }
}
