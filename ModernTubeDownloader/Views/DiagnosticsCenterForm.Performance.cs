using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class DiagnosticsCenterForm
{
    private readonly Dictionary<string, Label> metrics = [];
    private readonly List<DiagnosticChart> charts = [];
    private static readonly int[] Ranges = [1, 5, 15, 60];
    private int rangeIndex;
    private (long Warnings, long Errors, long Dropped)? warnings;
    private long? logSize;
    private Label? resources;

    private void BuildPerformance(bool overview)
    {
        resources = null;
        foreach (var key in new[] { "Cpu", "Private", "Heap", "Ui" }) AddMetric(key);
        if (!overview)
        {
            var ranges = new ComboBox { AccessibleAutomationId = "DiagnosticsCenterRange", AccessibleName = T("Range") };
            AppUi.Input(ranges);
            foreach (var minutes in Ranges) ranges.Items.Add(F("Minutes", minutes));
            ranges.SelectedIndex = rangeIndex;
            ranges.SelectedIndexChanged += (_, _) => { rangeIndex = Math.Max(0, ranges.SelectedIndex); RenderPerformance(); };
            Add(ranges, 33);
        }
        AddChart("Memory", values => values.WorkingSet / 1048576d, values => values.PrivateMemory / 1048576d, "MiB", F("Legend", T("WorkingSet"), T("Private")));
        if (!overview)
        {
            AddChart("Cpu", values => values.CpuPercent, null, "%", null);
            AddChart("GcPause", values => values.GcPauseMs, null, "ms", null);
            AddChart("Ui", values => values.UiDelayMs, null, "ms", null);
        }
        foreach (var key in overview
            ? new[] { "Version", "Uptime", "WorkingSet", "Severity", "Logger", "LogSegments", "LastWriteError", "Active", "Dropped", "EventsCount", "Disk", "Queue", "History", "Tools", "Updates", "Batch" }
            : new[] { "WorkingSet", "Peak", "Loh", "AllocationRate", "Allocated", "GcCounts", "Threads", "Handles", "Thumbnail", "ImageCopies", "Decoders", "Uptime" })
            AddMetric(key);
        if (overview)
        {
            Add(Button("OverviewRefresh", T("Refresh"), () => _ = RefreshOverviewAsync()), 36, true);
            _ = RefreshOverviewAsync();
        }
        else
        {
            resources = AppUi.Muted();
            resources.Multiline = true;
            resources.AccessibleAutomationId = "DiagnosticsCenterChildProcesses";
            Add(AppUi.Heading(T("Processes"), 11), 28);
            Add(resources, 135);
        }
    }

    private void AddMetric(string key)
    {
        var panel = new Panel();
        AppUi.Card(panel);
        var caption = AppUi.Muted(T(key));
        var value = AppUi.Heading("—", 13);
        value.AutoEllipsis = true;
        value.AccessibleAutomationId = "DiagnosticsCenterMetric" + key;
        panel.Controls.AddRange([caption, value]);
        panel.SizeChanged += (_, _) =>
        {
            caption.SetBounds(10, 4, Math.Max(0, panel.Width - 20), AppTypography.TextHeight(22));
            value.SetBounds(10, caption.Bottom, Math.Max(0, panel.Width - 20), AppTypography.TextHeight(26));
        };
        metrics[key] = value;
        Add(panel, 56, true);
    }

    private void AddChart(string key, Func<DiagnosticCounters, double?> select, Func<DiagnosticCounters, double?>? secondary,
        string unit, string? legend)
    {
        var chart = new DiagnosticChart(select, secondary, unit, T("NoData"), legend)
        {
            AccessibleAutomationId = "DiagnosticsCenterChart" + key,
            AccessibleName = T(key)
        };
        Add(AppUi.Heading(T(key), 11), 25);
        Add(chart, 150);
        charts.Add(chart);
    }

    private Task RefreshOverviewAsync() => WorkAsync(async token =>
    {
        var result = await Task.Run(() => diagnostics.Analysis.CountsAsync(filter.Session ?? diagnostics.SessionId, token), token);
        var size = await diagnostics.SizeAsync();
        token.ThrowIfCancellationRequested();
        warnings = result;
        logSize = size;
        status.Text = "";
        RenderPerformance();
    });

    private void RenderPerformance()
    {
        var latest = diagnostics.Performance.Latest;
        var values = latest?.Counters;
        var state = diagnostics.LoggerState;
        Set("Cpu", Decimal(values?.CpuPercent, "%"));
        Set("Private", Bytes(values?.PrivateMemory));
        Set("Heap", Bytes(values?.ManagedHeap));
        Set("Ui", Decimal(diagnostics.ResponsivenessDelay, "ms"));
        Set("Version", FileAppLogger.ApplicationVersion);
        Set("Uptime", diagnostics.Uptime.ToString(@"d\.hh\:mm\:ss", Culture));
        Set("Severity", state.Level.ToString().ToUpperInvariant());
        Set("Logger", state.Error != 0 ? T("LoggerFailed") : state.LastWrite is null ? T("NoData") : F("LoggerState", FormatNumber(state.Written), state.Pending));
        Set("Dropped", F("Loss", FormatNumber(state.DroppedNormal), FormatNumber(state.DroppedPriority)));
        Set("LogSegments", FormatNumber(state.SegmentsOpened));
        Set("LastWriteError", state.LastFailure == 0 ? "—" : $"0x{state.LastFailure:X8}");
        Set("Active", FormatNumber(values?.Active));
        Set("EventsCount", warnings is { } count ? F("WarningCounts", FormatNumber(count.Warnings), FormatNumber(count.Errors)) : "—");
        Set("Disk", Bytes(logSize));
        Set("Queue", FormatNumber(services.Queue.Count));
        Set("History", FormatNumber(services.History.Count));
        Set("Tools", T("Engine." + services.Tools.EngineStatus));
        Set("Updates", CurrentUpdate());
        Set("Batch", services.Batch.IsOperating ? T("Working") : services.Batch.LastRecoveryAttention is { } attention ? F("BatchAttention", attention) : "—");
        Set("WorkingSet", Bytes(values?.WorkingSet));
        Set("Peak", Bytes(values?.PeakWorkingSet));
        Set("Loh", Bytes(values?.Loh));
        Set("Allocated", Bytes(values?.Allocated));
        Set("AllocationRate", values?.AllocationRate is { } rate ? Bytes(rate) + "/s" : "—");
        Set("GcCounts", values is null ? "—" : $"{values.Gc0} / {values.Gc1} / {values.Gc2}");
        Set("Threads", FormatNumber(values?.Threads));
        Set("Handles", FormatNumber(values?.Handles));
        Set("Thumbnail", Bytes(values?.ThumbnailBytes) + " / " + Bytes(values?.ThumbnailBudget));
        Set("ImageCopies", Bytes(ThumbnailImageBinding.OwnedBytes));
        Set("Decoders", FormatNumber(services.Thumbnails.ActiveLoads));
        if (resources is not null)
            resources.Text = diagnostics.ChildProcesses.Count == 0 ? T("NoData") :
                string.Join(Environment.NewLine, diagnostics.ChildProcesses.Take(6).Select(value =>
                    $"{value.Tool} · PID {value.Pid} · {Bytes(value.WorkingSet)} / {Bytes(value.PrivateBytes)} · CPU {value.Cpu.TotalSeconds:N1} s"));
        if (charts.Count == 0) return;
        var now = DateTimeOffset.UtcNow;
        var window = TimeSpan.FromMinutes(section == Section.Overview ? 1 : Ranges[rangeIndex]);
        var samples = diagnostics.Performance.Read(window, now);
        foreach (var chart in charts) chart.Present(samples, now, window);
        if (!busy && latest is not null) status.Text = F("Sample", latest.Time.ToLocalTime().ToString("T", Culture));
    }

    private string CurrentUpdate()
    {
        var state = services.Updates.State;
        if (services.Updates.StateUnavailable) return T("NoData");
        if (state.InstallerRestartUnconfirmed) return T("RestartUnconfirmed");
        if (state.InstallationFailed) return T("UpdateFailed") + " · " + T("Recovery." + state.InstallerRecovery);
        if (services.Updates.InstallationPending) return T("Working");
        if (services.Updates.Ready) return T("UpdateReady");
        if (state.LastCheck is { } time) return F("Checked", time.ToLocalTime().ToString("g", Culture));
        return T("NoData");
    }

    private void Set(string key, string value)
    {
        if (metrics.TryGetValue(key, out var label) && label.Text != value) label.Text = value;
    }
}
