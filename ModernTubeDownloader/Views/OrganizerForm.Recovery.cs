using ModernFormsNext;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Views;

internal sealed partial class OrganizerForm
{
    private async Task ReviewRecoveryBatchAsync()
    {
        IReadOnlyList<OrganizerRecoveryItem>? review = null;
        await RunAsync(async token => review = await services.Organizer.ReviewRecoveryAsync(token));
        if (disposed || closeRequested || review is null) return;

        var text = services.Localization;
        if (review.Count == 0)
        {
            ShowRecoveryItems([]);
            status.Text = text["Organizer.Recovery.None"];
            return;
        }
        var ready = review.Where(item => item.Disposition == OrganizerRecoveryDisposition.Ready).ToArray();
        var conflicts = review.Count(item => item.Disposition == OrganizerRecoveryDisposition.Conflict);
        var unavailable = review.Count(item => item.Disposition == OrganizerRecoveryDisposition.Unavailable);
        var manual = review.Count - ready.Length - conflicts - unavailable;
        var summary = text.Get("Organizer.Recovery.Summary", ready.Length, ready.Sum(item => item.Moves), conflicts, unavailable, manual);
        ShowRecoveryItems(review);
        if (ready.Length == 0) { status.Text = summary; return; }

        using var confirm = AppMessageBox.Confirmation(text["Organizer.Recovery.ReviewAll"], summary + Environment.NewLine +
            text["Organizer.Recovery.Confirm"], text["Organizer.Recovery.RecoverApproved"], text["Common.Cancel"], "OrganizerConfirmBatchRecovery");
        using var registration = RegisterDialog?.Invoke(confirm);
        if (await confirm.ShowDialog(this) != DialogResult.Yes || disposed) return;

        IReadOnlyList<OrganizerRecoveryItem>? results = null;
        await RunAsync(async token =>
        {
            InvalidatePlan();
            try { results = await services.Organizer.RecoverReviewedAsync(ready, token); }
            finally { if (!closeRequested) await RefreshJournalsAsync(CancellationToken.None); }
        });
        if (disposed || results is null) return;
        var recovered = results.Count(item => item.Disposition == OrganizerRecoveryDisposition.Recovered);
        status.Text = text.Get("Organizer.Recovery.Result", recovered, results.Count - recovered);
        ShowRecoveryItems(review.Where(item => item.Disposition != OrganizerRecoveryDisposition.Ready).Concat(results));
    }

    private void ShowRecoveryItems(IEnumerable<OrganizerRecoveryItem> items)
    {
        var text = services.Localization;
        detailHeading.Text = text["Organizer.Recovery.ReviewAll"];
        details.Text = string.Join(Environment.NewLine, items.Select(item =>
            (item.Id == Guid.Empty ? "" : $"{item.Id:N} · ") +
            (item.Reason is { } reason ? text[reason] : text["Organizer.Recovery." + item.Disposition])));
    }
}
