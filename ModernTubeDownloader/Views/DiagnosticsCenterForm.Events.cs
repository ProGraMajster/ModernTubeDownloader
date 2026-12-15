using System.Globalization;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.WindowKit.Threading;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class DiagnosticsCenterForm
{
    private const int PageSize = 40;
    private ListBox? results;
    private ReviewTable? logRows;
    private AppScrollPanel? logInspector;
    private DashboardFields? logProperties;
    private Label? logHeading, activeFilters;
    private Button? copyEvent;
    private TextBox? detail;
    private DiagnosticTimeline? operationTimeline;
    private Button? previous, next, openRelated;
    private CheckBox? follow;
    private Guid? selectedOperation;
    private DiagnosticFilter filter = new();
    private DateTimeOffset pageAnchor;
    private DiagnosticLogSnapshot? logSnapshot;
    private int offset;
    private readonly Dictionary<string, TextBox> fields = [];
    private bool rebuilding;
    private IReadOnlyList<DiagnosticRecord> lastRows = [];

    private void BuildLogs()
    {
        fields.Clear();
        AddField("Search", filter.Search, true);
        Add(TypedPicker("Severity", filter.Level, value => { filter = filter with { Level = value }; _ = ApplyFiltersAsync(false); }), 34, true);
        Add(TypedPicker("Module", filter.Module, value => { filter = filter with { Module = value }; _ = ApplyFiltersAsync(false); }), 34, true);
        Add(TypedPicker("Outcome", filter.Outcome, value => { filter = filter with { Outcome = value }; _ = ApplyFiltersAsync(false); }), 34, true);
        var extra = Button("Advanced", T("Filters"), () =>
        {
            var keys = new[] { "From", "Until", "EventId", "EventName", "OperationId", "SessionId", "Exception", "HResult",
                "Reason", "ProcessId", "ApplicationVersion" };
            if (fields.ContainsKey("EventId"))
            {
                foreach (var key in keys)
                {
                    var input = fields[key];
                    content.RemoveAll(entry => entry.Control == input);
                    fields.Remove(key);
                    body.Controls.Remove(input);
                    input.Dispose();
                }
            }
            else
            {
                var insertion = content.FindIndex(entry => entry.Control == activeFilters);
                var values = new[] { FormatDate(filter.From), FormatDate(filter.Until), filter.EventId?.ToString(Culture),
                    filter.EventName, filter.Operation?.ToString("D"), filter.Session?.ToString("D"),
                    filter.Exception?.ToString(), filter.HResult is { } code ? $"0x{code:X8}" : null,
                    filter.Reason?.ToString(), filter.Process?.ToString(Culture), filter.ApplicationVersion };
                for (var i = 0; i < keys.Length; i++) AddField(keys[i], values[i], true);
                var additions = content.GetRange(content.Count - keys.Length, keys.Length);
                content.RemoveRange(content.Count - keys.Length, keys.Length);
                content.InsertRange(insertion, additions);
            }
            LayoutPage();
        });
        Add(extra, 36, true);
        Add(Button("Reset", T("Reset"), () => { filter = new(); SwitchTo(Section.Logs); }), 36, true);
        follow = new CheckBox { Text = T("Follow"), AccessibleAutomationId = "DiagnosticsCenterFollow" };
        AppUi.BindBackground(follow);
        AppUi.BindForeground(follow);
        follow.CheckedChanged += (_, _) => { if (follow.Checked && offset == 0) _ = LoadLogsAsync(renewAnchor: true); };
        Add(follow, 32, true);
        Add(Button("LogRefresh", T("Refresh"), () => _ = LoadLogsAsync(renewAnchor: offset == 0)), 36, true);
        activeFilters = AppUi.Muted();
        activeFilters.AccessibleAutomationId = "DiagnosticsCenterActiveFilters";
        activeFilters.AutoEllipsis = true;
        Add(activeFilters, 24);
        BuildLogTable();
        previous = Button("Previous", T("Previous"), () =>
        {
            offset = Math.Max(0, offset - PageSize);
            _ = LoadLogsAsync();
        });
        next = Button("Next", T("Next"), () =>
        {
            offset += PageSize;
            _ = LoadLogsAsync();
        });
        Add(previous, 34, true);
        Add(next, 34, true);
        openRelated = Button("Inspect", T("Operations"), () =>
        {
            if (selectedOperation is not { } id) return;
            filter = new(Operation: id);
            SwitchTo(Section.Operations);
        });
        openRelated.Enabled = false;
        copyEvent = Button("CopyEvent", services.Localization["Diagnostics.Copy"], () => _ = WorkAsync(async token =>
        {
            if (logRows?.SelectedRowIndex is not int index || index < 0 || index >= lastRows.Count) return;
            token.ThrowIfCancellationRequested();
            await Clipboard.SetTextAsync(EventDetail(lastRows[index]));
        }));
        copyEvent.Enabled = false;
        Add(openRelated, 34, true);
        Add(copyEvent, 34, true);
        _ = LoadLogsAsync(renewAnchor: true);
    }

    private string? FormatDate(DateTimeOffset? date) => date?.ToLocalTime().ToString("g", Culture);

    private void AddField(string key, string? value, bool half)
    {
        var input = new AppThemeTextBox
        {
            Placeholder = T(key), Text = value ?? "", AccessibleName = T(key), AccessibleAutomationId = "DiagnosticsCenterFilter" + key
        };
        AppUi.Input(input);
        input.TextChanged += (_, _) => _ = ApplyFiltersAsync(true);
        fields[key] = input;
        Add(input, 34, half);
    }

    private ComboBox TypedPicker<TValue>(string key, TValue? selected, Action<TValue?> changed) where TValue : struct, Enum
    {
        var combo = new ComboBox { AccessibleName = T(key), AccessibleAutomationId = "DiagnosticsCenterFilter" + key };
        AppUi.Input(combo);
        var values = Enum.GetValues<TValue>();
        combo.Items.Add(T(key) + " · " + T("All"));
        foreach (var value in values) combo.Items.Add(value.ToString());
        combo.SelectedIndex = selected.HasValue ? Array.IndexOf(values, selected.Value) + 1 : 0;
        combo.SelectedIndexChanged += (_, _) => changed(combo.SelectedIndex > 0 ? values[combo.SelectedIndex - 1] : null);
        return combo;
    }

    private Task ApplyFiltersAsync(bool debounce)
    {
        if (section != Section.Logs || rebuilding) return Task.CompletedTask;
        offset = 0;
        var active = FilterFromFields();
        if (active is null) { query?.Cancel(); status.Text = T("InvalidFilter"); return Task.CompletedTask; }
        filter = active;
        return LoadLogsAsync(renewAnchor: true, debounce);
    }

    private DiagnosticFilter? FilterFromFields()
    {
        string? Value(string key) => fields.TryGetValue(key, out var input) ? input.Text.Trim() : null;
        DateTimeOffset? Date(string key) => Parse(key, (string s, out DateTimeOffset result) =>
            DateTimeOffset.TryParse(s, Culture, DateTimeStyles.AssumeLocal, out result), key == "From" ? filter.From : filter.Until);
        TResult? Parse<TResult>(string key, TryRead<TResult> read, TResult? fallback) where TResult : struct
        {
            var text = Value(key);
            if (text is null) return fallback;
            if (text.Length == 0) return null;
            if (!read(text, out var result)) throw new FormatException();
            return result;
        }
        try
        {
            var from = Date("From");
            var until = Date("Until");
            if (from >= until) return null;
            return filter with
            {
                Search = Value("Search"),
                From = from, Until = until,
                EventId = Parse("EventId", ushort.TryParse, filter.EventId),
                EventName = Value("EventName") ?? filter.EventName,
                Operation = Parse("OperationId", Guid.TryParse, filter.Operation),
                Session = Parse("SessionId", Guid.TryParse, filter.Session),
                Exception = Parse("Exception", (string s, out DiagnosticError value) =>
                    Enum.TryParse(s, true, out value) && Enum.IsDefined(value), filter.Exception),
                HResult = Parse("HResult", ReadHResult, filter.HResult),
                Reason = Parse("Reason", (string s, out DiagnosticReason value) =>
                    Enum.TryParse(s, true, out value) && Enum.IsDefined(value), filter.Reason),
                Process = Parse("ProcessId", int.TryParse, filter.Process),
                ApplicationVersion = Value("ApplicationVersion") ?? filter.ApplicationVersion
            };
        }
        catch (FormatException) { return null; }
    }

    private delegate bool TryRead<TValue>(string text, out TValue value);
    private static bool ReadHResult(string text, out int value) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
        : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private void BuildResults(int height = 290)
    {
        results = new ListBox { AccessibleAutomationId = "DiagnosticsCenterResults", ItemHeight = AppTypography.TextHeight(25) };
        AppUi.BindBackground(results, AppThemeTokens.Surface);
        AppUi.BindForeground(results);
        AppTypography.Bind(results, 10);
        results.SelectedIndexChanged += (_, _) =>
        {
            if (!rebuilding && results.SelectedItem is EvidenceItem item)
            {
                selectedOperation = item.Operation;
                detail!.Text = item.Detail;
                if (openRelated is not null) openRelated.Enabled = item.Operation is not null;
                if (section is Section.Operations or Section.Updates && item.Operation is { } id) _ = LoadTimelineAsync(id, item.Detail);
            }
        };
        detail = new AppThemeTextBox
        {
            ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Vertical, TextAlign = ContentAlignment.TopLeft,
            AccessibleAutomationId = "DiagnosticsCenterDetails", AccessibleName = T("Details")
        };
        AppUi.Input(detail);
        Add(results, height);
        Add(detail, 200);
    }

    private void BuildLogTable()
    {
        logRows = new("DiagnosticsCenterResults", T("Logs"), services.Localization["Dashboard.Time"], T("Severity"), T("Module"), T("EventName"), T("Outcome"));
        logRows.SizeChanged += (_, _) =>
        {
            logRows.Columns[4].Visible = logRows.Width >= AppTypography.TextHeight(770);
            logRows.FitColumns(3, 92, 132, 126, 0, 115);
        };
        logRows.SelectionChanged += (_, _) => { if (!rebuilding) ShowLogSelection(); };
        logInspector = new() { AutoScroll = true, AccessibleAutomationId = "DiagnosticsCenterDetails", AccessibleName = T("Details") };
        AppUi.Card(logInspector, secondary: true);
        logHeading = AppUi.Heading(T("Details"), 12);
        logHeading.AutoEllipsis = true;
        logProperties = new() { SingleLineValues = true };
        logInspector.Controls.AddRange([logHeading, logProperties]);
        logInspector.SizeChanged += (_, _) => LayoutLogInspector();
        Add(logRows, 246);
        Add(logInspector, 174);
    }

    private void LayoutLogInspector()
    {
        var offset = logInspector!.DisplayRectangle.Location;
        var width = Math.Max(1, logInspector.Width - 42);
        logHeading!.SetBounds(offset.X + 12, offset.Y + 6, width, AppTypography.TextHeight(26));
        logProperties!.SetBounds(offset.X + 12, logHeading.Bottom + 3, width, logProperties.Height);
    }

    private void ShowLogSelection()
    {
        var index = logRows!.SelectedRowIndex;
        var row = index >= 0 && index < lastRows.Count ? lastRows[index] : null;
        selectedOperation = row?.OperationId;
        if (openRelated is not null) openRelated.Enabled = selectedOperation is not null;
        if (copyEvent is not null) copyEvent.Enabled = row is not null;
        logHeading!.Text = row is null ? T("Details") : $"{row.EventName}  ·  {row.LogLevel.ToString().ToUpperInvariant()}";
        logProperties!.SetRows(row is null ? [] :
        [
            (services.Localization["Dashboard.Time"], row.Timestamp.ToLocalTime().ToString("G", Culture)),
            (T("Module"), row.Module.ToString()), (T("EventName"), row.EventName),
            (T("Outcome"), row.Outcome.ToString()), ("OperationId", row.OperationId?.ToString("D") ?? "—"),
            (T("Reason"), row.Reason?.ToString()), (T("ApplicationVersion"), row.ApplicationVersion),
            (T("EventId"), row.EventId.ToString(Culture)), ("ParentOperationId", row.ParentOperationId?.ToString("D")),
            ("ApplicationSessionId", row.ApplicationSessionId.ToString("D")), (T("Duration"), Decimal(row.DurationMs, "ms")),
            (T("Exception"), row.ExceptionType?.ToString()), ("HRESULT", row.HResult is { } code ? $"0x{code:X8}" : null),
            (T("Version"), row.TargetVersion), (T("Related"), row.RelatedOperations is { Count: > 0 } related ? string.Join(", ", related) : null),
            ("PID / TID", $"{row.ProcessId} / {row.ThreadId}"),
            (T("StderrRows"), row.StderrRows?.ToString("N0", Culture)),
            (T("Counters"), DisplayCounters(row)), (T("VodSample"), DisplayVod(row))
        ]);
        LayoutLogInspector();
    }

    private void ShowActiveFilters(DiagnosticFilter active)
    {
        var names = new List<string>();
        foreach (var (key, enabled) in new (string, bool)[]
        {
            ("Search", !string.IsNullOrWhiteSpace(active.Search)), ("Severity", active.Level.HasValue),
            ("Module", active.Module.HasValue), ("Outcome", active.Outcome.HasValue),
            ("From", active.From.HasValue), ("Until", active.Until.HasValue), ("EventId", active.EventId.HasValue),
            ("EventName", !string.IsNullOrWhiteSpace(active.EventName)), ("OperationId", active.Operation.HasValue),
            ("SessionId", active.Session.HasValue), ("Exception", active.Exception.HasValue), ("HResult", active.HResult.HasValue),
            ("Reason", active.Reason.HasValue), ("ProcessId", active.Process.HasValue),
            ("ApplicationVersion", !string.IsNullOrEmpty(active.ApplicationVersion))
        })
            if (enabled) names.Add(T(key));
        activeFilters!.AccessibleName = activeFilters.Text = T("Filters") + " · " +
            (names.Count == 0 ? T("All") : string.Join(" · ", names));
    }

    private void SetLogRows(IReadOnlyList<DiagnosticRecord> entries)
    {
        var oldSelection = logRows!.SelectedRowIndex;
        var selected = oldSelection >= 0 && oldSelection < lastRows.Count ? lastRows[oldSelection] : null;
        rebuilding = true;
        try
        {
            logRows.Rows.Clear();
            lastRows = entries;
            foreach (var row in entries)
            {
                var displayed = logRows.Rows.Add(row.Timestamp.ToLocalTime().ToString("T", Culture),
                    row.LogLevel.ToString().ToUpperInvariant(), row.Module.ToString(), row.EventName, row.Outcome.ToString());
                var token = row.LogLevel switch
                {
                    DiagnosticLevel.Error or DiagnosticLevel.Fatal => AppThemeTokens.Error,
                    DiagnosticLevel.Warn => AppThemeTokens.Warning,
                    DiagnosticLevel.Info or DiagnosticLevel.Debug => AppThemeTokens.Info,
                    _ => AppThemeTokens.TextSecondary
                };
                displayed.Cells[1].Style.ForegroundColor = AppUi.GetColor(token);
            }
            logRows.SelectedRowIndex = selected is null ? -1 : entries.ToList().IndexOf(selected);
        }
        finally { rebuilding = false; }
        ShowLogSelection();
    }

    private sealed record EvidenceItem(string Caption, string Detail, Guid? Operation)
    {
        public override string ToString() => Caption;
    }

    private Task LoadLogsAsync(bool renewAnchor = false, bool debounce = false, bool polling = false)
    {
        var active = filter;
        var oldAnchor = pageAnchor;
        var start = offset;
        var previousSnapshot = polling ? logSnapshot : null;
        return WorkAsync(async token =>
        {
            if (debounce) await Task.Delay(220, token);
            var (snapshot, page, anchor) = await Task.Run(async () =>
            {
                var reader = diagnostics.Reader;
                // A page loaded against the old paging anchor cannot establish a live baseline.
                var snapshot = start == 0 && renewAnchor ? reader.CaptureSnapshot() : null;
                if (previousSnapshot is not null && snapshot is not null &&
                    await DiagnosticLogReader.CanKeepPageAsync(previousSnapshot, snapshot, active, token))
                    return (snapshot, (DiagnosticPage?)null, oldAnchor);
                var anchor = renewAnchor ? DateTimeOffset.UtcNow : oldAnchor;
                var boundary = active.Until is { } until && until < anchor ? until : anchor;
                return (snapshot, await reader.PageAsync(active with { Until = boundary }, start, PageSize, token), anchor);
            }, token);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                logSnapshot = snapshot;
                if (page is null) return;
                pageAnchor = anchor;
                ShowActiveFilters(active);
                if (!page.Events.SequenceEqual(lastRows) || logRows!.Rows.Count != page.Events.Count) SetLogRows(page.Events);
                previous!.Enabled = start > 0;
                next!.Enabled = page.HasMore;
                status.Text = F("LogPage", start / PageSize + 1, page.Events.Count,
                    page.ReadStats.Malformed + page.ReadStats.Incomplete, page.ReadStats.UnavailableFiles);
            });
        }, showWorking: !polling);
    }

    private void SetRows(IEnumerable<EvidenceItem> entries)
    {
        rebuilding = true;
        operationTimeline?.Present([]);
        try
        {
            results!.Items.Clear();
            foreach (var entry in entries) results.Items.Add(entry);
            results.SelectedIndex = -1;
            selectedOperation = null;
            detail!.Text = "";
            if (openRelated is not null) openRelated.Enabled = false;
        }
        finally { rebuilding = false; }
    }

    private string EventTitle(DiagnosticRecord row) =>
        $"{row.Timestamp.ToLocalTime():MM-dd HH:mm:ss}  ·  {row.LogLevel.ToString().ToUpperInvariant()}  ·  {row.EventName}";

    private string EventDetail(DiagnosticRecord row) => string.Join(Environment.NewLine,
        EventTitle(row), row.Timestamp.ToLocalTime().ToString("G", Culture), $"EventId  {row.EventId} · {T("Module")}  {row.Module}",
        $"{T("Severity")}  {row.LogLevel} · {T("Outcome")}  {row.Outcome}", $"PID  {row.ProcessId} · TID  {row.ThreadId}",
        $"OperationId  {row.OperationId?.ToString("D") ?? "—"}", $"ParentOperationId  {row.ParentOperationId?.ToString("D") ?? "—"}",
        $"ApplicationSessionId  {row.ApplicationSessionId:D}",
        row.Reason is { } reason ? $"{T("Reason")}  {reason}" : "",
        $"{T("ApplicationVersion")}  {row.ApplicationVersion} · {row.SourceCommit} · {row.BuildId:D} · #{row.Sequence}",
        $"{T("Duration")}  {Decimal(row.DurationMs, "ms")} · {T("Exception")}  {row.ExceptionType?.ToString() ?? "—"}",
        $"HRESULT  {(row.HResult is { } value ? $"0x{value:X8}" : "—")}",
        row.RelatedOperations is { Count: > 0 } related ? T("Related") + " · " + string.Join(", ", related) : "",
        row.TargetVersion is null ? "" : $"{T("Version")}  {row.TargetVersion}",
        row.StderrRows is { } rows ? $"{T("StderrRows")}  {rows.ToString("N0", Culture)}" : "",
        DisplayCounters(row) ?? "", DisplayVod(row) ?? "",
        row.Exceptions is null ? "" : JsonSerializer.Serialize(row.Exceptions, DiagnosticRecord.Json));

    private static string? DisplayCounters(DiagnosticRecord row) => row.Counts is { } counts
        ? JsonSerializer.Serialize(row.StderrRows is { } stderr ? counts with { Errors = null, StderrRecords = stderr } : counts,
            DiagnosticRecord.Json)
        : null;

    private static string? DisplayVod(DiagnosticRecord row) => row.Vod is { } sample
        ? JsonSerializer.Serialize(sample, DiagnosticRecord.Json) : null;

    private void BuildAnalysis(Section next)
    {
        var selected = next == Section.Updates ? new DiagnosticFilter(Module: DiagnosticModule.Updater) : filter;
        if (next == Section.Operations && contextFailure is { } failure && selected.Operation == failure.Correlation)
        {
            AddFailure(failure);
            if (failure.Correlation is null) return;
        }
        if (next == Section.Updates) Add(AppUi.Heading(CurrentUpdate(), 11), 34);
        Add(Button("AnalysisRefresh", T("Refresh"), () => _ = LoadAnalysisAsync(next, selected)), 34, true);
        Add(Button("AnalysisAll", T("All"), () => { filter = new(); SwitchTo(next); }), 34, true);
        BuildResults(225);
        if (next is Section.Operations or Section.Updates)
        {
            operationTimeline = new(T("NoData")) { AccessibleAutomationId = "DiagnosticsCenterTimeline", AccessibleName = T("Operations") };
            Add(operationTimeline, 175);
        }
        openRelated = Button("Related", T("Related"), () =>
        {
            if (selectedOperation is not { } id) return;
            filter = new(Operation: id);
            SwitchTo(Section.Logs);
        });
        openRelated.Enabled = false;
        Add(openRelated, 34);
        _ = LoadAnalysisAsync(next, selected);
    }

    private Task LoadAnalysisAsync(Section next, DiagnosticFilter scope) => WorkAsync(async token =>
    {
        if (next == Section.Errors)
        {
            var groups = await Task.Run(() => diagnostics.Analysis.ErrorsAsync(scope, token), token);
            token.ThrowIfCancellationRequested();
            SetRows(groups.Select(row => new EvidenceItem(
                $"{row.Level.ToString().ToUpperInvariant()} · {row.Reason?.ToString() ?? row.EventName} · {FormatNumber(row.Count)}",
                string.Join(Environment.NewLine, row.EventName, F("Occurrences", FormatNumber(row.Count)),
                    F("FirstLast", row.First.ToLocalTime().ToString("g", Culture), row.Last.ToLocalTime().ToString("g", Culture)),
                    $"EventId  {row.EventId} · ApplicationSessionId  {row.Session:D}", $"OperationId  {row.Operation?.ToString("D") ?? "—"}",
                    $"{T("Exception")}  {row.Exception?.ToString() ?? "—"} · HRESULT  {(row.HResult is { } code ? $"0x{code:X8}" : "—")}",
                    $"{T("Code")}  {FormatNumber(row.Code)}", $"{T("Reason")}  {row.Reason}"), row.Operation)));
            status.Text = F("LogPage", 1, groups.Count, 0, 0);
            return;
        }

        var operations = await Task.Run(() => diagnostics.Analysis.OperationsAsync(scope, token), token);
        token.ThrowIfCancellationRequested();
        SetRows(operations.Select(row => new EvidenceItem(
            $"{row.Last.ToLocalTime():MM-dd HH:mm:ss} · {row.Module} · {T("Op." + row.Status)} · {row.LastStage}",
            string.Join(Environment.NewLine, $"{row.Module} · {T("Op." + row.Status)} · {row.LastStage}",
                $"OperationId  {row.Id:D} · ApplicationSessionId  {row.Session:D}",
                $"ParentOperationId  {row.Parent?.ToString("D") ?? "—"} · {T("Children")}  {FormatNumber(row.Children.Count)}",
                row.TargetVersion is { } version ? $"{T("Version")}  {version}" : "",
                row.RecoveryContext is { } recovery && row.Module == DiagnosticModule.Updater ?
                    T("Recovery." + (recovery == 2 ? "Restored" : recovery == 1 ? "Partial" : "Unknown")) : "",
                F("FirstLast", row.Start?.ToLocalTime().ToString("G", Culture) ?? "—", row.End?.ToLocalTime().ToString("G", Culture) ?? "—"),
                $"{T("Duration")}  {Decimal(row.DurationMs, "ms")} · {F("WarningCounts", row.Warnings, row.Errors)} · {F("Occurrences", row.Events)}"),
            row.Id)));
        status.Text = operations.Count == 0 && contextFailure?.Correlation is { } id && scope.Operation == id
            ? T("FailureUncorrelated") : F("LogPage", 1, operations.Count, 0, 0);
    });

    private Task LoadTimelineAsync(Guid id, string summary) => WorkAsync(async token =>
    {
        var page = await Task.Run(() => diagnostics.Reader.PageAsync(new(Operation: id), 0, 120, token), token);
        token.ThrowIfCancellationRequested();
        var ordered = page.Events.OrderBy(row => row.Timestamp).ThenBy(row => row.ProcessId).ThenBy(row => row.ThreadId).ToArray();
        operationTimeline?.Present(ordered, id);
        var timeline = ordered.Select(row => $"{(row.ParentOperationId == id ? "    ↳ " : "")}{EventTitle(row)} · {Decimal(row.DurationMs, "ms")}" +
                (row.Counts?.Code is { } code ? $" · {T("Code")} {code}" : "") +
                (row.OperationId == id || row.OperationId is null ? "" : $" · {row.OperationId:D}"));
        detail!.Text = summary + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, timeline);
        status.Text = page.HasMore ? T("TimelineLimit") : "";
    });

    private void BuildEnvironment()
    {
        BuildResults(430);
        _ = WorkAsync(async token =>
        {
            var snapshot = await Task.Run(diagnostics.CaptureEnvironment, token);
            token.ThrowIfCancellationRequested();
            var tool = services.Tools;
            var rows = new List<EvidenceItem>
            {
                new("yt-dlp / FFmpeg / Deno", $"{tool.YtDlp.Version ?? "—"} / {tool.Ffmpeg.Version ?? "—"} / {tool.Deno.Version ?? "—"}", null)
            };
            foreach (var (key, group) in new[] { ("Application", snapshot.Application), ("System", snapshot.System),
                ("Storage", snapshot.Storage), ("Assemblies", snapshot.Assemblies) })
            {
                var json = JsonSerializer.SerializeToElement(group, DiagnosticRecord.Json);
                AddFields(json, key);
            }
            SetRows(rows);
            if (rows.Count > 0) results!.SelectedIndex = 0;
            status.Text = "";

            void AddFields(JsonElement item, string label)
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in item.EnumerateObject()) AddFields(property.Value, label + " / " + property.Name);
                }
                else if (item.ValueKind == JsonValueKind.Array)
                {
                    var index = 0;
                    foreach (var child in item.EnumerateArray()) AddFields(child, label + " / " + ++index);
                }
                else
                {
                    var value = item.ValueKind == JsonValueKind.Null ? "—" : item.ToString();
                    rows.Add(new($"{label}   ·   {value}", label + Environment.NewLine + value, null));
                }
            }
        });
    }

    private void BuildExport()
    {
        var explanation = AppUi.Muted(services.Localization["Diagnostics.Privacy"]);
        explanation.Multiline = true;
        Add(explanation, 62);
        var scope = new ComboBox { AccessibleName = T("Scope"), AccessibleAutomationId = "DiagnosticsCenterExportScope" };
        AppUi.Input(scope);
        var related = contextFailure?.Correlation is { } correlation && filter.Operation == correlation ? filter : null;
        var scopes = related is null ? new[] { "LastSession", "LastDay", "SelectedFilters", "All" } : ["SelectedFilters"];
        foreach (var name in scopes) scope.Items.Add(T(name));
        scope.SelectedIndex = 0;
        scope.Enabled = related is null;
        Add(scope, 36);
        if (related?.Operation is { } operation)
            Add(AppUi.Muted($"{T("OperationId")} {operation:D}"), 32);
        Add(Button("ExportStart", services.Localization["Diagnostics.Export"], () => _ = WorkAsync(async token =>
        {
            var filterToExport = related ?? (scope.SelectedIndex switch
            {
                0 => new DiagnosticFilter(Session: diagnostics.SessionId),
                1 => new DiagnosticFilter(From: DateTimeOffset.UtcNow.AddDays(-1)),
                2 => filter,
                _ => new DiagnosticFilter()
            });
            var dialog = new SaveFileDialog { DefaultExtension = "zip", FileName = $"MTD-Diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip" };
            dialog.AddFilter("ZIP", "*.zip");
            if (await dialog.ShowDialog(this) != DialogResult.OK) { status.Text = ""; return; }
            var count = await diagnostics.ExportAsync(dialog.FileName, filterToExport, token);
            token.ThrowIfCancellationRequested();
            status.Text = services.Localization.Get("Diagnostics.Exported", count.Included, count.Excluded);
        })), 36, true);
        Add(Button("Cancel", services.Localization["Common.Cancel"], () => query?.Cancel()), 36, true);
    }
}
