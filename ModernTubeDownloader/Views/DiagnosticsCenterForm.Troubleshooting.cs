using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed record QueueFailureContext(Guid Id, DownloadFailureCategory Category, int? HttpStatus,
    int Attempt, int MaximumAttempts, DateTimeOffset? CompletedAt)
{
    internal static QueueFailureContext From(DownloadQueueItem item)
    {
        var category = Enum.TryParse<DownloadFailureCategory>(item.FailureCategory, out var value) && Enum.IsDefined(value)
            ? value : DownloadFailureCategory.Unknown;
        return new(item.Id, category, item.FailureHttpStatus is >= 100 and <= 599 ? item.FailureHttpStatus : null,
            item.AttemptCount, item.MaximumAttempts, item.CompletedAt);
    }

    internal string Evidence()
    {
        var lines = new List<string> { "VOD · " + Category, $"OperationId {Id:D}" };
        if (CompletedAt is { } time) lines.Add(FormattableString.Invariant($"CompletedAt {time:O}"));
        if (Attempt > 0) lines.Add(FormattableString.Invariant($"Attempt {Attempt}/{MaximumAttempts}"));
        if (HttpStatus is { } status) lines.Add(FormattableString.Invariant($"HTTP {status}"));
        return string.Join(Environment.NewLine, lines);
    }
}

internal sealed partial class DiagnosticsCenterForm
{
    private void AddQueueFailure(QueueFailureContext failure)
    {
        var text = services.Localization;
        var reason = failure.Category == DownloadFailureCategory.Unknown
            ? T("FailureUnknown") : text["Error.Download." + failure.Category];
        var message = AppUi.Muted(reason);
        message.AccessibleAutomationId = "DiagnosticsCenterFailureReason";
        message.Multiline = true;
        Add(message, 50);

        var time = failure.CompletedAt?.ToLocalTime().ToString("g", Culture) ?? "—";
        var attempt = failure.Attempt > 0 ? text.Get("Dashboard.Attempts", failure.Attempt, failure.MaximumAttempts) : "—";
        var facts = AppUi.Muted($"{T("OperationId")} {failure.Id:D}\n{time} · {attempt}" +
            (failure.HttpStatus is { } httpStatus ? $" · HTTP {httpStatus}" : ""));
        facts.AccessibleAutomationId = "DiagnosticsCenterFailureFacts";
        facts.Multiline = true;
        Add(facts, 55);

        Add(Button("FailureCopy", text["Diagnostics.Copy"], () => _ = WorkAsync(async token =>
        {
            await Clipboard.SetTextAsync(failure.Evidence());
            token.ThrowIfCancellationRequested();
            status.Text = text["Diagnostics.Copied"];
        })), 34, true);
        Add(Button("FailureLogs", T("Related"), () => SwitchTo(Section.Logs)), 34, true);
        Add(Button("FailureExport", T("Export"), () => SwitchTo(Section.Export)), 34);
    }
}
