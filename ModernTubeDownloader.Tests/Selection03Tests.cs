using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(true, "en", 0)]
    [InlineData(false, "pl", 0)]
    [InlineData(false, "en", 1)]
    [InlineData(true, "pl", 1)]
    public async Task Selection03EditorAppliesAndRestoresPresetAndExplicitOff(bool modern, string language, int mode)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        services.Localization.SetLanguage(language);
        try
        {
            var initial = new YtDlpMediaIntent(Workflow: new(Selection: new(Match: "title=x", BreakMatch: "title=z",
                Lazy: true), Archive: new("MyArchive", DownloadArchiveMode.SkipExisting, true)));
            YtDlpMediaIntent edited;
            {
                using var host = ModernFormsTestHost.Create();
                using var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true);
                using var dialog = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current, null,
                    new(), new(), PreferredVideoContainer.Auto, initial);
                var modal = host.ShowDialog(dialog, host.Show(owner, 1100, 780), new TestViewport(690, 690));
                var root = Root(dialog);
                Ui(host, () => Find<ComboBox>(root, "DownloadOptionsLevel").SelectedIndex = mode);
                void Search(string alias, string key)
                {
                    Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = alias);
                    Click(host, root, "AdvancedOptionFind");
                    Assert.True(Find<Control>(root, key).Focused, alias);
                }
                void Type(string alias, string key, string value)
                {
                    Search(alias, key);
                    Ui(host, () => Find<TextBox>(root, key).Text = value);
                }
                Type("-I", "Selection.Items", "1-4");
                Type("--min-filesize", "Selection.MinimumBytes", "1.5KiB");
                Type("--max-filesize", "Selection.MaximumBytes", "2M");
                Type("--dateafter", "Selection.DateAfter", "today-1week");
                Type("--no-match-filters", "Selection.Match", "off");
                Type("--no-break-match-filters", "Selection.BreakRule", "off");
                Type("--skip-playlist-after-errors", "Selection.Errors", "3");
                Search("--no-ignore-errors", "Selection.FailFast");
                Ui(host, () => Find<ComboBox>(root, "Selection.FailFast").SelectedIndex = 2);
                Search("--no-lazy-playlist", "Selection.Lazy");
                Ui(host, () => Find<ComboBox>(root, "Selection.Lazy").SelectedIndex = 2);
                Search("--playlist-random", "SelectionRandom");
                Search("--no-break-on-existing", "ArchiveStop");
                Search("--no-download-archive", "Archive.Mode");
                Ui(host, () => Find<ComboBox>(root, "Archive.Mode").SelectedIndex = 0);
                Assert.False(Find<CheckBox>(root, "ArchiveStop").Checked);
                Click(host, root, "AdvancedOptionsApply");
                Pump(host, () => modal.IsClosed);
                edited = Assert.IsType<YtDlpMediaIntent>(dialog.Media);
                host.Dispatcher.ThrowUnhandledExceptions();
            }
            var preset = await services.DownloadPresets.SaveAsync(null, "Selection03", new(Media: initial));
            var resolved = DownloadPresetLibrary.Resolve(services.Settings.Current, preset, MediaTimeRange.Full,
                explicitMedia: edited, hasExplicitMedia: true);
            var rules = Assert.IsType<YtDlpSelectionIntent>(resolved.Media?.Workflow?.Selection);
            Assert.Equal(1536, rules.MinBytes);
            Assert.Equal(2097152, rules.MaxBytes);
            Assert.Equal("off", rules.Match);
            Assert.Equal("off", rules.BreakMatch);
            Assert.NotNull(rules.ReferenceDate);
            Assert.False(rules.AbortOnError);
            Assert.False(rules.Lazy);
            Assert.Equal(DownloadArchiveMode.Disabled, resolved.Media!.Workflow!.Archive!.Mode);
            var saved = await services.DownloadPresets.SaveAsync(null, "Selection03Edited", new(Media: edited));
            var read = Assert.Single(await new DownloadPresetLibrary(services.Paths).ReadAsync(), entry => entry.Id == saved.Id);
            Assert.Equal(edited, read.Options.Media);
            Assert.Equal("title=x", preset.Options.Media!.Workflow!.Selection!.Match);
        }
        finally { await services.ShutdownAsync(); }
    }
}

