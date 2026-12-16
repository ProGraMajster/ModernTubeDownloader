using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class BatchSearchForm : Form
{
    private readonly AppServices services;
    private readonly TextBox queries = new AppThemeTextBox { MultiLine = true, ScrollBars = ScrollBars.Vertical, AccessibleAutomationId = "BatchSearchQueries" };
    private readonly Label guidance = AppUi.Muted(), status = AppUi.Muted();
    private readonly Button search = new DashboardButton { AccessibleAutomationId = "BatchSearchExecute" };
    private readonly Button cancel = new DashboardButton { AccessibleAutomationId = "BatchSearchCancel" };
    private readonly PlaylistPreviewControl preview;
    private CancellationTokenSource? active;
    private bool closed;

    internal BatchSearchForm(AppServices services, string quality, PreferredVideoContainer container, string archiveName)
    {
        this.services = services;
        var text = services.Localization;
        Text = text["Discovery.Batch"];
        AccessibilityObject.AutomationId = "BatchSearchWindow";
        Size = new(920, 740);
        MinimumSize = new(690, 615);
        AppBranding.Apply(this);
        AppUi.Input(queries);
        AppUi.Primary(search);
        AppUi.Secondary(cancel);
        guidance.Multiline = true;
        guidance.Text = text.Get("Discovery.ProviderLimit", LocalVodSearch.ResultLimit) + " · " +
            text.Get("Discovery.BatchHint", LocalVodSearch.BatchLimit);
        queries.AccessibleName = text["Discovery.Batch"];
        search.Text = text["Discovery.Search"];
        cancel.Text = text["Common.Cancel"];
        preview = new(text, services.Thumbnails) { Visible = false };
        preview.AddRequested += (_, _) =>
        {
            if (Approved is not null || preview.Selection is not { IsSearch: true } selected ||
                !preview.Visible || active is not null || selected.SelectedCount == 0) return;
            Approved = selected;
            DialogResult = DialogResult.Yes;
        };
        queries.TextChanged += (_, _) => { active?.Cancel(); preview.Visible = false; status.Text = ""; };
        search.Click += async (_, _) => await SearchAsync(quality, container, archiveName);
        cancel.Click += (_, _) =>
        {
            if (active is { IsCancellationRequested: false } request) request.Cancel();
            else DialogResult = DialogResult.Cancel;
        };
        Controls.AddRange([guidance, queries, search, cancel, status, preview]);
        SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    internal PlaylistSelection? Approved { get; private set; }
    internal QualityPreset SelectedQuality => preview.SelectedPreset;
    internal PreferredVideoContainer SelectedContainer => preview.SelectedContainer;

    private async Task SearchAsync(string quality, PreferredVideoContainer container, string archiveName)
    {
        active?.Cancel();
        using var request = new CancellationTokenSource();
        active = request;
        preview.Visible = false;
        status.Text = services.Localization["Downloads.AnalyzingTitle"];
        try
        {
            var results = await services.LocalSearch.SearchBatchAsync(queries.Text, request.Token);
            if (closed || !ReferenceEquals(active, request) || request.IsCancellationRequested) return;
            var matches = await services.Archives.FindYoutubeIdsAsync(archiveName, results.Entries.Select(row => row.Id), request.Token);
            if (closed || !ReferenceEquals(active, request) || request.IsCancellationRequested) return;
            preview.ShowPlaylist(results, quality, container, isSearch: true);
            await preview.ApplyScopeAsync(null, services.Queue.Snapshot().Select(row => row.SourceUrl),
                services.History.Snapshot().Select(row => row.SourceUrl));
            if (closed || !ReferenceEquals(active, request) || request.IsCancellationRequested) return;
            preview.SetArchiveMatches(matches);
            status.Text = results.EntryCount == 0 ? services.Localization["Discovery.NoResults"] : "";
            preview.Visible = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!closed && ReferenceEquals(active, request)) status.Text = services.Localization["Downloads.AnalysisCancelled"];
        }
        catch (Exception error) when (error is ArgumentException or IOException or TimeoutException or InvalidOperationException)
        {
            if (!closed && ReferenceEquals(active, request))
                status.Text = services.Localization[error.Message.StartsWith("Discovery.", StringComparison.Ordinal)
                    ? error.Message : "Discovery.InvalidResult"];
        }
        finally { if (ReferenceEquals(active, request)) active = null; }
    }

    private void Arrange()
    {
        var width = ClientSize.Width - 32;
        guidance.SetBounds(16, 10, width, AppTypography.TextHeight(52));
        queries.SetBounds(16, guidance.Bottom + 4, width, AppTypography.TextHeight(100));
        var top = queries.Bottom + 8;
        search.SetBounds(16, top, 132, 34);
        cancel.SetBounds(156, top, 132, 34);
        status.SetBounds(300, top, Math.Max(0, width - 284), 34);
        preview.SetBounds(16, search.Bottom + 8, width, Math.Max(0, ClientSize.Height - search.Bottom - 24));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { closed = true; active?.Cancel(); }
        base.Dispose(disposing);
    }
}
