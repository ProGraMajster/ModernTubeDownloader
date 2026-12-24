using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernFormsNext.WindowKit.Platform.Storage.FileIO;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class BatchDashboardPresentationTests
{
    private sealed class UnexpectedMetadataFailure : IProcessRunner
    {
        internal Guid? RowOperation { get; private set; }

        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
        {
            RowOperation = ProcessLogContext.ParentOperationId;
            return Task.FromException<ProcessRunResult>(new InvalidOperationException("Injected metadata reader failure."));
        }
    }

    [Fact]
    public async Task BatchReportsExpectedToolFailuresAndCorrelatesUnexpectedMetadataErrors()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-batch-tool-diagnostics-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(root);
            var input = Enumerable.Range(1, 98).Select(index => $"https://example.test/video/{index}")
                .Concat(Enumerable.Range(1, 13).Select(index => $"https://example.test/source/auth/{index}"))
                .Concat(Enumerable.Range(1, 7).Select(index => $"https://example.test/source/unavailable/{index}"))
                .Concat(Enumerable.Repeat("https://example.test/video/1", 4));
            var session = await services.Batch.ImportTextAsync(string.Join('\n', input), workers: 1);
            await services.Batch.StartAsync(session);
            var malformed = await services.Batch.ImportTextAsync("https://example.test/source/invalid-metadata", workers: 1);
            await services.Batch.StartAsync(malformed);
            Assert.Equal(98, session.Snapshot().Count(row => row.Status == BatchEntryStatus.Ready));
            Assert.Equal(13, session.Snapshot().Count(row => row.Status == BatchEntryStatus.AuthRequired));
            Assert.Equal(7, session.Snapshot().Count(row => row.ErrorKey == "Error.Download.Unavailable"));
            Assert.Equal(4, session.Snapshot().Count(row => row.Status == BatchEntryStatus.Duplicate));
            var incomplete = Assert.Single(malformed.Snapshot());
            Assert.Equal(BatchEntryStatus.Failed, incomplete.Status);
            Assert.Equal("Analysis.Incomplete", incomplete.ErrorKey);
            Assert.NotNull(incomplete.FailureEvidence?.Correlation);

            // Malformed tool output is a known analysis failure. Exercise an unexpected fault
            // separately through the same local metadata, source-check and batch pipeline.
            var fault = new UnexpectedMetadataFailure();
            var runner = new YtDlpProcessRunner(new AsyncProcessRunner(services.Logger), services.Tools, services.Logger,
                services.Authentication) { Invocations = fault };
            var source = new SourceCheckService(new YtDlpMetadataService(runner, services.Settings, services.Logger), services.Logger);
            using (var batch = new BatchImportService(new BatchSessionStore(Path.Combine(root, "fault")),
                source.CheckLocalAsync, services.Queue, services.Settings, services.Logger))
            {
                var unexpected = await batch.ImportTextAsync("https://example.test/source/unexpected", workers: 1);
                await batch.StartAsync(unexpected);
                var failed = Assert.Single(unexpected.Snapshot());
                Assert.Equal(BatchEntryStatus.Failed, failed.Status);
                Assert.Equal("Batch.Error.Analysis", failed.ErrorKey);
                Assert.NotNull(fault.RowOperation);
                Assert.Equal(fault.RowOperation, failed.FailureEvidence?.Correlation);
            }
            await services.ShutdownAsync();
            var logDirectory = services.Paths.LogDirectory;
            services.Dispose();
            var records = DiagnosticLogFiles.List(logDirectory)
                .SelectMany(file => File.ReadLines(file.FullName))
                .Select(line => System.Text.Json.JsonSerializer.Deserialize<DiagnosticRecord>(line, DiagnosticRecord.Json)!)
                .Where(record => record is not null).ToArray();
            var summary = Assert.Single(records, item => item is
                { Module: DiagnosticModule.Batch, Stage: DiagnosticStage.Match, Outcome: DiagnosticOutcome.Completed, Counts.Total: 118 });
            Assert.Equal(98, summary.Counts?.Ready);
            Assert.Equal(13, summary.Counts?.AuthenticationRequired);
            Assert.Equal(7, summary.Counts?.Unavailable);
            Assert.Equal(4, summary.Counts?.Duplicates);
            Assert.Equal(0, summary.Counts?.ApplicationErrors);
            var errors = records.Where(item => item.Module == DiagnosticModule.Batch && item.Stage == DiagnosticStage.Match &&
                item.Outcome == DiagnosticOutcome.Failed && item.ParentOperationId == summary.OperationId).ToArray();
            Assert.Equal(20, errors.Length);
            Assert.All(errors, row => Assert.Contains(records, tool => tool.Module == DiagnosticModule.Tools &&
                tool.Outcome == DiagnosticOutcome.Failed && tool.ParentOperationId == row.OperationId && tool.Reason == row.Reason));
            var warning = Assert.Single(records, item => item is { Module: DiagnosticModule.Batch, Stage: DiagnosticStage.Match,
                Outcome: DiagnosticOutcome.Failed, LogLevel: DiagnosticLevel.Warn, ExceptionType: null } &&
                item.OperationId == incomplete.FailureEvidence?.Correlation);
            var error = Assert.Single(records, item => item is { Module: DiagnosticModule.Batch, Stage: DiagnosticStage.Match,
                Outcome: DiagnosticOutcome.Failed, LogLevel: DiagnosticLevel.Error, ExceptionType: not null });
            Assert.Equal(DiagnosticError.InvalidOperation, error.ExceptionType);
            Assert.Equal(fault.RowOperation, error.OperationId);
            var incompleteSummary = Assert.Single(records, item => item is
                { Module: DiagnosticModule.Batch, Stage: DiagnosticStage.Match, Outcome: DiagnosticOutcome.Completed,
                    Counts: { Total: 1, Errors: 1, ApplicationErrors: 0 } });
            var faultSummary = Assert.Single(records, item => item is
                { Module: DiagnosticModule.Batch, Stage: DiagnosticStage.Match, Outcome: DiagnosticOutcome.Completed,
                    Counts: { Total: 1, Errors: 1, ApplicationErrors: 1 } });
            Assert.NotNull(incompleteSummary.OperationId);
            Assert.NotNull(faultSummary.OperationId);
            Assert.Equal(incompleteSummary.OperationId, warning.ParentOperationId);
            Assert.Equal(faultSummary.OperationId, error.ParentOperationId);
            Assert.DoesNotContain(records, item => item is { Module: DiagnosticModule.Application, Stage: DiagnosticStage.None,
                Outcome: DiagnosticOutcome.Failed });
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrganizerMoveAllVerifiedReviewsAcrossPagesAndCancelLeavesFilesUntouched(bool modern)
    {
        var evidence = Environment.GetEnvironmentVariable("MTD_STAGE6A4_EVIDENCE");
        var dataRoot = string.IsNullOrEmpty(evidence) ? Path.GetTempPath() : Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
        var root = Path.Combine(dataRoot, "MTD-Organizer-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(Path.Combine(root, "profile"));
            services.Localization.SetLanguage("pl");
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Settings.Current.ThemeMode = modern ? AppThemeMode.Dark : AppThemeMode.Light;
            var source = Directory.CreateDirectory(Path.Combine(root, "Nagrania")).FullName;
            var session = new BatchImportSession { FileName = "Materiały archiwalne.txt", OutputDirectory = Path.Combine(root, "Biblioteka") };
            const int count = 100;
            const int present = 84;
            for (var index = 0; index < count; index++)
            {
                var name = $"Nagranie {index + 1:D3}";
                var url = "https://example.test/recording/" + index;
                session.Entries.Add(new() { Url = url });
                if (index >= present) continue;
                await File.WriteAllBytesAsync(Path.Combine(source, name + ".mp4"), [1, 2, 3]);
                await File.WriteAllTextAsync(Path.Combine(source, name + ".json"),
                    System.Text.Json.JsonSerializer.Serialize(new { id = "clip-" + index, webpage_url = url, title = name }));
            }
            ModernTubeDownloader.Organizer.MissingMediaReview? captureReview = null;
            if (!string.IsNullOrEmpty(evidence))
            {
                var capturePlan = await services.Organizer.BuildPlanAsync(
                    [new(session.FileName, session.OutputDirectory, Entries: session.Snapshot())], source, true, true);
                captureReview = await services.Organizer.ReviewMissingAsync(capturePlan, Guid.NewGuid(), default);
            }
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                AppTypography.SetScale(100);
                using var form = new OrganizerForm(services, session);
                Form? modal = null;
                form.RegisterDialog = dialog => { modal = dialog; return null; };
                var shown = host.Show(form, 1450, 1000);
                var surface = Assert.Single(form.Controls);
                Pump(() => Find<Button>(surface, "OrganizerPlan").Enabled);
                host.Dispatcher.Post(() =>
                {
                    Find<TextBox>(surface, "OrganizerSource").Text = source;
                    Find<Button>(surface, "OrganizerPlan").PerformClick();
                });
                Pump(() => Find<Button>(surface, "OrganizerMoveAllVerified").Enabled);
                Assert.StartsWith(services.Localization["Organizer.Phase.Planned"], Find<Label>(surface, "OrganizerStatus").Text);
                var rows = Find<ExperienceScrollPanel>(surface, "OrganizerRows");
                Assert.Equal(40, rows.Controls.Count);
                Assert.False(Find<Button>(surface, "OrganizerMove").Enabled);
                if (!string.IsNullOrEmpty(evidence))
                {
                    Directory.CreateDirectory(evidence);
                    using var frame = shown.CaptureRenderedSnapshot();
                    File.WriteAllBytes(Path.Combine(evidence, modern ? "organizer-modern.png" : "organizer-classic.png"), frame.EncodePng());
                    using var reviewForCapture = new OrganizerReviewForm(services, captureReview!);
                    var reviewWindow = host.ShowDialog(reviewForCapture, shown, new TestViewport(840, 640));
                    using var reviewFrame = reviewWindow.CaptureRenderedSnapshot();
                    File.WriteAllBytes(Path.Combine(evidence, modern ? "missing-modern.png" : "missing-classic.png"), reviewFrame.EncodePng());
                    reviewWindow.Close();
                    host.ProcessPendingWork();
                }
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerMoveAllVerified").PerformClick());
                Pump(() => modal is not null);
                var review = Find<TextBox>(Assert.Single(modal!.Controls), "OrganizerMoveReviewFacts");
                Assert.Contains(present.ToString(), review.Text);
                Assert.Contains((present * 2).ToString(), review.Text);
                Assert.Contains(session.OutputDirectory, review.Text);
                Assert.Contains((count - present).ToString(), review.Text);
                host.Dispatcher.Post(() => Find<Button>(Assert.Single(modal.Controls), "OrganizerCancelAction").PerformClick());
                host.ProcessPendingWork();
                Assert.Equal(present * 2, Directory.GetFiles(source).Length);
                Assert.False(Directory.Exists(session.OutputDirectory));
                Assert.Empty(services.Queue.Snapshot());
                modal = null;
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerMissingMedia").PerformClick());
                Pump(() => modal?.AccessibilityObject.AutomationId == "OrganizerConfirmMissing");
                var absence = Find<TextBox>(Assert.Single(modal!.Controls), "OrganizerMissingReviewFacts");
                Assert.Contains((count - present).ToString(), absence.Text);
                host.Dispatcher.Post(() => Find<Button>(Assert.Single(modal.Controls), "OrganizerConfirmMissingAction").PerformClick());
                Pump(() => modal is BatchImportForm);
                var batch = Assert.IsType<BatchImportForm>(modal);
                var prepared = Assert.IsType<BatchImportSession>(batch.CurrentSession);
                Assert.Equal(count - present, prepared.Snapshot().Count);
                Assert.All(prepared.Snapshot(), row => Assert.Equal(BatchEntryStatus.Pending, row.Status));
                Assert.Empty(services.Queue.Snapshot());
                host.Dispatcher.Post(batch.Close);
                host.ProcessPendingWork();

                void Pump(Func<bool> ready)
                {
                    var end = DateTime.UtcNow.AddSeconds(10);
                    while (!ready() && DateTime.UtcNow < end) { host.ProcessPendingWork(); Thread.Sleep(5); }
                    host.ProcessPendingWork();
                    Assert.True(ready());
                }
            }
            await services.ShutdownAsync();
        }
        finally
        {
            AppTypography.SetScale(100);
            AppearancePresentation.Current = new();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task OrganizerShowsSourceBeforeLongListNameAndKeepsInspectorOnVisibleResults()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-organizer-diagnostics-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(Path.Combine(root, "profile"));
            var source = Path.Combine(root, "recordings"); Directory.CreateDirectory(source);
            const string matchedUrl = "https://example.test/watch/matched";
            foreach (var name in new[] { "matched", "outside" })
            {
                await File.WriteAllBytesAsync(Path.Combine(source, name + ".mp4"), [1, 2, 3]);
                await File.WriteAllTextAsync(Path.Combine(source, name + ".json"),
                    System.Text.Json.JsonSerializer.Serialize(new { id = name, webpage_url = "https://example.test/watch/" + name }));
            }
            await File.WriteAllBytesAsync(Path.Combine(source, "unidentified.mp4"), [4, 5, 6]);
            var session = new BatchImportSession { FileName = new string('L', 180) + ".txt", OutputDirectory = Path.Combine(root, "organized") };
            for (var i = 0; i < 40; i++) session.Entries.Add(new() { Url = "https://example.test/missing/" + i });
            session.Entries.Add(new() { Url = matchedUrl });
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(100);
                var form = new OrganizerForm(services, session); host.Show(form, 1220, 900); host.ProcessPendingWork();
                var surface = Assert.Single(form.Controls);
                void Drain()
                {
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (Find<Button>(surface, "OrganizerCancel").Enabled && DateTime.UtcNow < deadline) { host.ProcessPendingWork(); Thread.Sleep(5); }
                    host.ProcessPendingWork(); Assert.False(Find<Button>(surface, "OrganizerCancel").Enabled);
                }
                Drain(); Find<TextBox>(surface, "OrganizerSource").Text = source;
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerPlan").PerformClick()); host.ProcessPendingWork(); Drain();
                var rows = Find<ExperienceScrollPanel>(surface, "OrganizerRows");
                Assert.Equal(40, rows.Controls.Count);
                var firstTitle = rows.Controls[0].Controls.OfType<Label>().First();
                Assert.Equal("https://example.test/missing/0", firstTitle.Text);
                Assert.Contains(session.FileName, firstTitle.AccessibleName);
                var scan = Find<Label>(surface, "OrganizerScanSummary");
                Assert.Equal(services.Localization.Get("Organizer.ScanSummary", 3, 2, 1, 1), scan.Text);
                Assert.True(scan.Visible); Assert.True(scan.Height > 0);
                var details = Find<TextBox>(surface, "OrganizerDetails");
                Assert.StartsWith(services.Localization["Organizer.Status.Missing"] + " · ", details.Text);
                Assert.Contains(firstTitle.Text, details.Text); Assert.DoesNotContain(matchedUrl, details.Text);
                Assert.True(details.Text.IndexOf(firstTitle.Text, StringComparison.Ordinal) < details.Text.IndexOf(session.FileName, StringComparison.Ordinal));
                Assert.Equal(0, details.SelectionStart); Assert.Equal(0, details.SelectionEnd);

                // Inspect a visible row, then refresh selection without losing it.
                host.Dispatcher.Post(() => rows.Controls[1].Controls.OfType<Button>().Single().PerformClick()); host.ProcessPendingWork();
                Assert.Contains("https://example.test/missing/1", details.Text);
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerSelectPage").PerformClick()); host.ProcessPendingWork();
                Assert.Contains("https://example.test/missing/1", details.Text);

                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerNext").PerformClick()); host.ProcessPendingWork();
                Assert.Single(rows.Controls); Assert.Equal("matched.mp4", rows.Controls[0].Controls.OfType<Label>().First().Text);
                Assert.StartsWith(services.Localization["Organizer.Status.Found"] + " · ", details.Text);
                Assert.Contains(matchedUrl, details.Text);
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerSelectPage").PerformClick()); host.ProcessPendingWork();
                var move = Find<Button>(surface, "OrganizerMove");
                Assert.True(move.Enabled);
                var destination = Find<TextBox>(surface, "OrganizerDestination");
                var status = Find<Label>(surface, "OrganizerStatus");
                host.Dispatcher.Post(() => destination.Text = "relative"); host.ProcessPendingWork();
                Assert.False(move.Enabled);
                host.Clock.Advance(TimeSpan.FromMilliseconds(350));
                WaitFor(() => status.Text.Contains(services.Localization["Organizer.Error.PathType"]));
                Assert.Single(rows.Controls);
                Assert.Contains(matchedUrl, details.Text);
                var nextDestination = Path.Combine(root, "new-target");
                host.Dispatcher.Post(() => destination.Text = nextDestination); host.ProcessPendingWork();
                host.Clock.Advance(TimeSpan.FromMilliseconds(350));
                WaitFor(() => move.Enabled);
                Assert.Single(rows.Controls);
                Assert.Contains(nextDestination, details.Text);
                Assert.False(Directory.Exists(nextDestination));
                var retained = rows.Controls[0].Controls.OfType<CheckBox>().Single();
                Assert.True(retained.Checked);
                host.Dispatcher.Post(() => retained.Checked = false); host.ProcessPendingWork();
                var filter = Find<ComboBox>(surface, "OrganizerFilter");
                host.Dispatcher.Post(() => filter.SelectedIndex = (int)ModernTubeDownloader.Organizer.OrganizerMatchStatus.Missing + 1); host.ProcessPendingWork();
                Assert.Equal(40, rows.Controls.Count); Assert.DoesNotContain(matchedUrl, details.Text);
                Assert.StartsWith(services.Localization["Organizer.Status.Missing"] + " · ", details.Text);
                host.Dispatcher.Post(() => filter.SelectedIndex = (int)ModernTubeDownloader.Organizer.OrganizerMatchStatus.Ambiguous + 1); host.ProcessPendingWork();
                Assert.Empty(rows.Controls); Assert.Equal("", details.Text); Assert.Equal(-1, Find<ComboBox>(surface, "OrganizerCandidates").SelectedIndex);
                Assert.False(Find<Button>(surface, "OrganizerMove").Enabled);
                Assert.False(Directory.Exists(session.OutputDirectory)); Assert.Empty(services.Queue.Snapshot());

                void WaitFor(Func<bool> ready)
                {
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (!ready() && DateTime.UtcNow < deadline) { host.ProcessPendingWork(); Thread.Sleep(5); }
                    Assert.True(ready(), status.Text);
                }
            }
            await services.ShutdownAsync();
        }
        finally { AppTypography.SetScale(100); AppearancePresentation.Current = new(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(100, 1220, 900)]
    [InlineData(150, 960, 900)]
    [InlineData(200, 960, 1000)]
    public async Task OrganizerTenThousandEntriesKeepFortyRowsAndBoundedActions(int scale, int width, int height)
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-organizer-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(Path.Combine(root, "profile"));
            var source = Path.Combine(root, "recordings"); Directory.CreateDirectory(source);
            var session = new BatchImportSession { FileName = "Synthetic 10k URLs", OutputDirectory = Path.Combine(root, "organized") };
            for (var i = 0; i < 10000; i++) session.Entries.Add(new() { Url = "https://example.test/" + i });
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(scale);
                var form = new OrganizerForm(services, session); host.Show(form, width, height); host.ProcessPendingWork();
                var surface = Assert.Single(form.Controls);
                void Drain()
                {
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (Find<Button>(surface, "OrganizerCancel").Enabled && DateTime.UtcNow < deadline) { host.ProcessPendingWork(); Thread.Sleep(5); }
                    host.ProcessPendingWork(); Assert.False(Find<Button>(surface, "OrganizerCancel").Enabled);
                }
                Drain(); Find<TextBox>(surface, "OrganizerSource").Text = source;
                // Async handlers must enter through the test host dispatcher, which owns
                // the same UI synchronization context as a native input event.
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerPlan").PerformClick()); host.ProcessPendingWork(); Drain();
                var rows = Find<ExperienceScrollPanel>(surface, "OrganizerRows"); Assert.Equal(40, rows.Controls.Count);
                Assert.False(Find<Button>(surface, "OrganizerMove").Enabled); Assert.Empty(services.Queue.Snapshot());
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerNext").PerformClick()); host.ProcessPendingWork(); Assert.Equal(40, rows.Controls.Count);
                foreach (var row in rows.Controls)
                    Assert.All(row.Controls, child => Assert.True(child.Left >= 0 && child.Top >= 0 && child.Right <= row.Width && child.Bottom <= row.Height));
                var footer = Find<Button>(surface, "OrganizerClose").Parent!;
                Assert.All(footer.Controls, child => Assert.True(child.Left >= 0 && child.Top >= 0 && child.Right <= footer.Width && child.Bottom <= footer.Height));
                Assert.Equal(10000, session.Snapshot().Count); Assert.False(Directory.Exists(session.OutputDirectory));
            }
            await services.ShutdownAsync();
        }
        finally { AppTypography.SetScale(100); AppearancePresentation.Current = new(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task OrganizerKeepsListEditableWhenSuggestionFailsAndShowsFieldSpecificErrors()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-organizer-path-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(Path.Combine(root, "profile"));
            var media = Directory.CreateDirectory(Path.Combine(root, "Pobrane Cafe\u0301")).FullName;
            services.Settings.Current.FinalOutputDirectory = media;
            await File.WriteAllTextAsync(Path.Combine(media, "Playlist"), "keep");
            var session = new BatchImportSession { FileName = "Playlist.txt" };
            session.Entries.Add(new() { Url = "https://example.test/missing" });

            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                services.Localization.SetLanguage("pl");
                using var form = new OrganizerForm(services, session);
                host.Show(form, 1220, 900);
                var surface = Assert.Single(form.Controls);
                var status = Find<Label>(surface, "OrganizerStatus");
                var source = Find<TextBox>(surface, "OrganizerSource");
                var destination = Find<TextBox>(surface, "OrganizerDestination");

                void AwaitRun()
                {
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    do { host.ProcessPendingWork(); Thread.Sleep(5); }
                    while (Find<Button>(surface, "OrganizerCancel").Enabled && DateTime.UtcNow < deadline);
                    Assert.False(Find<Button>(surface, "OrganizerCancel").Enabled);
                }

                void Analyze()
                {
                    host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerPlan").PerformClick());
                    AwaitRun();
                }

                AwaitRun();
                Assert.Contains(services.Localization["Organizer.Error.ListFolder"], status.Text);
                Assert.Contains(services.Localization["Organizer.Error.NotDirectory"], status.Text);
                Assert.Equal(media, source.Text);
                Assert.Equal("", destination.Text);

                destination.Text = Path.Combine(root, "Wynik");
                source.Text = Path.Combine(root, "brak");
                Analyze();
                Assert.StartsWith(services.Localization["Organizer.Source"], status.Text);
                Assert.Contains(services.Localization["Organizer.Error.FolderMissing"], status.Text);

                source.Text = media;
                destination.Text = "relative";
                Analyze();
                Assert.StartsWith(services.Localization["Organizer.Destination"], status.Text);
                Assert.Contains(session.FileName, status.Text);
                Assert.Contains(services.Localization["Organizer.Error.PathType"], status.Text);

                var final = Path.Combine(root, "Wynik (Zażółć)");
                destination.Text = final.Replace('\\', '/') + "/";
                Analyze();
                Assert.Single(Find<ExperienceScrollPanel>(surface, "OrganizerRows").Controls);
                Assert.StartsWith(services.Localization["Organizer.Phase.Planned"], status.Text);
                Assert.Contains(final, Find<TextBox>(surface, "OrganizerDetails").Text);
                Assert.False(Directory.Exists(final));
                Assert.Equal("keep", File.ReadAllText(Path.Combine(media, "Playlist")));

                using var sourceSelection = new BclStorageFolder(new DirectoryInfo(media));
                var pickedDirectory = Directory.CreateDirectory(Path.Combine(root, "Wybrane Gdańsk Cafe\u0301"));
                using var destinationSelection = new BclStorageFolder(pickedDirectory);
                source.Text = "";
                host.Services.Storage.Folders = [sourceSelection];
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerBrowseSource").PerformClick());
                host.ProcessPendingWork();
                Assert.Equal(media, source.Text);

                host.Services.Storage.Folders = [destinationSelection];
                host.Dispatcher.Post(() => Find<Button>(surface, "OrganizerBrowseDestination").PerformClick());
                host.ProcessPendingWork();
                Assert.Equal(pickedDirectory.FullName, destination.Text);
                Analyze();
                Assert.Single(Find<ExperienceScrollPanel>(surface, "OrganizerRows").Controls);
                Assert.Contains(pickedDirectory.FullName, Find<TextBox>(surface, "OrganizerDetails").Text);
            }
            await services.ShutdownAsync();
        }
        finally
        {
            AppTypography.SetScale(100);
            AppearancePresentation.Current = new();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
