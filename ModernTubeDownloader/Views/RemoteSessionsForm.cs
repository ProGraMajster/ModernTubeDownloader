using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Views;

/// <summary>Desktop-only view of the current listener's browser grants.</summary>
internal sealed class RemoteSessionsForm : Form
{
    private readonly WebRemotePairing pairing;
    private readonly LocalizationService text;
    private readonly Panel surface = new() { Dock = DockStyle.Fill }, footer = new();
    private readonly ExperienceScrollPanel content = new() { AutoScroll = true };
    private readonly Label summary = AppUi.Heading("", 13), details = AppUi.Muted(), status = AppUi.Muted();
    private readonly ReviewTable table;
    private readonly Button refresh = new DashboardButton { AccessibleAutomationId = "RemoteSessionsRefresh" };
    private readonly Button revoke = new DashboardButton { AccessibleAutomationId = "RemoteSessionsRevoke" };
    private readonly Button close = new DashboardButton { AccessibleAutomationId = "RemoteSessionsClose" };
    private IReadOnlyList<WebRemoteSessionInfo> snapshot = [];
    private bool rebuilding, confirming, arranging;
    private volatile bool closed;
    private int refreshPending;
    internal Func<Form, IDisposable?>? RegisterDialog { get; init; }
    internal Func<MessageBoxForm, Task<DialogResult>>? Confirm { get; set; }

    internal RemoteSessionsForm(WebRemotePairing pairing, LocalizationService text)
    {
        this.pairing = pairing;
        this.text = text;
        Text = text["Settings.RemoteSessions"];
        AccessibilityObject.AutomationId = "RemoteSessionsWindow";
        Size = new(740, 580);
        MinimumSize = new(540, 430);
        StartPosition = FormStartPosition.CenterParent;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        ExperienceVisual.Surface(surface);
        ExperienceVisual.Surface(content);
        AppUi.BindGradient(footer, DownloadsVisual.Panel, DownloadsVisual.PanelEnd);
        summary.AccessibleAutomationId = "RemoteSessionsSummary";
        details.AccessibleAutomationId = "RemoteSessionsDetails";
        status.AccessibleAutomationId = "RemoteSessionsStatus";
        summary.Multiline = details.Multiline = status.Multiline = true;
        table = new ReviewTable("RemoteSessionsList", Text, Text);
        table.SelectionChanged += (_, _) =>
        {
            if (rebuilding || confirming || closed) return;
            status.Text = "";
            ShowSelection();
        };
        refresh.Text = text["RemoteSessions.Refresh"];
        revoke.Text = text["RemoteSessions.Revoke"];
        close.Text = text["Common.Close"];
        foreach (var button in new[] { refresh, revoke, close }) ExperienceVisual.Action(button);
        refresh.Click += (_, _) => { status.Text = ""; Reload(); };
        revoke.Click += async (_, _) => await ConfirmRevokeAsync();
        close.Click += (_, _) => Close();
        footer.Controls.AddRange([refresh, revoke, close]);
        content.Controls.AddRange([summary, table, details, status]);
        surface.Controls.AddRange([content, footer]);
        Controls.Add(surface);
        AppTypography.RegisterLayout(surface, Arrange);
        surface.SizeChanged += (_, _) => Arrange();
        content.ViewportChanged += (_, _) => Arrange();
        Shown += (_, _) =>
        {
            pairing.SessionsChanged += SessionsChanged;
            Reload();
        };
        Closed += (_, _) => Stop();
        revoke.Enabled = false;
        Arrange();
    }

    private WebRemoteSessionInfo? Selection => table.SelectedRowIndex is var index &&
        index >= 0 && index < snapshot.Count ? snapshot[index] : null;

    private static string ShortId(Guid id) => id.ToString("N")[..12];
    private string Local(DateTimeOffset value) => value.ToLocalTime().ToString("G", text.Culture);

    private void SessionsChanged(object? sender, EventArgs e)
    {
        if (closed || Interlocked.Exchange(ref refreshPending, 1) != 0) return;
        Application.RunOnUIThread(() =>
        {
            Interlocked.Exchange(ref refreshPending, 0);
            if (!closed) Reload();
        });
    }

