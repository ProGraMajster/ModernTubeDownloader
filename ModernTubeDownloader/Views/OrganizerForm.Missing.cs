using ModernFormsNext;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class OrganizerForm
{
    private async Task OpenMissingReviewAsync()
    {
        if (operation is not null || plan is not { DestinationsCurrent: true } snapshot) return;
        var operationId = Guid.NewGuid();
        MissingMediaReview? review = null;
        await RunAsync(async token => review = await services.Organizer.ReviewMissingAsync(snapshot, operationId, token), operationId);
        if (disposed || review is null || plan != snapshot || !snapshot.DestinationsCurrent) return;
        using var dialog = new OrganizerReviewForm(services, review);
        using var registration = RegisterDialog?.Invoke(dialog);
        if (await dialog.ShowDialog(this) != DialogResult.Yes || disposed || plan != snapshot || !snapshot.DestinationsCurrent) return;

        IReadOnlyList<BatchImportSession> prepared = [];
        await RunAsync(async token =>
        {
            var checkedReview = await services.Organizer.RecheckMissingAsync(snapshot, review, dialog.MissingSelection,
                dialog.AcceptedMissingUncertainty, token);
            prepared = await services.Batch.PrepareOrganizerMissingAsync(checkedReview, token);
            status.Text = services.Localization.Get("Organizer.MissingPrepared", prepared.Sum(session => session.ImportedCount), prepared.Count);
        }, operationId);
        if (prepared.Count == 0 || disposed) return;
        using var batch = new BatchImportForm(services, prepared[0],
            services.Appearance.Profile.InterfaceMode == AppInterfaceMode.ModernDashboard) { RegisterDialog = RegisterDialog };
        using var batchRegistration = RegisterDialog?.Invoke(batch);
        await batch.ShowDialog(this);
    }
}
