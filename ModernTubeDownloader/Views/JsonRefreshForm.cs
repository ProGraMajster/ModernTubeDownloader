using System.Security.Cryptography;
using System.Text;
using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using RefreshService = ModernTubeDownloader.Services.DownloadArtifactPublisher.JsonRefresh;

namespace ModernTubeDownloader.Views;

internal sealed class JsonRefreshForm : Form
{
    private readonly AppServices services;
    private readonly Guid id;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly AppScrollPanel scroll = new() { AutoScroll = true };
    private readonly Label scope = AppUi.Muted(), result = AppUi.Muted();
    private readonly TextBox name = new AppThemeTextBox { ReadOnly = true, AccessibleAutomationId = "RefreshFile" };
    private readonly Button verify = new() { AccessibleAutomationId = "RefreshVerify" };
    private readonly Button action = new() { AccessibleAutomationId = "RefreshAction" };
    private readonly Button close = new() { AccessibleAutomationId = "RefreshCancel" };
    private readonly CancellationTokenSource lifetime = new();
    private RefreshService.Review? review;
    private bool disposed, busy;

    internal JsonRefreshForm(AppServices app, DownloadQueueItem job)
    {
        services = app;
        id = job.Id;
        Text = app.Localization.Get("Queue.DetailsTitle", job.Title);
        Size = new(740, 600);
        MinimumSize = new(520, 440);
        AccessibilityObject.AutomationId = "JsonRefreshWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        AppUi.BindBackground(scroll);
        AppUi.Input(name);
        name.Text = System.IO.Path.GetFileName(job.Artifacts?.FirstOrDefault(a => a.Kind == DownloadArtifactKind.Metadata)?.Path) ?? "";
        name.AccessibleName = name.Text;
        scope.Multiline = result.Multiline = true;
        scope.AccessibleAutomationId = "RefreshScope";
        result.AccessibleAutomationId = "RefreshResult";
        scope.Text = T("Search") + "\n" + T(YtDlpJobOptions.MediaForEditing(job)?.Output?.Comments == true ? "With" : "Without")
            + "\n" + T("Warning");
        result.Text = (job.StatusMessageKey is { } key ? app.Localization[key] : job.StatusMessage) + "\n" +
            DownloadsView.CompletedMediaDetails(job, app.Localization);
        action.Text = T("Action");
        close.Text = app.Localization["Common.Cancel"];
        verify.Text = app.Localization["MediaVerification.Verify"];
        verify.Visible = app.History.Find(id) is { } row && row.FinalPath == job.FinalFile && MediaVerificationService.Eligible(row);
        AppUi.Primary(action);
        AppUi.Secondary(close);
        AppUi.Secondary(verify);
        scroll.Controls.AddRange([scope, result]);
        surface.Controls.AddRange([name, scroll, verify, action, close]);
        Controls.Add(surface);
        action.Click += async (_, _) => await RunAsync();
        close.Click += (_, _) => { lifetime.Cancel(); Close(); };
        verify.Click += async (_, _) =>
        {
            if (services.History.Find(id) is not { } current) return;
            using var form = new MediaVerificationForm(services, current);
            await form.ShowDialog(this);
        };
        surface.SizeChanged += (_, _) => Arrange();
        AppTypography.RegisterLayout(surface, Arrange);
    }

    private string T(string key) => services.Localization["Refresh." + key];

    private async Task RunAsync()
    {
        if (busy || disposed) return;
        busy = true;
        action.Enabled = verify.Enabled = false;
        result.Text = T("Checking");
        var token = lifetime.Token;
        Arrange();
        try
        {
            if (review is null)
            {
                await services.RefreshRecovery.WaitAsync(token);
                var value = await services.RefreshJson.PreviewAsync(id, token);
                if (disposed) return;
                Present(value);
                return;
            }
            close.Enabled = false;
            await services.RefreshJson.CommitAsync(review, token);
            if (!disposed) Finish(T("Done"));
        }
        catch (OperationCanceledException)
        {
            if (!disposed) Finish(T("Incomplete"));
        }
        catch (Exception error) when (RefreshService.IsRecoverable(error) || error is TimeoutException)
        {
            if (disposed) return;
            var key = error.Message switch
            {
                "Refresh.Legacy" or "Refresh.Changed" or "Refresh.Incomplete" or "Refresh.Scope" or
                    "Refresh.Pending" or "Refresh.Identity" => error.Message,
                _ when error is System.Text.Json.JsonException or ExternalProcessException or TimeoutException => "Refresh.Incomplete",
                _ => "Refresh.Blocked"
            };
            Finish(services.Localization[key]);
        }
        finally
        {
            busy = false;
            if (!disposed) { close.Enabled = true; Arrange(); }
        }
    }

    internal void Present(RefreshService.Review value)
    {
        if (value.Unchanged) { Finish(T("Same")); return; }
        review = value;
        name.Text = value.Name;
        string Fields(string[] keys) => keys.Length == 0 ? "—" : string.Join(", ", keys);
        result.Text = services.Localization.Get("Refresh.Diff", value.OldCount?.ToString() ?? "—",
            value.NewCount?.ToString() ?? "—", Fields(value.Changes), Fields(value.Removed), value.RemovedComments);
        // Show only the size and fingerprint of the exact UTF-8 bytes offered for
        // replacement. Never echo response text, credentials, or comment content.
        var payload = Encoding.UTF8.GetBytes(value.Json);
        var hash = Convert.ToHexStringLower(SHA256.HashData(payload));
        result.Text += $"\nJSON · {payload.Length:N0} B · SHA-256\n" + string.Join(" ", hash.Chunk(8).Select(chars => new string(chars)));
        action.Text = T("Confirm");
        action.Enabled = true;
        Arrange();
    }

    private void Finish(string message)
    {
        review = null;
        result.Text = message;
        close.Text = services.Localization["Common.Close"];
        action.Enabled = false;
        Arrange();
    }

    private void Arrange()
    {
        var width = Math.Max(1, surface.Width - 40);
        var line = AppTypography.TextHeight(40);
        name.SetBounds(20, 14, width, line);
        var y = surface.Height - line - 16;
        var half = (width - 10) / 2;
        close.SetBounds(20 + half + 10, y, half, line);
        action.SetBounds(20, y, half, line);
        if (verify.Visible) { y -= line + 8; verify.SetBounds(20, y, width, line); }
        scroll.SetBounds(20, name.Bottom + 8, width, Math.Max(1, y - name.Bottom - 20));
        var inner = Math.Max(1, width - 32);
        var o = scroll.DisplayRectangle.Location;
        scope.SetBounds(o.X, o.Y, inner, HeightFor(scope));
        result.SetBounds(o.X, scope.Bottom + 14, inner, HeightFor(result));
        int HeightFor(Label label) => (int)Math.Ceiling(TextMeasurer.MeasureText(
            label.Text, label.CurrentStyle.GetFont(), label.CurrentStyle.GetFontSize(),
            new System.Drawing.Size(inner, int.MaxValue), AppTypography.TextStyle(label)).Height) + 10;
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
