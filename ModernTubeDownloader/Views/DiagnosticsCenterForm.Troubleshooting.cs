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
    internal static async Task OpenContextAsync(AppServices services, Form owner, FailureEvidence context)
    {
        using var form = new DiagnosticsCenterForm(services, context);
        await form.ShowDialog(owner);
    }

    private void AddFailure(FailureEvidence failure)
    {
        var text = services.Localization;
        var reason = failure.MessageKey is { } key && IsFailureMessageKey(key) && text.GetResources("en").ContainsKey(key)
            ? text[key]
            : failure.Category is { } category && category != DownloadFailureCategory.Unknown && Enum.IsDefined(category)
                ? text["Error.Download." + category] : T("FailureUnknown");
        var message = AppUi.Muted(reason);
        message.AccessibleAutomationId = "DiagnosticsCenterFailureReason";
        message.Multiline = true;
        Add(message, 50);

        var time = failure.Timestamp?.ToLocalTime().ToString("g", Culture) ?? "—";
        var attempt = failure.Attempt > 0 ? text.Get("Dashboard.Attempts", failure.Attempt, failure.MaximumAttempts) : "—";
        var identity = failure.Correlation is { } id ? $"{T("OperationId")} {id:D}" : T("FailureUncorrelated");
        var facts = AppUi.Muted($"{failure.Module} · {failure.Stage} · {time}\n{identity}\n{attempt}" +
            (failure.SafeHttpStatus is { } httpStatus ? $" · HTTP {httpStatus}" : "") +
            (failure.ExitCode is { } exit ? $" · {T("Code")} {exit}" : "") +
            (failure.Part is > 0 ? $" · {text["Live.CurrentPart"]} {failure.Part}" : ""));
        facts.AccessibleAutomationId = "DiagnosticsCenterFailureFacts";
        facts.Multiline = true;
        Add(facts, 74);

        Add(Button("FailureCopy", text["Diagnostics.Copy"], () => _ = WorkAsync(async token =>
        {
            await Clipboard.SetTextAsync(failure.CopySummary());
            token.ThrowIfCancellationRequested();
            status.Text = text["Diagnostics.Copied"];
        })), 34, true);
        if (failure.Correlation is not null)
        {
            Add(Button("FailureLogs", T("Related"), () => SwitchTo(Section.Logs)), 34, true);
            Add(Button("FailureExport", T("Export"), () => SwitchTo(Section.Export)), 34);
        }
    }

    private static bool IsFailureMessageKey(string key) => key.Length <= 80 &&
        (key.StartsWith("Error.Download.", StringComparison.Ordinal) || key.StartsWith("Error.AuthRefresh.", StringComparison.Ordinal) ||
         key.StartsWith("Batch.Error.", StringComparison.Ordinal) || key.StartsWith("Batch.Recovery.Reason.", StringComparison.Ordinal) ||
         key.StartsWith("Updates.", StringComparison.Ordinal) || key.StartsWith("Provisioning.", StringComparison.Ordinal) ||
         key.StartsWith("Storage.", StringComparison.Ordinal) || key is "Live.WaitEnded" or "Live.RawDataPreserved" or "Live.NoDataToSave" ||
         Enum.GetValues<DownloadOptionIssue>().Any(issue => DownloadOptionCompatibilityValidator.MessageKey(issue) == key));
}