public sealed class Selection03Tests
{
    [Theory]
    [InlineData("9223372036854775807", long.MaxValue)]
    [InlineData("1.5KiB", 1536L)]
    [InlineData("2MiB", 2097152L)]
    [InlineData("2G", 2147483648L)]
    [InlineData("0.5TiB", 549755813888L)]
    public void Selection03SizeSyntaxOnlyAcceptsExactBytes(string text, long expected)
    {
        Assert.Equal(expected, YtDlpSelectionPolicy.ParseSize(text));
        foreach (var invalid in new[] { "0", "0.001K", "0.1B", "9223372036854775808", "9999999999999999999TiB", "1.5MB", "-1" })
            Assert.Equal("Selection.Invalid", Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.ParseSize(invalid)).Message);
        foreach (var invalid in new[] { "0", "2:4:0", "٥", "10-50001", "1,,2", new string('1', 513) })
            Assert.Equal("Selection.Invalid", Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(new(Items: invalid))).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Selection03RandomOrderLimitAndDuplicateGapSurviveRestartBetweenInputs(bool perInput)
    {
        var root = Directory.CreateTempSubdirectory("mtd-random-");
        try
        {
            var log = new NullAppLogger();
            var paths = AppPaths.Create(root.FullName);
            paths.EnsureCreated();
            DownloadQueueService Open() => new(new QueuePersistenceService(paths, log), log);
            var queue = Open();
            var policy = new YtDlpSelectionIntent(Items: "1-12,3", Randomize: true, MaxAccepted: 5, BreakPerInput: perInput);
            async Task<ApprovedPlaylistInput> Select(string name, YtDlpSelectionIntent intent, int size)
            {
                var rows = Rows(size).Select(entry => entry with { Id = name + entry.Id, SourceUrl = entry.SourceUrl + name }).ToArray();
                var view = new PlaylistSelection(new(name, name, null, "https://example.test/" + name, null, rows));
                view.Set(1, false);
                await view.PrepareScopeAsync(intent, default);
                var order = view.Preview(intent).Accepted;
                Assert.DoesNotContain(1, order);
                var jobs = view.CreateQueueItems(QualityPreset.All[0], scope: intent);
                Assert.Equal(order.Select(index => rows[index].Id), jobs.Select(job => job.VideoId));
                return new(view.Playlist, null, jobs, false);
            }
            var first = await Select("A", policy, 4);
            var operation = new ApprovedPlaylistInputs(first, policy);
            var second = await Select("B", operation.SecondPolicy, 12);
            var approved = operation.Bind(second);
            Assert.Equal(perInput ? 8 : 5, approved.Count);
            var duplicate = approved[1];
            var prior = new DownloadQueueItem { VideoId = duplicate.VideoId, SourceUrl = duplicate.SourceUrl,
                QualityPresetId = duplicate.QualityPresetId, PreferredVideoContainer = duplicate.PreferredVideoContainer };
            queue.Add(prior);
            Assert.Equal(new QueueBatchAddResult(approved.Count - 1, 1), queue.AddRangeSkippingDuplicates(approved));
            queue.Update(prior.Id, j => j.Status = DownloadStatus.Cancelled);
            foreach (var job in first.Jobs.Where(j => j != duplicate))
            {
                Assert.Equal(job.Id, queue.TryTakeNext()!.Id);
                queue.Update(job.Id, j => j.Status = DownloadStatus.Completed);
                queue.ReleaseAdmission(job.Id);
            }
            await queue.SaveAsync();
            queue = Open();
            await queue.LoadAsync();
            Assert.Null(queue.Find(duplicate.Id));
            foreach (var job in second.Jobs)
            {
                var next = queue.TryTakeNext()!;
                Assert.Equal(job.Id, next.Id);
                Assert.Equal(job.SelectionNumber, next.SelectionNumber);
                Assert.Equal(job.SelectionSequence, next.SelectionSequence);
                queue.Update(next.Id, j => j.Status = DownloadStatus.Completed);
                queue.ReleaseAdmission(next.Id);
            }
            Assert.Null(queue.TryTakeNext());
        }
        finally { root.Delete(true); }
    }

