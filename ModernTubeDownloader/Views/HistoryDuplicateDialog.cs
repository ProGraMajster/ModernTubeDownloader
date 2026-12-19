using ModernFormsNext;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Views;

internal static class HistoryDuplicateDialog
{
    internal static async Task<bool> ConfirmAsync(AppServices services, Form? owner, IEnumerable<string> sources, string acceptText,
        CancellationToken token, Func<Form, IDisposable?>? registration = null,
        Func<Form, Form, Task<DialogResult>>? show = null)
    {
        if (owner is null) return true;
        var inputs = sources.Take(HistoryDuplicateGuidance.MaximumSources + 1).ToArray();
        var summary = await Task.Run(() => HistoryDuplicateGuidance.Inspect(services.History, services.Queue, inputs, token), token);
        token.ThrowIfCancellationRequested();
        if (!summary.RequiresReview) return true;
        var text = services.Localization;
        var message = new List<string>();
        if (summary.Available > 0) message.Add($"{text["HistoryLocationAudit.Present"]} · {summary.Available}");
        if (summary.Missing > 0) message.Add($"{text["MediaVerification.FileMissing"]} · {summary.Missing}");
        if (summary.Offline > 0) message.Add($"{text["Organizer.Error.DriveUnavailable"]} · {summary.Offline}");
        if (summary.Queued > 0) message.Add($"{text["Downloads.AlreadyQueued"]} · {summary.Queued}");
        if (summary.Unknown > 0) message.Add($"{text["HistoryLocationAudit.Unconfirmed"]} · {summary.Unknown}");
        if (summary.Limited) message.Add(text["HistoryLocationAudit.Incomplete"]);
        using var form = AppMessageBox.Confirmation(text["History.Title"], string.Join(Environment.NewLine, message),
            acceptText, text["Common.Cancel"], "HistoryDuplicateReview");
        using var owned = registration?.Invoke(form);
        return await (show?.Invoke(form, owner) ?? form.ShowDialog(owner)) == DialogResult.Yes && !token.IsCancellationRequested;
    }
}
