using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class DownloadsView
{
    private readonly Button addressNetwork = new DashboardButton { AccessibleAutomationId = "AddressNetwork" };
    private readonly Button ordinaryNetwork = new DashboardButton { AccessibleAutomationId = "OrdinaryNetwork" };
    private readonly Label routeSummary = AppUi.Muted();
    private bool routeLocked, ordinaryAttempt, routeDialog, jobReviewed, quickPending;
    private long reviewGeneration;
    private Discovery? discovery;
    private sealed record Discovery(string Input, YtDlpNetworkIntent Network, ToolInfo Tool, string? CustomPath,
        bool Custom, string Digest);

    private void InitializeRoute()
    {
        AppUi.Secondary(addressNetwork);
        AppUi.Secondary(ordinaryNetwork);
        addressNetwork.Click += ReviewNetwork;
        ordinaryNetwork.Click += (_, _) =>
        {
            routeLocked = false;
            InvalidateReview();
        };
        routeSummary.Multiline = true;
        routeSummary.AccessibleAutomationId = "AnalysisRoutes";
        Controls.AddRange([addressNetwork, ordinaryNetwork, routeSummary]);
    }

    private int LayoutRoute(int x, int top, int width)
    {
        addressNetwork.Visible = !SearchMode;
        ordinaryNetwork.Visible = routeSummary.Visible = routeLocked && !SearchMode;
        // Hidden route controls still contribute to the scroll canvas in both shells.
        if (!routeLocked || SearchMode)
        {
            ordinaryNetwork.SetBounds(0, 0, 0, 0);
            routeSummary.SetBounds(0, 0, 0, 0);
        }
        if (SearchMode)
        {
            addressNetwork.SetBounds(0, 0, 0, 0);
            return top;
        }
        addressNetwork.Text = addressNetwork.AccessibleName = text["Network.ForAddress"];
        ordinaryNetwork.Text = ordinaryNetwork.AccessibleName = text["Network.Ordinary"];
        addressNetwork.Enabled = !routeDialog && !quickPending && !string.IsNullOrWhiteSpace(urlInput.Text);
        var height = AppTypography.TextHeight(36);
        var first = Math.Min(width, DashboardVisual.ActionWidth(addressNetwork));
        addressNetwork.SetBounds(x, top, first, height);
        if (!routeLocked) return top + height + 6;
        var second = Math.Min(width, DashboardVisual.ActionWidth(ordinaryNetwork));
        var wrap = first + second + 10 > width;
        ordinaryNetwork.SetBounds(wrap ? x : x + first + 10, wrap ? top + height + 4 : top, second, height);
        var message = text["Network.RouteReview"];
        if (discovery?.Network is { } profile)
        {
            message = text.Get("Network.RouteSummary", profile.ProxyEndpoint!, profile.VerificationProxy ?? profile.ProxyEndpoint!,
                text[profile.DisableAutomaticXff ? "Network.XffNever" : "Network.XffDefault"]).Replace("\n", "   ·   ") +
                "\n" + text["Network.NoImportedCookies"] + "   ·   " + text["Network.NoPreview"];
        }
        routeSummary.Text = routeSummary.AccessibleName = message;
        routeSummary.SetBounds(x, ordinaryNetwork.Bottom + 3, width, DashboardVisual.LabelHeight(routeSummary, width, 6));
        return routeSummary.Bottom + 5;
    }

    private void InvalidateReview()
    {
        reviewGeneration++;
        // Never let an earlier ordinary thumbnail complete into a reviewed preview.
        ThumbnailImageBinding.For(previewImage).Clear();
        inputMode.Enabled = !routeLocked;
        discovery = null;
        jobReviewed = false;
        analyzeCancellation?.Cancel();
        analyzeCancellation = null;
        ClearAnalyzedPreview();
        UrlChanged(null, EventArgs.Empty);
        UpdateInputText();
    }

    private bool Current(Discovery review) => !disposed && ReferenceEquals(discovery, review) &&
        urlInput.Text == review.Input && services.Tools.YtDlp == review.Tool &&
        services.Settings.Current.UseCustomYtDlp == review.Custom &&
        services.Settings.Current.CustomYtDlpPath == review.CustomPath &&
        string.IsNullOrWhiteSpace(services.Settings.Current.CustomYtDlpArguments);

    private void CheckReview()
    {
        if (!disposed && discovery is { } review && !Current(review)) InvalidateReview();
    }

    private async void ReviewNetwork(object? sender, EventArgs e)
    {
        if (SearchMode || routeDialog || quickPending || FindForm() is not { } owner) return;
        var initial = discovery?.Network;
        var source = urlInput.Text;
        routeDialog = routeLocked = true;
        InvalidateReview();
        var generation = reviewGeneration;
        var launched = false;
        try
        {
            LocalRouteApproval.AnalysisSource(source, services.Settings.Current.CustomYtDlpArguments);
            using var form = new AdvancedDownloadOptionsForm(text, services.Settings.Current, null,
                new(), new(), PreferredVideoContainer.Auto, initial is null ? null : new(Workflow: new(Network: initial)),
                analysisOnly: true, ordinaryAttempt: ordinaryAttempt);
            if (await ShowAdvancedOptions(form, owner) != DialogResult.OK || disposed || generation != reviewGeneration ||
                source != urlInput.Text || form.Media?.Workflow?.Network is not { RequiresRouteReview: true } network) return;
            var settings = services.Settings.Current;
            discovery = new(source, network, services.Tools.YtDlp, settings.CustomYtDlpPath, settings.UseCustomYtDlp, "");
            routeDialog = false;
            launched = true;
            await AnalyzeAsync(review: discovery);
        }
        catch (Exception)
        {
            if (disposed || generation != reviewGeneration) return;
            SetPreviewState(PreviewState.Failed);
            feedback.Text = text["Network.RouteJob"];
        }
        finally
        {
            if (!launched) routeDialog = false;
            if (!disposed) UpdateLayout();
        }
    }

    private async Task<bool> ConfirmCurrentRouteAsync(Discovery review)
    {
        try
        {
            var digest = await services.Metadata.ReviewedRouteDigestAsync(lifetimeCancellation.Token);
            if (Current(review) && digest == review.Digest && currentMedia?.Workflow?.Network == review.Network &&
                jobReviewed) return true;
        }
        catch (Exception) { /* Refuse admission when compatibility cannot be established. */ }
        if (!disposed && ReferenceEquals(discovery, review)) InvalidateReview();
        return false;
    }
}