    private void Reload()
    {
        // Expiry can raise SessionsChanged while reading Sessions. A confirmation
        // keeps its original snapshot until the prompt closes, then always reloads.
        if (closed || rebuilding || confirming) return;
        var previous = Selection;
        rebuilding = true;
        try
        {
            var next = pairing.Sessions;
            var reordered = !snapshot.Select(row => row.Id).SequenceEqual(next.Select(row => row.Id));
            snapshot = next;
            summary.Text = snapshot.Count == 0 ? text["RemoteSessions.Empty"] :
                text.Get("RemoteSessions.Count", snapshot.Count, WebRemotePairing.MaxSessions);
            if (reordered)
            {
                table.Rows.Clear();
                var match = -1;
                for (var index = 0; index < snapshot.Count; index++)
                {
                    var item = snapshot[index];
                    table.Rows.Add($"{ShortId(item.Id)} · {Local(item.CreatedAt)}");
                    if (item.Id == previous?.Id) match = index;
                }
                table.SelectedRowIndex = match;
                if (previous is not null && match < 0)
                    status.Text = text.Get("RemoteSessions.Gone", ShortId(previous.Id));
            }
        }
        finally { rebuilding = false; }
        ShowSelection();
    }

    private void ShowSelection()
    {
        var item = Selection;
        table.Enabled = snapshot.Count != 0 && !confirming;
        refresh.Enabled = !confirming;
        revoke.Enabled = item is not null && !confirming;
        details.Text = item is null ? "" : item.Scope == WebRemoteSessionScope.BrowserReadWrite
            ? text.Get("RemoteSessions.Details", Local(item.CreatedAt), Local(item.LastSeenAt), Local(item.ExpiresAt))
            : text["Common.Unknown"];
        Arrange();
    }

    private async Task ConfirmRevokeAsync()
    {
        if (closed || confirming || Selection is not { } target) return;
        var id = ShortId(target.Id);
        confirming = true;
        ShowSelection();
        string? result = null;
        try
        {
            using var prompt = AppMessageBox.Confirmation(Text, text.Get("RemoteSessions.Confirm", id),
                text["RemoteSessions.Revoke"], text["Common.Cancel"], "RemoteSessionsConsent");
            using var registration = RegisterDialog?.Invoke(prompt);
            if (await (Confirm?.Invoke(prompt) ?? prompt.ShowDialog(this)) != DialogResult.Yes || closed) return;
            // Never authorize by row number, timestamp or the shortened display ID.
            result = text.Get(pairing.RevokeSession(target.Id) ? "RemoteSessions.Revoked" : "RemoteSessions.Gone", id);
        }
        finally
        {
            confirming = false;
            if (!closed)
            {
                Reload();
                if (result is not null) { status.Text = result; Arrange(); }
            }
        }
    }

    private void Arrange()
    {
        if (arranging || closed) return;
        arranging = true;
        try
        {
            var available = Math.Max(1, surface.ClientSize.Width - 32);
            var line = AppTypography.TextHeight(36);
            var x = 16;
            var y = 12;
            foreach (var button in new[] { refresh, revoke, close })
            {
                var width = Math.Min(available, DashboardVisual.ActionWidth(button));
                if (x > 16 && x + width > 16 + available) { x = 16; y += line + 8; }
                button.SetBounds(x, y, width, line);
                x += width + 8;
            }
            var footerHeight = y + line + 12;
            footer.SetBounds(0, Math.Max(0, surface.ClientSize.Height - footerHeight), surface.ClientSize.Width, footerHeight);
            content.SetBounds(0, 0, surface.ClientSize.Width, footer.Top);
            for (var pass = 0; pass < 3; pass++)
            {
                var viewport = content.DisplayRectangle;
                var left = viewport.X + 16;
                var width = Math.Max(1, viewport.Width - 32);
                summary.SetBounds(left, viewport.Y + 14, width, DashboardVisual.LabelHeight(summary, width, 4));
                var detailHeight = details.Text.Length == 0 ? 0 : DashboardVisual.LabelHeight(details, width, 12);
                var statusHeight = status.Text.Length == 0 ? 0 : DashboardVisual.LabelHeight(status, width, 4);
                var remaining = content.ClientSize.Height - (summary.Bottom - viewport.Y) - detailHeight - statusHeight - 48;
                table.SetBounds(left, summary.Bottom + 10, width, Math.Max(AppTypography.TextHeight(125), remaining));
                table.FitColumns(0, 0);
                details.SetBounds(left, table.Bottom + 10, width, detailHeight);
                status.SetBounds(left, details.Bottom + 8, width, statusHeight);
                if (content.DisplayRectangle == viewport) break;
            }
        }
        finally { arranging = false; }
    }

    private void Stop()
    {
        if (closed) return;
        closed = true;
        pairing.SessionsChanged -= SessionsChanged;
        snapshot = [];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Stop();
        base.Dispose(disposing);
    }
}
