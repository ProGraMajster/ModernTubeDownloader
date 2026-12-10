using System.IO.Compression;
using System.Diagnostics;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, AppThemeMode.Light)]
    [InlineData(false, AppThemeMode.Dark)]
    [InlineData(true, AppThemeMode.Light)]
    [InlineData(true, AppThemeMode.Dark)]
    public async Task DiagnosticsCenterQualifiesBothShellsAndAllSections(bool modern, AppThemeMode theme)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(theme);
        services.Localization.SetLanguage("pl");
        var operation = Guid.NewGuid();
        var updater = Guid.NewGuid();
        var logger = Assert.IsType<FileAppLogger>(services.Logger);
        var before = logger.Status.Written;
        var evidenceDirectory = Environment.GetEnvironmentVariable("MTD_STAGE5_EVIDENCE");
        if (!string.IsNullOrEmpty(evidenceDirectory))
        {
            logger.SetDetail(advanced: true, trace: true);
            logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Controls, DiagnosticOutcome.Progress, DiagnosticLevel.Trace));
            logger.Event(new(DiagnosticModule.History, DiagnosticStage.Load, DiagnosticOutcome.Completed, DiagnosticLevel.Debug));
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Failed, DiagnosticLevel.Error));
            logger.Event(new(DiagnosticModule.Storage, DiagnosticStage.Commit, DiagnosticOutcome.Failed, DiagnosticLevel.Fatal));
        }
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Plan, DiagnosticOutcome.Started, OperationId: operation));
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Scan, DiagnosticOutcome.Started, OperationId: operation));
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Scan, DiagnosticOutcome.Progress, OperationId: operation, Counts: new(Files: 1234)));
        await Task.Delay(40);
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Scan, DiagnosticOutcome.Completed, OperationId: operation, DurationMs: 40));
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Plan, DiagnosticOutcome.Completed, OperationId: operation, DurationMs: 125));
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Recover, DiagnosticOutcome.Failed, DiagnosticLevel.Warn, Counts: new(Code: 1)));
        logger.Event(new(DiagnosticModule.Updater, DiagnosticStage.Installation, DiagnosticOutcome.Completed, OperationId: updater) { TargetVersion = "1.4.0-dev.1" });
        using (var host = ModernFormsTestHost.Create())
        {
            services.Settings.Current.ThemeMode = theme;
            services.Appearance.Profile.Global.Theme = (AppearanceTheme)(int)theme;
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Appearance.Initialize();
            using var owner = new Form();
            using var settings = new SettingsView(services) { Dock = DockStyle.Fill };
            AppTypography.SetDashboardPresentation(settings, modern);
            settings.SetDashboard(modern);
            owner.Controls.Add(settings);
            var start = host.Show(owner, 1280, 980);
            Ui(host, () => settings.ShowCategory("Diagnostics"));
            Assert.True(Find<Button>(settings, "DiagnosticsCenter").Enabled);
            Assert.False(Find<CheckBox>(settings, "DiagnosticsMonitorResponsiveness").Checked);
            Pump(host, () => logger.Status.Written >= before + 7);
            using var center = new DiagnosticsCenterForm(services);
            var modal = host.ShowDialog(center, start, new TestViewport(1120, 890));
            var control = center.Controls.OfType<Panel>().Single();
            Pump(host, () => services.Diagnostics.Performance.Latest?.Counters.CpuPercent is not null);
            if (!string.IsNullOrEmpty(evidenceDirectory))
                Pump(host, () => services.Diagnostics.Performance.Read(TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow).Count >= 5);
            host.Clock.Advance(TimeSpan.FromSeconds(2));
            Assert.Contains("MiB", Find<Label>(control, "DiagnosticsCenterMetricPrivate").Text);
            Save("Overview");
            foreach (var section in new[] { "Performance", "Logs", "Operations", "Errors", "Environment", "Updates", "Export", "Support" })
            {
                Click(host, control, "DiagnosticsCenterTab" + section);
                if (section == "Logs")
                {
                    var table = Find<DataGridView>(control, "DiagnosticsCenterResults");
                    Pump(host, () => table.Rows.Count > 0);
                    Assert.Equal(5, table.Columns.Count);
                    Ui(host, () => table.SelectedRowIndex = 0);
                    Assert.True(Find<Button>(control, "DiagnosticsCenterCopyEvent").Enabled);
                }
                if (section == "Support")
                {
                    var state = Find<Label>(control, "DiagnosticsSupportState");
                    Assert.Equal("Tryb wsparcia jest wyłączony", state.Text);
                    Click(host, control, "DiagnosticsCenterSupportStart");
                    Assert.True(services.Diagnostics.SupportActive);
                    Assert.Equal("Tryb wsparcia jest aktywny", state.Text);
                    Click(host, control, "DiagnosticsCenterSupportReproductionStarted");
                    Click(host, control, "DiagnosticsCenterSupportStop");
                    Assert.False(services.Diagnostics.SupportActive);
                }
                if (section is "Operations" or "Errors" or "Environment" or "Updates")
                {
                    var list = Find<ListBox>(control, "DiagnosticsCenterResults");
                    Pump(host, () => list.Items.Count > 0);
                    if (section is "Operations" or "Updates")
                    {
                        Ui(host, () => list.SelectedIndex = section == "Operations"
                            ? Enumerable.Range(0, list.Items.Count).First(index => list.Items[index].ToString()!.Contains("Organizer", StringComparison.Ordinal))
                            : 0);
                        var details = Find<TextBox>(control, "DiagnosticsCenterDetails");
                        if (section == "Operations")
                        {
                            Pump(host, () => details.Text.Contains("Organizer.Scan.Progress", StringComparison.Ordinal));
                            Assert.Contains(operation.ToString("D"), details.Text);
                        }
                    }
                }
                if (section == "Performance") host.Clock.Advance(TimeSpan.FromSeconds(1));
                Save(section);
            }
            Ui(host, center.Close);
            Pump(host, () => modal.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();

            void Save(string page)
            {
                var directory = Environment.GetEnvironmentVariable("MTD_STAGE5_EVIDENCE");
                if (string.IsNullOrWhiteSpace(directory)) return;
                Directory.CreateDirectory(directory);
                using var snapshot = modal.CaptureRenderedSnapshot();
                File.WriteAllBytes(Path.Combine(directory, $"diagnostics-{(modern ? "modern" : "classic")}-{theme}-{page}.png"), snapshot.EncodePng());
            }
        }
        await services.ShutdownAsync();
    }

    [Theory]
    [InlineData(1, 80)]
    [InlineData(1, 100)]
    [InlineData(1.25, 100)]
    [InlineData(1.5, 150)]
    [InlineData(2.25, 200)]
    public async Task DiagnosticsCenterScalesAndAllowsKeyboardNavigation(double dpi, int textScale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Initialize();
            AppTypography.SetScale(textScale);
            using var owner = new Form();
            var viewport = new TestViewport(1120, 890, dpi);
            var parent = host.Show(owner, viewport);
            using var form = new DiagnosticsCenterForm(services);
            var window = host.ShowDialog(form, parent, viewport);
            var surface = form.Controls.OfType<Panel>().Single();
            var title = surface.Controls.OfType<Label>().Single(value => value.Text == services.Localization["Diagnostics.Center.Overview"]);
            var tabs = surface.Controls.OfType<FlowLayoutPanel>().Single();
            Assert.True(title.Bottom <= tabs.Top);
            var events = Find<Button>(surface, "DiagnosticsCenterTabLogs");
            Assert.True(window.Input.Focus(events));
            window.Input.PressKey(Keys.Space);
            host.ProcessPendingWork();
            Assert.Equal(services.Localization["Diagnostics.Center.Logs"], title.Text);
            Ui(host, form.Close);
            Pump(host, () => window.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        await services.ShutdownAsync();
    }

    [Fact]
    public async Task DiagnosticsCenterMeasuresOverheadAcrossSectionsAndRealTrace()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        using var process = Process.GetCurrentProcess();
        await using var organizerFixture = new OrganizerTests.Fixture();
        using var organizer = new ModernTubeDownloader.Organizer.DownloadOrganizerService(organizerFixture.Paths,
            organizerFixture.History, organizerFixture.Queue, organizerFixture.Settings, services.Logger);
        var source = organizerFixture.Source;
        var destination = organizerFixture.Destination;
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(destination);
        for (var i = 0; i < 750; i++)
            await File.WriteAllBytesAsync(Path.Combine(source, $"synthetic-{i:D4}.mp4"), [0, 1, 2, 3]);
        var records = new List<object>();
        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Initialize();
            services.Diagnostics.AttachDispatcher(watchWindows: false);
            services.Settings.Current.Diagnostics.MonitorResponsiveness = true;
            using var owner = new Form();
            var window = host.Show(owner, 1120, 890);
            Measure("closed", null);
            using var center = new DiagnosticsCenterForm(services);
            var modal = host.ShowDialog(center, window, new TestViewport(1120, 890));
            var view = center.Controls.OfType<Panel>().Single();
            Measure("overview", view);
            Click(host, view, "DiagnosticsCenterTabPerformance");
            Measure("performance", view);
            Click(host, view, "DiagnosticsCenterTabLogs");
            Ui(host, () => Find<CheckBox>(view, "DiagnosticsCenterFollow").Checked = true);
            Measure("logs", view);

            foreach (var (name, enabled, trace) in new[] { ("debug", true, false), ("trace", true, true) })
            {
                services.Settings.Current.Diagnostics.Advanced = enabled;
                services.Settings.Current.Diagnostics.IncludeTrace = trace;
                var save = services.Settings.SaveAsync();
                Pump(host, () => save.IsCompleted);
                await save;
                Assert.True(services.Logger.IsEnabled(trace ? DiagnosticLevel.Trace : DiagnosticLevel.Debug));
                var action = organizer.BuildPlanAsync(
                    [new("synthetic-list", destination, Entries: [new() { Url = "https://example.test/trace-operation" }])],
                    source, recursive: true, requireJson: false);
                Measure(name, view);
                Pump(host, () => action.IsCompleted);
                Assert.NotNull(await action);
            }

            Ui(host, center.Close);
            Pump(host, () => modal.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();

            void Measure(string name, Control? root)
            {
                process.Refresh();
                var workSetStart = process.WorkingSet64;
                var privateStart = process.PrivateMemorySize64;
                var heapStart = GC.GetTotalMemory(false);
                var cpu = process.TotalProcessorTime;
                var allocation = GC.GetTotalAllocatedBytes();
                var duration = Stopwatch.StartNew();
                var previous = TimeSpan.Zero;
                while (duration.Elapsed < TimeSpan.FromMilliseconds(1400))
                {
                    var elapsed = duration.Elapsed;
                    host.Clock.Advance(elapsed - previous);
                    previous = elapsed;
                    host.ProcessPendingWork();
                    Thread.Sleep(12);
                }
                duration.Stop();
                process.Refresh();
                records.Add(new
                {
                    name, wallMs = duration.Elapsed.TotalMilliseconds, cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds,
                    workingSetBefore = workSetStart, workingSetAfter = process.WorkingSet64,
                    privateBytesBefore = privateStart, privateBytesAfter = process.PrivateMemorySize64,
                    managedBefore = heapStart, managedAfter = GC.GetTotalMemory(false),
                    allocated = GC.GetTotalAllocatedBytes() - allocation,
                    controls = root is null ? 0 : Count(root), dispatcherMs = services.Diagnostics.ResponsivenessDelay
                });
            }
        }

        var traces = await services.Diagnostics.Reader.PageAsync(new(Level: DiagnosticLevel.Trace, Module: DiagnosticModule.Organizer),
            0, 40, default);
        Assert.NotEmpty(traces.Events);
        var directory = Environment.GetEnvironmentVariable("MTD_STAGE5_EVIDENCE");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "overhead.json"),
                JsonSerializer.Serialize(new { records, traceEvents = traces.Events.Count }, new JsonSerializerOptions { WriteIndented = true }));
        }
        await services.ShutdownAsync();

        static int Count(Control root) => 1 + root.Controls.Cast<Control>().Sum(Count);
    }

    [Fact]
    public async Task DiagnosticsCenterFollowRefreshesAfterReturningFromAnOlderPage()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var session = Guid.NewGuid();
        var path = Path.Combine(services.Paths.LogDirectory, $"MTD-events-v1-{DateTime.UtcNow:yyyyMMdd}-{session:N}-000001.log");
        var original = DiagnosticRecord.Create(new(DiagnosticModule.Organizer, DiagnosticStage.Scan, DiagnosticOutcome.Progress),
            session, "1.4.0-dev.1");
        await File.WriteAllLinesAsync(path, Enumerable.Repeat(JsonSerializer.Serialize(original, DiagnosticRecord.Json), 50));

        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Initialize();
            using var owner = new Form();
            var parent = host.Show(owner, 1120, 900);
            using var form = new DiagnosticsCenterForm(services);
            var window = host.ShowDialog(form, parent, new TestViewport(1120, 900));
            var surface = form.Controls.OfType<Panel>().Single();
            Click(host, surface, "DiagnosticsCenterTabLogs");
            var results = Find<DataGridView>(surface, "DiagnosticsCenterResults");
            var search = Find<TextBox>(surface, "DiagnosticsCenterFilterSearch");
            Ui(host, () => search.Text = "Organizer");
            var next = Find<Button>(surface, "DiagnosticsCenterNext");
            var previous = Find<Button>(surface, "DiagnosticsCenterPrevious");
            var status = Find<Label>(surface, "DiagnosticsCenterStatus");
            var working = services.Localization["Diagnostics.Working"];
            Pump(host, () => results.Rows.Count == 40 && next.Enabled && status.Text != working);
            Ui(host, () => Find<CheckBox>(surface, "DiagnosticsCenterFollow").Checked = true);
            Pump(host, () => status.Text != working);
            Click(host, surface, "DiagnosticsCenterNext");
            Pump(host, () => previous.Enabled && results.Rows.Count == 10);

            var added = DiagnosticRecord.Create(new(DiagnosticModule.Organizer, DiagnosticStage.Scan, DiagnosticOutcome.Completed),
                session, "1.4.0-dev.1");
            File.AppendAllLines(path, [JsonSerializer.Serialize(added, DiagnosticRecord.Json)]);
            Click(host, surface, "DiagnosticsCenterPrevious");
            Pump(host, () => !previous.Enabled && results.Rows.Count == 40);
            Assert.False(HasNewEvent());
            for (var tick = 0; tick < 4; tick++)
            {
                host.Clock.Advance(TimeSpan.FromSeconds(1));
                host.ProcessPendingWork();
            }
            Pump(host, HasNewEvent);
            Ui(host, form.Close);
            Pump(host, () => window.IsClosed);

            bool HasNewEvent() => results.Rows.Any(item => item.Cells[3].Value == "Organizer.Scan.Completed");
        }
        await services.ShutdownAsync();
    }

    [Fact]
    public async Task DiagnosticsCenterExportsTheSelectedOperationWithSafeScopeManifest()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var wanted = Guid.NewGuid();
        var other = Guid.NewGuid();
        var session = Guid.NewGuid();
        var rows = Path.Combine(services.Paths.LogDirectory, $"MTD-events-v1-{DateTime.UtcNow:yyyyMMdd}-{session:N}-000001.log");
        var record = DiagnosticRecord.Create(new(DiagnosticModule.Organizer, DiagnosticStage.Plan, DiagnosticOutcome.Completed,
            OperationId: wanted, ParentOperationId: null), session, "1.4.0-dev.1");
        var skipped = DiagnosticRecord.Create(new(DiagnosticModule.Logging, DiagnosticStage.Run, DiagnosticOutcome.Skipped,
            DiagnosticLevel.Warn, Counts: new(Dropped: 11, Errors: 2)), session, "1.4.0-dev.1");
        await File.WriteAllLinesAsync(rows, new[] { record, record with { OperationId = other }, record with { SchemaVersion = 77 }, skipped }
            .Select(value => JsonSerializer.Serialize(value with { CallSite = "fixture-private-sentinel" }, DiagnosticRecord.Json)));
        var destination = Path.Combine(services.Paths.RootDirectory, "scope.zip");
        await services.Diagnostics.ExportAsync(destination, new DiagnosticFilter(Operation: wanted, Search: "Organizer.Plan"), default);
        using (var zip = ZipFile.OpenRead(destination))
        {
            var events = Assert.Single(zip.Entries, entry => entry.FullName.StartsWith("logs/", StringComparison.Ordinal));
            using var reader = new StreamReader(events.Open());
            var row = await reader.ReadLineAsync();
            Assert.Null(await reader.ReadLineAsync());
            Assert.Contains(wanted.ToString("D"), row);
            Assert.DoesNotContain(other.ToString("D"), row);
            Assert.DoesNotContain("fixture-private-sentinel", row);
            using var manifest = await JsonDocument.ParseAsync(zip.GetEntry("manifest.json")!.Open());
            Assert.Equal(1, manifest.RootElement.GetProperty("includedEvents").GetInt32());
            Assert.True(manifest.RootElement.GetProperty("searchApplied").GetBoolean());
            Assert.Equal(1, manifest.RootElement.GetProperty("malformed").GetInt32());
            Assert.DoesNotContain("Organizer.Plan", manifest.RootElement.GetRawText());
            var loss = manifest.RootElement.GetProperty("loggerLoss");
            Assert.True(loss.GetProperty("mayBeIncomplete").GetBoolean());
            Assert.Equal(1, loss.GetProperty("observedReports").GetInt32());
            Assert.Equal(11, loss.GetProperty("observedDroppedNormal").GetInt32());
            Assert.Equal(2, loss.GetProperty("observedDroppedPriority").GetInt32());
            using var app = await JsonDocument.ParseAsync(zip.GetEntry("application-info.json")!.Open());
            Assert.Equal("1.12.1", app.RootElement.GetProperty("modernFormsNextNuGetVersion").GetString());
            Assert.Equal("Shared", app.RootElement.GetProperty("runtimeSource").GetString());
        }
        var evidence = Environment.GetEnvironmentVariable("MTD_STAGE5_EVIDENCE");
        if (!string.IsNullOrWhiteSpace(evidence))
        {
            Directory.CreateDirectory(evidence);
            File.Copy(destination, Path.Combine(evidence, "sanitized-example.zip"), overwrite: true);
        }
        await services.ShutdownAsync();
    }
}
