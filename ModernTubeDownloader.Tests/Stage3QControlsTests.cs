using System.Collections.Concurrent;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using static ModernTubeDownloader.Tests.Stage3QServers;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class SponsorReplayAttribute : TheoryAttribute
{
    public SponsorReplayAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE") is null) Skip = "Generate Stage 3Q pages and MP4 first.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    [SponsorReplay]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3QReal")]
    public async Task ServerChoiceSurvivesReopeningBothShells(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), modern ? "modern" : "classic");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(new() { [21] = Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE")!, "p021.mp4") }, requests, token);
        await using var api = new Stage3QServers();
        await api.StartAsync(token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        var cases = new[] { "RemoveA", "RemoveB", "MarkA", "MarkB", "Off" };
        using (var app = replay.Open(paths))
        {
            app.VODExecutor.SponsorApi = api.Api;
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                for (int i = 0; i < cases.Length; ++i) AddSponsorJob(app, modern, i, cases[i]);
                Assert.Empty(api.Calls);
                Assert.Empty(replay.Calls);
                Assert.Empty(requests);
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        using var resumed = replay.Open(paths);
        resumed.VODExecutor.SponsorApi = api.Api;
        try
        {
            var jobs = resumed.Queue.Snapshot().ToArray();
            Assert.Equal(5, jobs.Length);
            var expected = new[] { A, B, A, B };
            for (var i = 0; i < expected.Length; ++i)
            {
                var job = jobs[i];
                Assert.Equal(13, YtDlpJobOptions.Read(job, resumed.Settings.Current.LegacyArguments)!.SchemaVersion);
                Assert.Equal(SponsorGrant.Hash(expected[i]), job.LocalSponsor!.OriginHash);
                Assert.Equal(SponsorBlockMode.Off, job.SponsorBlockOptions.Mode);
            }
            Assert.Null(jobs[4].LocalSponsor);
            Assert.Empty(api.Calls);
            await Stage3OReplayTests.RunAsync(resumed, jobs.Select(j => j.Id).ToArray(), token);
            Assert.Equal(expected, api.Calls);
            var files = new Dictionary<string, string>();
            for (int i = 0; i < cases.Length; ++i)
            {
                var job = resumed.Queue.Find(jobs[i].Id)!;
                if (i < 4) Assert.Equal(i < 2 ? "SponsorServer.Removed" : "SponsorServer.Marked", job.StatusMessageKey);
                files.Add(cases[i], job.FinalFile!);
            }
            Assert.Equal(5, files.Values.Distinct().Count());
            Assert.Equal(5, resumed.History.Snapshot().Count);
            Assert.Equal(5, replay.Calls.Length);
            File.WriteAllText(Path.Combine(home, "published.json"), JsonSerializer.Serialize(files));
            File.WriteAllLines(Path.Combine(home, "service.txt"), api.Calls);
        }
        finally { await resumed.ShutdownAsync(); }
    }

    private static void AddSponsorJob(AppServices app, bool modern, int index, string scenario)
    {
        using var host = ModernFormsTestHost.Create();
        var view = OpenLocalDownloads(app, modern, host);
        var shell = Assert.Single(host.Windows, w => !w.IsClosed);
        view.ShowDuplicateReview = (form, _) => host.ShowDialog(form, shell, new TestViewport(640, 320)).DialogCompletion!;
        StartLocalAnalysis(host, view, modern, Url);
        WaitForTool(host, () => Find<Button>(view, "AddToQueueButton").Enabled);
        Click(host, view, "AdvancedOptionsButton");
        TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
        Pump(host, () => Dialog() is not null);
        var modal = Dialog()!;
        var form = Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot);
        var root = Root(form);
        Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "--sponsorblock-api");
        Click(host, root, "AdvancedOptionFind");
        var picker = Find<ComboBox>(root, "SponsorServer.Title");
        var mode = Find<ComboBox>(root, "AdvancedSponsorBlockMode");
        Ui(host, () => mode.SelectedIndex = index < 2 ? 3 : index < 4 ? 2 : 1);
        if (index < 2)
        {
            Ui(host, () => Find<TextBox>(root, "SponsorServer.Name").Text = scenario[^1].ToString());
            Ui(host, () => Find<TextBox>(root, "SponsorServer.Address").Text = index == 0 ? A : B);
            Click(host, root, "SponsorServer.Save");
            WaitForTool(host, () => picker.SelectedItem is SponsorServer);
        }
        else Ui(host, () => picker.SelectedIndex = index == 3 ? 2 : 1);
        if (index is 2 or 3)
            Ui(host, () => Find<TextBox>(root, "PostOptions.SponsorChapterName").Text = "Test %(category)s");
        if (index < 4)
        {
            Click(host, root, "AdvancedOptionsApply");
            Assert.False(modal.IsClosed);
            Ui(host, () => Find<CheckBox>(root, "SponsorServer.Consent").Checked = true);
            if (index < 2) Ui(host, () => Find<CheckBox>(root, "SponsorServer.Reencode").Checked = true);
        }
        Click(host, root, "AdvancedOptionsApply");
        if (!modal.IsClosed) Assert.Fail(scenario + " " + string.Join(" / ", root.Controls.OfType<Label>().Select(l => l.Text)));
        Pump(host, () => modal.IsClosed);
        Click(host, view, "AddToQueueButton");
        if (index != 0)
        {
            Button? Confirm() => host.Windows.Where(w => !w.IsClosed && w.FormRoot is MessageBoxForm).SelectMany(w => Descendants(Root(w.FormRoot!)))
                .OfType<Button>().FirstOrDefault(b => b.AccessibleAutomationId == "HistoryDuplicateReviewConfirm");
            Pump(host, () => Confirm() is not null);
            Ui(host, () => Confirm()!.PerformClick());
        }
        Pump(host, () => app.Queue.Snapshot().Count == index + 1);
    }
}
