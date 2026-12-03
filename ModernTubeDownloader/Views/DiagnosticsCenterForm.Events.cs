using System.Globalization;
using System.Text.Json;
using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class DiagnosticsCenterForm
{
    private const int PageSize = 40;
    private ListBox? results;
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
        AddField("From", FormatDate(filter.From), true);
        AddField("Until", FormatDate(filter.Until), true);
        var extra = Button("Advanced", T("Filters"), () =>
        {
            var expanded = fields.ContainsKey("EventId");
            if (!expanded)
            {
                var insertion = content.FindIndex(entry => entry.Control.AccessibleAutomationId == "DiagnosticsCenterFollow");
                AddField("EventId", filter.EventId?.ToString(Culture), true);
                AddField("EventName", filter.EventName, true);
                AddField("OperationId", filter.Operation?.ToString("D"), true);
                AddField("SessionId", filter.Session?.ToString("D"), true);
                AddField("Exception", filter.Exception?.ToString(), true);
                AddField("HResult", filter.HResult is { } code ? $"0x{code:X8}" : null, true);
                var additions = content.GetRange(content.Count - 6, 6);
                content.RemoveRange(content.Count - 6, 6);
                content.InsertRange(insertion, additions);
            }
            else
            {
                foreach (var key in new[] { "EventId", "EventName", "OperationId", "SessionId", "Exception", "HResult" })
                {
                    var input = fields[key];
                    content.RemoveAll(entry => entry.Control == input);
                    fields.Remove(key);
                    body.Controls.Remove(input);
                    input.Dispose();
                }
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
        BuildResults();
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
        Add(openRelated, 34);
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
                HResult = Parse("HResult", ReadHResult, filter.HResult)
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
            token.ThrowIfCancellationRequested();
            logSnapshot = snapshot;
            if (page is null) return;
            pageAnchor = anchor;
            if (!page.Events.SequenceEqual(lastRows) || results!.Items.Count != page.Events.Count)
            {
                lastRows = page.Events;
                SetRows(page.Events.Select(row => new EvidenceItem(EventTitle(row), EventDetail(row), row.OperationId)));
            }
            previous!.Enabled = start > 0;
            next!.Enabled = page.HasMore;
            status.Text = F("LogPage", start / PageSize + 1, page.Events.Count,
                page.ReadStats.Malformed + page.ReadStats.Incomplete, page.ReadStats.UnavailableFiles);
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
        $"{T("Duration")}  {Decimal(row.DurationMs, "ms")} · {T("Exception")}  {row.ExceptionType?.ToString() ?? "—"}",
        $"HRESULT  {(row.HResult is { } value ? $"0x{value:X8}" : "—")}",
        row.RelatedOperations is { Count: > 0 } related ? T("Related") + " · " + string.Join(", ", related) : "",
        row.TargetVersion is null ? "" : $"{T("Version")}  {row.TargetVersion}",
        row.Counts is null ? "" : JsonSerializer.Serialize(row.Counts, DiagnosticRecord.Json));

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
                $"{row.Level.ToString().ToUpperInvariant()} · {row.EventName} · {FormatNumber(row.Count)}",
                string.Join(Environment.NewLine, row.EventName, F("Occurrences", FormatNumber(row.Count)),
                    F("FirstLast", row.First.ToLocalTime().ToString("g", Culture), row.Last.ToLocalTime().ToString("g", Culture)),
                    $"EventId  {row.EventId} · ApplicationSessionId  {row.Session:D}", $"OperationId  {row.Operation?.ToString("D") ?? "—"}",
                    $"{T("Exception")}  {row.Exception?.ToString() ?? "—"} · HRESULT  {(row.HResult is { } code ? $"0x{code:X8}" : "—")}",
                    $"{T("Code")}  {FormatNumber(row.Code)}"), row.Operation)));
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
        operationTimeline?.Present(ordered);
        var timeline = ordered.Select(row => $"{EventTitle(row)} · {Decimal(row.DurationMs, "ms")}" +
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
