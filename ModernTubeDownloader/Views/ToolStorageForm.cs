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
    private readonly ListBox versions = new() { AccessibleAutomationId = "ToolStorageVersions" };
    private readonly CheckBox automatic = new() { AccessibleAutomationId = "ToolStorageAutomatic" };
    private readonly Button refresh = new DashboardButton { AccessibleAutomationId = "ToolStorageRefresh" },
        cleanup = new DashboardButton { AccessibleAutomationId = "ToolStorageCleanup" },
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
        AppUi.Input(versions);
        AppUi.BindForeground(automatic);
        summary.Multiline = status.Multiline = true;
        automatic.Text = T("Automatic");
        automatic.Checked = services.Settings.Current.AutoCleanManagedTools;
        versions.AccessibleName = T("Title");
        refresh.Text = services.Localization["Diagnostics.Center.Refresh"];
        cleanup.Text = T("Clean");
        close.Text = services.Localization["Common.Close"];
        foreach (var button in new[] { refresh, cleanup, close }) ExperienceVisual.Action(button);
        surface.Controls.AddRange([summary, versions, automatic, status, refresh, cleanup, close]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Shown += async (_, _) => await LoadAsync();
        refresh.Click += async (_, _) => await LoadAsync();
        cleanup.Click += async (_, _) => await ConfirmCleanupAsync();
        close.Click += (_, _) => Close();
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
        versions.Items.Clear();
        foreach (var row in result.Rows)
        {
            var name = row.Kind switch { ExternalToolKind.YtDlp => "yt-dlp", ExternalToolKind.Ffmpeg => "FFmpeg + FFprobe", _ => "Deno" };
            var size = row.Reason is ToolRetentionReason.Custom or ToolRetentionReason.Unsafe && row.Bytes == 0 ? "—" : DashboardStyle.Bytes(row.Bytes);
            versions.Items.Add($"{name} · {row.Version} · {size} · {T("Reason." + row.Reason)}");
        }
    }

    private void SetAvailability()
    {
        refresh.Enabled = automatic.Enabled = !busy;
        cleanup.Enabled = !busy && inventory is { Reclaimable: > 0 };
    }

    private void Arrange()
    {
        var width = Math.Max(1, surface.ClientSize.Width - 36);
        var line = AppTypography.TextHeight(36);
        var bottom = surface.ClientSize.Height - 16;
        var column = Math.Max(1, (width - 16) / 3);
        refresh.SetBounds(18, bottom - line, column, line);
        cleanup.SetBounds(refresh.Right + 8, refresh.Top, column, line);
        close.SetBounds(cleanup.Right + 8, refresh.Top, column, line);
        status.SetBounds(18, refresh.Top - line * 2 - 8, width, line * 2);
        automatic.SetBounds(18, status.Top - line - 8, width, line);
        summary.SetBounds(18, 14, width, line * 2);
        versions.SetBounds(18, summary.Bottom + 8, width, Math.Max(40, automatic.Top - summary.Bottom - 16));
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
