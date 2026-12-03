using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed record QueueFailureContext(Guid Id, DownloadFailureCategory Category, int? HttpStatus,
    int Attempt, int MaximumAttempts, DateTimeOffset? CompletedAt, string? MessageKey)
{
    internal static QueueFailureContext From(DownloadQueueItem item)
    {
        var category = Enum.TryParse<DownloadFailureCategory>(item.FailureCategory, out var value) && Enum.IsDefined(value) &&
            string.Equals(item.FailureCategory, value.ToString(), StringComparison.Ordinal)
            ? value : DownloadFailureCategory.Unknown;
        var key = item.FailureMessageKey;
        if (key is not { Length: > 0 and <= 64 } ||
            !(category == DownloadFailureCategory.Authentication && key.StartsWith("Error.AuthRefresh.", StringComparison.Ordinal) ||
              category == DownloadFailureCategory.Unsupported && Enum.GetValues<DownloadOptionIssue>()
                  .Any(issue => DownloadOptionCompatibilityValidator.MessageKey(issue) == key)))
            key = null;
        return new(item.Id, category, item.FailureHttpStatus is >= 100 and <= 599 ? item.FailureHttpStatus : null,
            item.AttemptCount, item.MaximumAttempts, item.CompletedAt, key);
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
        var reason = failure.MessageKey is { } key && text.GetResources("en").ContainsKey(key)
            ? text[key]
            : failure.Category == DownloadFailureCategory.Unknown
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
