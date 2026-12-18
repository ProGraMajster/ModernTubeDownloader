using System.Collections.Concurrent;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [CommentReplayTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3OControls")]
    public async Task OrderAndReplyLimitsSurvivePresetEditsAndRestart(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "comments-controls-" + modern);
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(await GenerateAsync(home, token), requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        using (var app = replay.Open(paths))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                var first = AddCommentJob(app, modern, 0, Top);
                var preset = await app.DownloadPresets.SaveAsync(null, "Discussion", new(Media: first), token);
                var second = AddCommentJob(app, modern, 1, New);
                await app.DownloadPresets.SaveAsync(preset.Id, preset.Name, new(Media: second), token);
                var disabled = AddCommentJob(app, modern, 2, null);
                Assert.Null(disabled.Output!.CommentOptions);
                Assert.False(disabled.Output.Comments);
                Assert.True(disabled.Output.Metadata);
                Assert.Empty(replay.Calls);
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        using var resumed = replay.Open(paths);
        try
        {
            var jobs = resumed.Queue.Snapshot().OrderBy(x => x.VideoId).ToArray();
            Assert.Equal(3, jobs.Length);
            Assert.Equal(New, Assert.Single(await resumed.DownloadPresets.ReadAsync(token)).Options.Media!.Output!.CommentOptions);
            Assert.Equal(new YtDlpCommentOptions?[] { Top, New, null }, jobs.Select(job =>
                YtDlpJobOptions.Read(job, resumed.Settings.Current.LegacyArguments)!.Media!.Output!.CommentOptions));
            await Stage3OReplayTests.RunAsync(resumed, jobs.Select(job => job.Id).ToArray(), token);
            var results = jobs.Select(job => Path.ChangeExtension(resumed.Queue.Find(job.Id)!.FinalFile!, ".json")).ToArray();
            Stage3OReplay.VerifyFile(results[0], true);
            Stage3OReplay.VerifyFile(results[1], false);
            Assert.DoesNotContain("\"comments\"", File.ReadAllText(results[2]));
            Assert.Equal(3, resumed.History.Snapshot().Count);
            Assert.Equal(new[] { "comments 1 youtube:comment_sort=top;max_comments=25,25,25,2,2",
                "comments 2 youtube:comment_sort=new;max_comments=25,25,0,0,1" },
                replay.Calls.Where(line => line.StartsWith("comments")).Order());
            Assert.DoesNotContain("embedded0", File.ReadAllText(paths.QueueFile));
        }
        finally { await resumed.ShutdownAsync(); }
    }

    private static YtDlpMediaIntent AddCommentJob(AppServices app, bool modern, int index, YtDlpCommentOptions? choice)
    {
        using var host = ModernFormsTestHost.Create();
        var view = OpenLocalDownloads(app, modern, host);
        StartLocalAnalysis(host, view, modern, Stage3OReplay.Sources[index]);
        WaitForTool(host, () => Find<Button>(view, "AddToQueueButton").Enabled);
        Click(host, view, "AdvancedOptionsButton");
        TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
        Pump(host, () => Dialog() is not null);
        var modal = Dialog()!;
        var form = Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot);
        var root = Root(form);
        Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "--extractor-args");
        Click(host, root, "AdvancedOptionFind");
        var write = Find<ComboBox>(root, "Comments.Write");
        var sort = Find<ComboBox>(root, "CommentOptions.Order");
        var total = Find<TextBox>(root, "CommentOptions.Total");
        var replies = Find<ComboBox>(root, "CommentOptions.Replies");
        Assert.Equal((0, "100", 5), (sort.SelectedIndex, total.Text, replies.SelectedIndex));
        Ui(host, () => write.SelectedIndex = 1);
        Click(host, root, "CommentsEnableJson");
        Ui(host, () => total.Text = "101");
        Click(host, root, "AdvancedOptionsApply");
        Assert.False(modal.IsClosed);
        Ui(host, () => total.Text = "25");
        Ui(host, () => sort.SelectedIndex = (int)(choice ?? Top).Order);
        Ui(host, () => replies.SelectedIndex = (choice ?? Top).RepliesPerThread);
        Assert.Contains(Descendants(root).OfType<Label>(), label => label.Text.Contains(".json") &&
            label.Text.Contains(app.Localization.Get("CommentOptions.Summary", app.Localization[$"CommentOptions.{(choice ?? Top).Order}"],
                (choice ?? Top).RepliesPerThread, 25)));
        if (choice is null) Ui(host, () => write.SelectedIndex = 2);
        Click(host, root, "AdvancedOptionsApply");
        Pump(host, () => modal.IsClosed);
        Assert.Equal(choice, form.Media!.Output!.CommentOptions);
        Click(host, view, "AddToQueueButton");
        Pump(host, () => app.Queue.Snapshot().Count == index + 1);
        return form.Media;
    }

    [CommentReplayTheory]
    [InlineData(0)]
    [InlineData(1)]
    [Trait("Fixture", "Stage3OControls")]
    public async Task BatchReadsCommentsOnlyForTheApprovedRows(int firstSelected)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "comment-batch");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(await GenerateAsync(home, token), requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        using var app = replay.Open(paths);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            Assert.Equal(3, (await app.LocalSearch.SearchAsync("discussion", token)).Entries.Count);
            Assert.Equal(3, (await app.Metadata.AnalyzePlaylistAsync("https://www.youtube.com/playlist?list=PLcontrolled", token)).Entries.Count);
            var preset = await app.DownloadPresets.SaveAsync(null, "Comments", new(Media: Stage3OReplay.Plan(Top)), token);
            var list = Path.Combine(home, "batch.txt");
            await File.WriteAllLinesAsync(list, Stage3OReplay.Sources, token);
            var session = await app.Batch.ImportAsync(list, token: token);
            await app.Batch.SetNamedPresetAsync(session, preset, app.Batch.PreviewNamedPreset(session, preset), token);
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.Batch.RunAutomaticAsync(session));
            await app.Batch.StartAsync(session).WaitAsync(token);
            Assert.Empty(replay.Calls);
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.Batch.AddReadyAsync(session, token: token));
            var selected = session.Entries.Skip(firstSelected).Take(2).Select(e => e.Id).ToHashSet();
            Assert.Equal(2, await app.Batch.AddReadyAsync(session, selected, token));
            await app.DownloadPresets.SaveAsync(preset.Id, preset.Name, new(Media: Stage3OReplay.Plan(New)), token);
            await Stage3OReplayTests.RunAsync(app, selected.ToArray(), token);
            Assert.Equal(2, app.History.Snapshot().Count);
            Assert.Equal(2, replay.Calls.Count(line => line.StartsWith("comments")));
            var omitted = firstSelected == 0 ? 3 : 1;
            Assert.DoesNotContain(replay.Calls, line => line.StartsWith($"comments {omitted}") || line == $"media {omitted}");
            foreach (var job in app.Queue.Snapshot())
            {
                Assert.Contains(job.Id, selected);
                var file = Path.ChangeExtension(job.FinalFile!, ".json");
                Stage3OReplay.VerifyFile(file, true);
                var preview = await YtDlpExpertService.OpenVideoMetadataAsync(file, token);
                Assert.Null(preview.Fields.Comments);
            }
            Assert.Equal(2, replay.Calls.Count(line => line.StartsWith("comments")));
        }
        finally { await app.ShutdownAsync(); }
    }
}
