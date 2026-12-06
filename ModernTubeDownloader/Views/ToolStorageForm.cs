using System.Diagnostics;
using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class ToolStorageForm : Form
{
    private readonly AppServices services;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly Label summary = AppUi.Muted(), status = AppUi.Muted();
    private readonly ReviewTable versions;
    private readonly Label explanation = AppUi.Muted();
    private readonly CheckBox automatic = new() { AccessibleAutomationId = "ToolStorageAutomatic" };
    private readonly Button refresh = new DashboardButton { AccessibleAutomationId = "ToolStorageRefresh" },
        cleanup = new DashboardButton { AccessibleAutomationId = "ToolStorageCleanup" },
        location = new DashboardButton { AccessibleAutomationId = "ToolStorageLocation" },
        close = new DashboardButton { AccessibleAutomationId = "ToolStorageClose" };
    private readonly CancellationTokenSource lifetime = new();
    private ToolStorageInventory? inventory;
    private bool busy, disposed;

    internal ToolStorageForm(AppServices services)
    {
        this.services = services;
        Text = T("Title");
        Size = new(860, 680);
        MinimumSize = new(560, 500);
        AccessibilityObject.AutomationId = "ToolStorageWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        ExperienceVisual.Surface(surface);
        versions = new ReviewTable("ToolStorageVersions", T("Title"), services.Localization["Settings.Tools"],
            services.Localization["Diagnostics.Center.Version"], services.Localization["Organizer.Column.Size"], services.Localization["Organizer.Column.Status"]);
        versions.SizeChanged += (_, _) => versions.FitColumns(3, 150, 128, 104, 0);
        versions.SelectionChanged += (_, _) => SetAvailability();
        explanation.Multiline = true;
        AppUi.BindForeground(automatic);
        summary.Multiline = status.Multiline = true;
        automatic.Text = T("Automatic");
        automatic.Checked = services.Settings.Current.AutoCleanManagedTools;
        location.Text = services.Localization["Common.OpenFolder"];
        refresh.Text = services.Localization["Diagnostics.Center.Refresh"];
        cleanup.Text = T("Clean");
        close.Text = services.Localization["Common.Close"];
        foreach (var button in new[] { refresh, cleanup, location, close }) ExperienceVisual.Action(button);
        surface.Controls.AddRange([summary, versions, explanation, automatic, status, refresh, cleanup, location, close]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Shown += async (_, _) => await LoadAsync();
        refresh.Click += async (_, _) => await LoadAsync();
        cleanup.Click += async (_, _) => await ConfirmCleanupAsync();
        close.Click += (_, _) => Close();
        location.Click += (_, _) => OpenStorageLocation();
        automatic.CheckedChanged += async (_, _) =>
        {
            if (busy || disposed) return;
            var value = automatic.Checked;
            await WorkAsync(async token =>
            {
                var previous = services.Settings.Current.AutoCleanManagedTools;
                services.Settings.Current.AutoCleanManagedTools = value;
                try { await services.Settings.SaveAsync(token); }
                catch { services.Settings.Current.AutoCleanManagedTools = previous; automatic.Checked = previous; throw; }
            });
        };
        Arrange();
        SetAvailability();
    }

    private string T(string key) => services.Localization["Tools.Storage." + key];
    private string F(string key, params object?[] values) => services.Localization.Get("Tools.Storage." + key, values);

    private Task LoadAsync() => WorkAsync(async token =>
    {
        Present(await services.Tools.InspectStorageAsync(token), token);
        status.Text = "";
    });

    private async Task ConfirmCleanupAsync()
    {
        if (busy || inventory is not { Reclaimable: > 0 } snapshot) return;
        using var confirm = AppMessageBox.Confirmation(Text, F("Confirm", snapshot.Rows.Count(row => row.Reason == ToolRetentionReason.Eligible),
            DashboardStyle.Bytes(snapshot.Reclaimable)), T("Clean"), services.Localization["Common.Cancel"], "ConfirmToolStorageCleanup");
        if (await confirm.ShowDialog(this) != DialogResult.Yes || disposed) return;
        await WorkAsync(async token =>
        {
            var result = await services.Tools.CleanStorageAsync(snapshot, token);
            Present(result, token);
            status.Text = F("Result", DashboardStyle.Bytes(result.Removed), result.Errors);
        });
    }

    private async Task WorkAsync(Func<CancellationToken, Task> work)
    {
        if (busy || disposed) return;
        busy = true;
        SetAvailability();
        try { await work(lifetime.Token); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            services.Logger.Error("Managed tool storage action failed.", error);
            if (!disposed) status.Text = services.Localization["Error.Generic"];
        }
        finally
        {
            busy = false;
            if (!disposed) SetAvailability();
        }
    }

    private void Present(ToolStorageInventory result, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        inventory = result;
        summary.Text = F("Summary", DashboardStyle.Bytes(result.Bytes), DashboardStyle.Bytes(result.Reclaimable));
        versions.Rows.Clear();
        foreach (var row in result.Rows)
        {
            var name = row.Kind switch { ExternalToolKind.YtDlp => "yt-dlp", ExternalToolKind.Ffmpeg => "FFmpeg + FFprobe", _ => "Deno" };
            var size = row.Reason is ToolRetentionReason.Custom or ToolRetentionReason.Unsafe && row.Bytes == 0 ? "—" : DashboardStyle.Bytes(row.Bytes);
            versions.Rows.Add(name, row.Version, size, T("Reason." + row.Reason));
        }
    }

    private ToolStorageRow? Selected => inventory is { } current && versions.SelectedRowIndex is var index &&
        index >= 0 && index < current.Rows.Count ? current.Rows[index] : null;

    private void OpenStorageLocation()
    {
        if (busy || Selected is not { } row) return;
        try
        {
            if (services.Tools.GetStorageReviewDirectory(row) is not { } path)
            {
                status.Text = T("Reason.Unsafe");
                return;
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            status.Text = T("Reason.Unsafe");
        }
    }

    private void SetAvailability()
    {
        refresh.Enabled = automatic.Enabled = !busy;
        cleanup.Enabled = !busy && inventory is { Reclaimable: > 0 };
        location.Enabled = !busy && Selected?.Reason == ToolRetentionReason.Unrecognized;
        explanation.Text = Selected?.Reason == ToolRetentionReason.Unrecognized ? T("LegacyReview") : "";
        Arrange();
    }

    private void Arrange()
    {
        var width = Math.Max(1, surface.ClientSize.Width - 36);
        var line = AppTypography.TextHeight(36);
        var bottom = surface.ClientSize.Height - 16;
        var column = Math.Max(1, (width - 24) / 4);
        refresh.SetBounds(18, bottom - line, column, line);
        cleanup.SetBounds(refresh.Right + 8, refresh.Top, column, line);
        location.SetBounds(cleanup.Right + 8, refresh.Top, column, line);
        close.SetBounds(location.Right + 8, refresh.Top, column, line);
        status.SetBounds(18, refresh.Top - line * 2 - 8, width, line * 2);
        automatic.SetBounds(18, status.Top - line - 8, width, line);
        summary.SetBounds(18, 14, width, line * 2);
        var explanationHeight = string.IsNullOrEmpty(explanation.Text) ? 0 : DashboardVisual.LabelHeight(explanation, width, 3);
        explanation.SetBounds(18, automatic.Top - explanationHeight - 8, width, explanationHeight);
        versions.SetBounds(18, summary.Bottom + 6, width, Math.Max(40, explanation.Top - summary.Bottom - 12));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            lifetime.Cancel();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
