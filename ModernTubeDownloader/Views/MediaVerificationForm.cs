using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class MediaVerificationForm : Form
{
    private readonly AppServices services;
    private readonly DownloadHistoryEntry row;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly Label explanation = AppUi.Muted(), result = AppUi.Muted();
    private readonly CheckBox automatic = new() { AccessibleAutomationId = "MediaVerifyAutomatic" };
    private readonly Button verify = new() { AccessibleAutomationId = "MediaVerifyStart" };
    private readonly Button close = new() { AccessibleAutomationId = "MediaVerifyClose" };
    private readonly CancellationTokenSource lifetime = new();
    private bool running, saving, disposed;

    internal MediaVerificationForm(AppServices services, DownloadHistoryEntry row)
    {
        this.services = services;
        this.row = row;
        Text = T("Verify");
        Size = new(680, 420);
        MinimumSize = new(510, 360);
        AccessibilityObject.AutomationId = "MediaVerificationWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        explanation.Multiline = result.Multiline = true;
        explanation.Text = T("Scope");
        result.AccessibleAutomationId = "MediaVerifyResult";
        automatic.Text = T("Automatic");
        automatic.Checked = services.Settings.Current.AutoVerifyCompletedMedia;
        automatic.Enabled = !services.Settings.LoadFailed;
        AppUi.BindForeground(automatic);
        AppUi.BindBackground(automatic);
        verify.Text = T("Verify");
        close.Text = services.Localization["Common.Close"];
        AppUi.Primary(verify);
        AppUi.Secondary(close);
        surface.Controls.AddRange([explanation, result, automatic, verify, close]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        verify.Click += async (_, _) => await VerifyAsync();
        close.Click += (_, _) => Close();
        automatic.CheckedChanged += async (_, _) => await SaveAutomaticAsync();
        Present(row.Verification);
    }

    private string T(string suffix) => services.Localization["MediaVerification." + suffix];

    private void Present(MediaVerification? summary)
    {
        if (summary is null || summary.Status == MediaVerificationStatus.NotChecked) { result.Text = T("NotChecked"); return; }
        var date = summary.VerifiedAt.ToLocalTime().ToString("g", services.Localization.Culture);
        var code = T(summary.Code.ToString());
        var facts = new List<string> { T(summary.Status.ToString()), code, date };
        if (summary.ToolVersion is { } version) facts.Add("FFprobe " + version);
        if (summary.ExitCode is { } exit) facts.Add(services.Localization.Get("MediaVerification.ExitCode", exit));
        if (summary.DurationSeconds is { } seconds)
            facts.Add(services.Localization.Get("MediaVerification.Duration", seconds));
        if (summary.HasAudio || summary.HasVideo)
        {
            var streams = new[] { summary.HasAudio ? services.Localization["Dashboard.Audio"] : null,
                summary.HasVideo ? services.Localization["Dashboard.Video"] : null };
            facts.Add(string.Join(" · ", streams.OfType<string>()));
        }
        result.Text = string.Join(Environment.NewLine, facts);
    }

    private async Task VerifyAsync()
    {
        if (running || disposed) return;
        running = true;
        verify.Enabled = false;
        result.Text = T("Checking");
        try
        {
            var summary = await services.MediaVerification.VerifyAsync(row, lifetime.Token);
            if (disposed) return;
            if (summary is null) result.Text = T("FileChanged");
            else Present(summary);
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception error)
        {
            if (!disposed) result.Text = T("SaveFailed");
            services.Logger.Error("Media verification could not save its result.", error);
        }
        finally
        {
            running = false;
            if (!disposed) verify.Enabled = true;
        }
    }

    private async Task SaveAutomaticAsync()
    {
        if (saving || disposed) return;
        saving = true;
        automatic.Enabled = false;
        var previous = services.Settings.Current.AutoVerifyCompletedMedia;
        try
        {
            services.Settings.Current.AutoVerifyCompletedMedia = automatic.Checked;
            await services.Settings.SaveAsync();
        }
        catch (Exception error)
        {
            services.Settings.Current.AutoVerifyCompletedMedia = previous;
            if (!disposed) { automatic.Checked = previous; result.Text = T("SaveFailed"); }
            services.Logger.Error("Automatic media verification preference could not be saved.", error);
        }
        finally
        {
            saving = false;
            if (!disposed) automatic.Enabled = true;
        }
    }

    private void Arrange()
    {
        var width = Math.Max(1, surface.Width - 40);
        var rowHeight = AppTypography.TextHeight(36);
        explanation.SetBounds(20, 14, width, AppTypography.TextHeight(55));
        var actionsTop = Math.Max(explanation.Bottom + rowHeight, surface.Height - rowHeight - 14);
        automatic.SetBounds(20, actionsTop - rowHeight - 6, width, rowHeight);
        result.SetBounds(20, explanation.Bottom + 8, width, Math.Max(1, automatic.Top - explanation.Bottom - 14));
        verify.SetBounds(20, actionsTop, DashboardVisual.ActionWidth(verify), rowHeight);
        close.SetBounds(verify.Right + 8, actionsTop, DashboardVisual.ActionWidth(close), rowHeight);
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
