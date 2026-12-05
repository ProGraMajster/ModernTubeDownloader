using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class HistoryLocationAuditForm : Form
{
    private readonly AppServices services;
    private readonly DownloadHistoryEntry? selected;
    private readonly IReadOnlyList<DownloadHistoryEntry> visible;
    private readonly IReadOnlyList<DownloadHistoryEntry> filtered;
    private readonly List<string> roots = [];
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly ComboBox scope = new() { AccessibleAutomationId = "HistoryAuditScope" };
    private readonly ComboBox folders = new() { AccessibleAutomationId = "HistoryAuditRoots" };
    private readonly ReviewTable listing;
    private readonly TextBox details = new AppThemeTextBox
    {
        MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TextAlign = ContentAlignment.TopLeft, AccessibleAutomationId = "HistoryAuditDetails"
    };
    private readonly Label summary = AppUi.Muted(), heading = AppUi.Muted();
    private readonly Button add = new(), remove = new(), run = new(), cancel = new(),
        previous = new(), next = new(), close = new(), review = new();
    private IReadOnlyList<HistoryLocationResult> results = [];
    private CancellationTokenSource? active;
    private int page;
    private bool disposed;

    internal HistoryLocationAuditForm(AppServices services, DownloadHistoryEntry? selected,
        IReadOnlyList<DownloadHistoryEntry> visible, IReadOnlyList<DownloadHistoryEntry> filtered)
    {
        this.services = services;
        this.selected = selected;
        this.visible = visible;
        this.filtered = filtered;
        Text = T("Title");
        Size = new(960, 760);
        MinimumSize = new(680, 550);
        AccessibilityObject.AutomationId = "HistoryLocationAuditWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        listing = new("HistoryAuditResults", T("Title"), services.Localization["Organizer.Column.Title"],
            services.Localization["Organizer.Column.Status"], T("Candidates"));
        listing.SizeChanged += (_, _) => listing.FitColumns(0, 0, 210, 128);
        foreach (var control in new Control[] { scope, folders, details }) AppUi.Input(control);
        if (selected is not null) scope.Items.Add(services.Localization.Get("HistoryLocationAudit.Selection", selected.Title));
        scope.Items.Add(services.Localization.Get("HistoryLocationAudit.Page", visible.Count));
        scope.Items.Add(services.Localization.Get("HistoryLocationAudit.Filter", Math.Min(filtered.Count, HistoryLocationAudit.MaximumRecords), filtered.Count));
        scope.SelectedIndex = 0;
        scope.AccessibleName = T("Title");
        folders.AccessibleName = T("Folders");
        heading.Text = T("Folders");
        summary.Multiline = true;
        summary.AccessibleAutomationId = "HistoryAuditStatus";
        add.Text = services.Localization["Common.OpenFolder"];
        remove.Text = services.Localization["Preset.Remove"];
        run.Text = T("Title");
        cancel.Text = services.Localization["Common.Cancel"];
        previous.Text = services.Localization["Playlist.PreviousPage"];
        next.Text = services.Localization["Playlist.NextPage"];
        close.Text = services.Localization["Common.Close"];
        review.Text = T("ReviewRelink");
        add.AccessibleAutomationId = "HistoryAuditAddRoot";
        remove.AccessibleAutomationId = "HistoryAuditRemoveRoot";
        run.AccessibleAutomationId = "HistoryAuditStart";
        cancel.AccessibleAutomationId = "HistoryAuditCancel";
        review.AccessibleAutomationId = "HistoryAuditReviewRelink";
        foreach (var button in new[] { add, remove, cancel, previous, next, close, review }) AppUi.Secondary(button);
        AppUi.Primary(run);
        surface.Controls.AddRange([scope, heading, folders, add, remove, summary, listing, details, review, previous, next, run, cancel, close]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        add.Click += async (_, _) => await AddRootAsync();
        remove.Click += (_, _) =>
        {
            if (folders.SelectedIndex < 0) return;
            roots.RemoveAt(folders.SelectedIndex);
            RefreshFolders();
        };
        folders.SelectedIndexChanged += (_, _) => UpdateControls();
        listing.SelectionChanged += (_, _) => { PresentSelection(); UpdateControls(); };
        previous.Click += (_, _) => { page--; PresentPage(); };
        next.Click += (_, _) => { page++; PresentPage(); };
        run.Click += async (_, _) => await RunAsync();
        review.Click += async (_, _) => await ReviewRelinkAsync();
        cancel.Click += (_, _) => active?.Cancel();
        close.Click += (_, _) => Close();
        UpdateControls();
    }

    private string T(string key) => services.Localization["HistoryLocationAudit." + key];

    private async Task AddRootAsync()
    {
        var picker = new FolderBrowserDialog { Title = T("Folders") };
        if (await picker.ShowDialog(this) != DialogResult.OK || disposed || picker.SelectedPath is not { } path ||
            roots.Count >= HistoryLocationAudit.MaximumRoots || roots.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        roots.Add(path);
        RefreshFolders();
    }

    private void RefreshFolders()
    {
        folders.Items.Clear();
        foreach (var root in roots) folders.Items.Add(root);
        folders.SelectedIndex = roots.Count - 1;
        UpdateControls();
    }

    private async Task RunAsync()
    {
        if (active is not null || disposed) return;
        using var request = new CancellationTokenSource();
        active = request;
        page = 0;
        results = [];
        PresentPage();
        var scopeIndex = scope.SelectedIndex - (selected is null ? 0 : 1);
        IReadOnlyList<DownloadHistoryEntry> entries = scopeIndex switch
        {
            -1 when selected is not null => [selected],
            0 => visible,
            _ => filtered.Take(HistoryLocationAudit.MaximumRecords).ToArray()
        };
        var search = roots.ToArray();
        void PresentProgress(int processed)
        {
            if (!disposed && ReferenceEquals(active, request))
                summary.Text = services.Localization.Get("HistoryLocationAudit.Progress", processed, entries.Count);
        }
        PresentProgress(0);
        var progress = new Progress<int>(PresentProgress);
        try
        {
            var report = await Task.Run(() => HistoryLocationAudit.Run(entries, search, progress, request.Token), request.Token);
            if (disposed) return;
            active = null;
            results = report.Rows;
            summary.Text = services.Localization.Get("HistoryLocationAudit.Summary", results.Count);
            if (report.SearchIncomplete) summary.Text += Environment.NewLine + T("Incomplete");
            PresentPage();
        }
        catch (OperationCanceledException) { if (!disposed) summary.Text = services.Localization["Downloads.AnalysisCancelled"]; }
        catch (Exception error)
        {
            if (!disposed) summary.Text = services.Localization["Error.Generic"];
            services.Logger.Error("History location audit could not finish.", error);
        }
        finally { active = null; if (!disposed) UpdateControls(); }
    }

    private void PresentPage()
    {
        listing.Rows.Clear();
        foreach (var row in results.Skip(page * HistoryPage.Size).Take(HistoryPage.Size))
            listing.Rows.Add(row.Entry.Title, Status(row.Status), row.Candidates.Count.ToString("N0", services.Localization.Culture));
        listing.SelectedRowIndex = listing.Rows.Count == 0 ? -1 : 0;
        PresentSelection();
        UpdateControls();
    }

    private void PresentSelection()
    {
        var index = page * HistoryPage.Size + listing.SelectedRowIndex;
        if (listing.SelectedRowIndex < 0 || index >= results.Count) { details.Text = ""; return; }
        var row = results[index];
        var lines = new List<string> { row.Entry.Title, Status(row.Status), row.Entry.FinalPath };
        if (row.Candidates.Count > 0)
        {
            lines.Add(T(row.Candidates.Count > 1 ? "Multiple" : "Unconfirmed"));
            foreach (var candidate in row.Candidates)
                lines.Add(candidate.Path + (candidate.MatchesRecordedSize == true ? " · " + T("SizeMatch") : ""));
        }
        details.Text = string.Join(Environment.NewLine, lines);
    }

    private HistoryLocationResult? SelectedResult => listing.SelectedRowIndex >= 0 &&
        page * HistoryPage.Size + listing.SelectedRowIndex < results.Count
            ? results[page * HistoryPage.Size + listing.SelectedRowIndex] : null;

    private async Task ReviewRelinkAsync()
    {
        if (active is not null || disposed || SelectedResult is not { } row) return;
        using var request = new CancellationTokenSource();
        active = request;
        UpdateControls();
        var index = page * HistoryPage.Size + listing.SelectedRowIndex;
        var search = roots.ToArray();
        try
        {
            var report = await Task.Run(() => services.Organizer.ReviewHistoryRelinkAsync(row.Entry.QueueItemId, search, request.Token), request.Token);
            if (disposed || request.IsCancellationRequested) return;
            var evidence = report.Candidates.Select(candidate =>
                $"{candidate.Path}{Environment.NewLine}{T(candidate.Confidence switch
                {
                    HistoryRelinkConfidence.HashConfirmed => "DigestMatch",
                    HistoryRelinkConfidence.Probable => "Probable",
                    HistoryRelinkConfidence.Ambiguous => "Multiple",
                    _ => "Unconfirmed"
                })} · {DescribeEvidence(candidate.Evidence)}");
            details.Text = string.Join(Environment.NewLine + Environment.NewLine,
                new[] { Status(row.Status), row.Entry.FinalPath }.Concat(evidence));
            if (report.ApprovedCandidate is not { } approved) return;
            var explanation = T(approved.PreserveVerification ? "DigestMatch" : "Probable");
            using var confirm = AppMessageBox.Confirmation(T("ReviewRelink"), $"{explanation}\n\n{approved.Target}\n\n{T("RelinkConfirm")}",
                T("Relink"), services.Localization["Common.Cancel"], "HistoryRelink");
            if (await confirm.ShowDialog(this) != DialogResult.Yes || disposed || request.IsCancellationRequested) return;
            await services.Organizer.RelinkHistoryAsync(approved, search, request.Token);
            if (disposed) return;
            if (services.History.Find(row.Entry.QueueItemId) is { } updated)
                results = results.Select((item, position) => position == index
                    ? new HistoryLocationResult(updated, HistoryLocationStatus.Present, []) : item).ToArray();
            PresentPage();
            summary.Text = T("RelinkComplete");
        }
        catch (OperationCanceledException) { if (!disposed) summary.Text = services.Localization["Downloads.AnalysisCancelled"]; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!disposed) summary.Text = T("RelinkFailed");
            services.Logger.Error("History relink stopped before completion.", error);
        }
        finally { active = null; if (!disposed) UpdateControls(); }
    }

    private string DescribeEvidence(HistoryRelinkEvidence evidence)
    {
        var facts = new List<string>();
        if (evidence.HasFlag(HistoryRelinkEvidence.Name)) facts.Add(services.Localization["HistoryLocationAudit.NameMatch"]);
        if (evidence.HasFlag(HistoryRelinkEvidence.Size)) facts.Add(T("SizeMatch"));
        if (evidence.HasFlag(HistoryRelinkEvidence.Sidecar)) facts.Add("JSON");
        if (evidence.HasFlag(HistoryRelinkEvidence.Duration)) facts.Add(services.Localization["Details.Duration"]);
        if (evidence.HasFlag(HistoryRelinkEvidence.Container)) facts.Add(services.Localization["Downloads.Container"]);
        if (evidence.HasFlag(HistoryRelinkEvidence.Streams)) facts.Add("FFprobe A/V");
        if (evidence.HasFlag(HistoryRelinkEvidence.Digest)) facts.Add("SHA-256");
        return string.Join(" · ", facts);
    }

    private string Status(HistoryLocationStatus status) => status switch
    {
        HistoryLocationStatus.Missing => services.Localization["MediaVerification.FileMissing"],
        HistoryLocationStatus.AccessDenied => services.Localization["MediaVerification.AccessDenied"],
        HistoryLocationStatus.DriveUnavailable => services.Localization["Organizer.Error.DriveUnavailable"],
        _ => T(status.ToString())
    };

    private void UpdateControls()
    {
        var idle = active is null;
        scope.Enabled = folders.Enabled = run.Enabled = idle;
        cancel.Enabled = !idle;
        add.Enabled = idle && roots.Count < HistoryLocationAudit.MaximumRoots;
        remove.Enabled = idle && folders.SelectedIndex >= 0;
        previous.Enabled = idle && page > 0;
        next.Enabled = idle && (page + 1) * HistoryPage.Size < results.Count;
        listing.Enabled = idle;
        review.Enabled = idle && roots.Count > 0 && SelectedResult is { Candidates.Count: > 0 } row &&
            HistoryRelinkIntent.Eligible(row.Entry);
    }

    private void Arrange()
    {
        var width = Math.Max(1, surface.Width - 32);
        var line = AppTypography.TextHeight(36);
        var gap = 8;
        var action = Math.Clamp(width / 5, 95, 180);
        scope.SetBounds(16, 12, width, line);
        heading.SetBounds(16, scope.Bottom + gap, width, AppTypography.TextHeight(22));
        folders.SetBounds(16, heading.Bottom, Math.Max(1, width - 2 * (action + gap)), line);
        add.SetBounds(folders.Right + gap, folders.Top, action, line);
        remove.SetBounds(add.Right + gap, folders.Top, action, line);
        summary.SetBounds(16, folders.Bottom + gap, width, AppTypography.TextHeight(43));
        var top = summary.Bottom + gap;
        var footer = Math.Max(top + 50, surface.Height - line - 14);
        var listHeight = Math.Max(1, (footer - top - line - 3 * gap) * 3 / 5);
        listing.SetBounds(16, top, width, listHeight);
        details.SetBounds(16, listing.Bottom + gap, width, Math.Max(1, footer - listing.Bottom - line - 3 * gap));
        review.SetBounds(16, footer - line - gap, width, line);
        var buttonWidth = Math.Max(1, (width - 4 * gap) / 5);
        var left = 16;
        foreach (var button in new[] { previous, next, run, cancel, close })
        { button.SetBounds(left, footer, buttonWidth, line); left += buttonWidth + gap; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed) { disposed = true; active?.Cancel(); }
        base.Dispose(disposing);
    }
}