    private static PlaylistEntry[] Rows(int count) => Enumerable.Range(1, count).Select(i =>
        new PlaylistEntry(i.ToString(), $"Part {i}", $"https://example.test/{i}", i, 90, null, null, "public", null)
        { Bytes = 1536, UploadDate = "20240229", AgeLimit = 12 }).ToArray();

    [Theory]
    [InlineData("today-1year", 2025, 2, 28, false)]
    [InlineData("today-1month", 2024, 3, 31, true)]
    [InlineData("yesterday", 2024, 3, 1, true)]
    [InlineData("today-2weeks", 2024, 3, 14, true)]
    [InlineData("now", 2024, 2, 29, true)]
    public void Selection03DateFrozenAtApprovalAcrossMidnight(string expression, int y, int m, int d, bool expected)
    {
        var anchor = new DateOnly(y, m, d);
        var scope = YtDlpSelectionPolicy.Freeze(new(Date: expression), anchor)!;
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(new(Date: expression)));
        var read = System.Text.Json.JsonSerializer.Deserialize<YtDlpSelectionIntent>(System.Text.Json.JsonSerializer.Serialize(scope));
        Assert.Equal(scope, YtDlpSelectionPolicy.Freeze(read, anchor.AddDays(1)));
        Assert.Equal(expected, YtDlpSelectionPolicy.Evaluate(Rows(1), read!, false).Accepted.Count == 1);
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(new(DateAfter: "today", DateBefore: "yesterday"), anchor));
    }

    [Fact]
    public void Selection03InclusiveBoundsAgeEstimatesAndUnknown()
    {
        var rows = Rows(4);
        rows[1] = rows[1] with { AgeLimit = 13 };
        rows[2] = rows[2] with { AgeLimit = null };
        rows[3] = rows[3] with { Bytes = null, EstimatedBytes = 1536 };
        var policy = new YtDlpSelectionIntent(MinBytes: 1536, MaxBytes: 1536, AgeLimit: 12, DateBefore: "20240229", DateAfter: "20240229");
        var result = YtDlpSelectionPolicy.Evaluate(rows, policy, false);
        Assert.Equal(new[] { SelectionDisposition.Accepted, SelectionDisposition.Rejected, SelectionDisposition.Unknown, SelectionDisposition.Unknown }, result.Outcomes);
        var vod = System.Text.Json.JsonSerializer.Deserialize<VideoMetadata>("""{"filesize_approx":1536,"age_limit":12,"upload_date":"20240229"}""")!;
        Assert.Equal(SelectionDisposition.Unknown, YtDlpSelectionPolicy.EvaluateVideo(vod, policy));
        vod.FileSize = 1536;
        Assert.Equal(SelectionDisposition.Accepted, YtDlpSelectionPolicy.EvaluateVideo(vod, policy));
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(policy with { MaxBytes = 1535 }));
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(policy with { AgeLimit = 121 }));
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(policy with { Date = "20240229" }));
    }

    [Theory]
    [InlineData("title^=pa & title!$=2 & !channel & duration", SelectionDisposition.Accepted)]
    [InlineData("title!*=art", SelectionDisposition.Rejected)]
    [InlineData("title!*=- & title$=1 & title*=art", SelectionDisposition.Accepted)]
    [InlineData("channel=foo & duration<10 | title=x", SelectionDisposition.Rejected)]
    [InlineData("channel=foo & duration>10 | title=x", SelectionDisposition.Unknown)]
    [InlineData("channel=foo | title=Part 1", SelectionDisposition.Accepted)]
    [InlineData("channel", SelectionDisposition.Rejected)]
    [InlineData("channel?!=test", SelectionDisposition.Accepted)]
    public void Selection03ThreeValuedFiltersAndStopBoundary(string rule, SelectionDisposition outcome)
    {
        var rows = Rows(3);
        var skip = YtDlpSelectionPolicy.Evaluate(rows, new(Match: rule, BreakMatch: "off"), false);
        Assert.Equal(outcome, skip.Outcomes[0]);
        Assert.False(skip.StoppedByFilter);
        var stop = YtDlpSelectionPolicy.Evaluate(rows, new(Match: "off", BreakMatch: rule), false);
        if (outcome != SelectionDisposition.Accepted)
        {
            Assert.True(stop.StoppedByFilter);
            Assert.Equal(SelectionDisposition.Break, stop.Outcomes[2]);
        }
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(new(Match: "filesize*=1")));
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(new(Match: "!cookie")));
    }

    [Fact]
    public async Task Selection03ScopedChecksNeverExpandLazyReviewAndPreserveUnknownPolicy()
    {
        var rows = Rows(230);
        var view = new PlaylistSelection(new("a", "A", null, "https://example.test/a", null, rows), requireChecks: true, isSearch: false);
        var policy = new YtDlpSelectionIntent(Items: "198-220,201,1", Randomize: true, Lazy: true);
        await view.PrepareScopeAsync(policy, default);
        Assert.Equal(new[] { 0, 197, 198, 199 }, view.NextCheckBatch().Order());
        await view.CheckEntriesAsync(view.NextCheckBatch(), (row, _) => Task.FromResult(row.Id == "198"
            ? new PlaylistFormatCheck(PlaylistCheckState.MetadataOnly, KnownNoFormats: true) : new(PlaylistCheckState.Ready)), null, default);
        Assert.False(view.HasNextChecks);
        Assert.Equal(PlaylistCheckState.Unchecked, view.CheckAt(200).State);
        var order = view.Preview(policy).Accepted.ToArray();
        Assert.Equal(new[] { 0, 198, 199 }, order.Order());
        view.Set(198, false);
        view.Set(198, true);
        Assert.Equal(order, view.Preview(policy).Accepted);
        var jobs = view.CreateQueueItems(QualityPreset.All[0], scope: policy);
        Assert.Equal(order.Select(i => rows[i].Id), jobs.Select(job => job.VideoId));
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Evaluate(rows, new(Items: "-1", Lazy: false), true));
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Evaluate(rows, new(Items: "-1", Lazy: true), false));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task Selection03OnlyFinalFailuresConsumeTheBudgetAcrossRestart(bool abort, int threshold)
    {
        var root = Directory.CreateTempSubdirectory("mtd-budgets-");
        try
        {
            var log = new NullAppLogger();
            var paths = AppPaths.Create(root.FullName);
            paths.EnsureCreated();
            DownloadQueueService Open() => new(new QueuePersistenceService(paths, log), log);
            var queue = Open();
            var selection = new PlaylistSelection(new("b", "B", null, "https://example.test/b", null, Rows(6)));
            var jobs = selection.CreateQueueItems(QualityPreset.All[0], scope: new(StopAfterErrors: 2, AbortOnError: abort));
            foreach (var job in jobs) queue.Add(job);
            var outside = new DownloadQueueItem { VideoId = "outside", SourceUrl = "https://example.test/outside" };
            queue.Add(outside);
            void Status(int index, DownloadStatus status) => queue.Update(jobs[index].Id, item => item.Status = status);
            Status(0, DownloadStatus.Cancelled);
            Status(1, DownloadStatus.Waiting);
            Status(1, DownloadStatus.Queued);
            Status(4, DownloadStatus.Interrupted);
            for (var i = 1; i <= threshold; i++)
            {
                Assert.Equal(DownloadStatus.Queued, queue.Find(jobs[i].Id)!.Status);
                Status(i, DownloadStatus.Failed);
                Status(i, DownloadStatus.Failed);
            }
            await queue.SaveAsync();
            queue = Open();
            await queue.LoadAsync();
            Assert.Equal(DownloadStatus.Cancelled, queue.Find(jobs[3].Id)!.Status);
            Assert.Equal(DownloadStatus.Cancelled, queue.Find(jobs[4].Id)!.Status);
            Assert.Equal(DownloadStatus.Queued, queue.Find(outside.Id)!.Status);
        }
        finally { root.Delete(true); }
    }
}
