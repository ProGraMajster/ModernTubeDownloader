using System.Globalization;
using System.Text.RegularExpressions;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpSelectionIntent(string? Items = null, long? MinBytes = null, long? MaxBytes = null,
    string? Date = null, string? DateAfter = null, string? DateBefore = null, string? Match = null,
    string? BreakMatch = null, int? AgeLimit = null, int? MaxAccepted = null, int? StopAfterErrors = null,
    bool Randomize = false, bool? Lazy = null, bool? AbortOnError = null, DateOnly? ReferenceDate = null, bool? BreakPerInput = null);

public enum SelectionDisposition { OutsideScope, Accepted, Unavailable, Rejected, Unknown, Break, Limit }
public sealed record PlaylistSelectionResult(IReadOnlyList<int> Accepted, IReadOnlyList<SelectionDisposition> Outcomes,
    bool Partial, bool StoppedByFilter = false);

public static partial class YtDlpSelectionPolicy
{
    public const int Limit = 50_000;
    private static readonly IReadOnlySet<string> Fields = new HashSet<string>(StringComparer.Ordinal)
        { "duration", "filesize", "age_limit", "upload_date", "title", "channel", "uploader", "id", "availability" };

    public static bool OwnsOption(string name) => name is "--playlist-items" or "--min-filesize" or "--max-filesize" or
        "--date" or "--dateafter" or "--datebefore" or "--match-filters" or "--no-match-filters" or
        "--break-match-filters" or "--no-break-match-filters" or "--age-limit" or "--max-downloads" or
        "--skip-playlist-after-errors" or "--playlist-random" or "--lazy-playlist" or "--no-lazy-playlist" or
        "--abort-on-error" or "--no-abort-on-error";

    public static YtDlpSelectionIntent? Freeze(YtDlpSelectionIntent? intent, DateOnly? reference = null)
    {
        if (intent is null || intent == new YtDlpSelectionIntent()) return null;
        if (intent is { MinBytes: <= 0 } or { MaxBytes: <= 0 } or { AgeLimit: < 0 or > 120 } or
            { MaxAccepted: < 1 or > Limit } or { StopAfterErrors: < 1 or > 100 } ||
            intent.MinBytes > intent.MaxBytes || intent.Date is not null && (intent.DateAfter is not null || intent.DateBefore is not null))
            throw new ArgumentException("Selection.Invalid");
        if (intent.Items is { } items) ParseItems(items);
        ParseFilters(intent.Match);
        ParseFilters(intent.BreakMatch);
        var anchor = intent.ReferenceDate ?? reference;
        var dates = new[] { intent.Date, intent.DateAfter, intent.DateBefore };
        foreach (var date in dates.OfType<string>()) ReadDate(date, anchor);
        if (intent.DateAfter is { } after && intent.DateBefore is { } before && ReadDate(after, anchor) > ReadDate(before, anchor))
            throw new ArgumentException("Selection.Invalid");
        return intent with { ReferenceDate = dates.Any(value => value?.StartsWith("today", StringComparison.Ordinal) == true) ? anchor : null };
    }

    // Both the full evaluation and the interactive preview use the same order and entry rules.
    // A missing break-filter fact is an Unknown that also stops further admissions.
    internal static (int[] Order, bool Partial, Func<PlaylistEntry, (SelectionDisposition Outcome, bool Stops)> Inspect)
        Prepare(int count, YtDlpSelectionIntent intent, bool partial)
    {
        intent = Freeze(intent) ?? new();
        var filters = ParseFilters(intent.Match);
        var stop = ParseFilters(intent.BreakMatch);
        if (intent.Lazy == true && count > 200) partial = true;
        var order = Expand(intent.Lazy == true ? Math.Min(200, count) : count, intent.Items, partial);
        if (intent.Randomize) Random.Shared.Shuffle(order.AsSpan());
        return (order, partial, Inspect);

        (SelectionDisposition, bool) Inspect(PlaylistEntry entry)
        {
            if (!entry.IsAvailable) return (SelectionDisposition.Unavailable, false);
            var values = new Facts(entry.Id, entry.Title, entry.Channel, entry.Uploader, entry.Availability, entry.DurationSeconds,
                entry.Bytes, entry.UploadDate, entry.AgeLimit);
            return EvaluateFilters(stop, values) switch
            {
                true => (EvaluateFacts(intent, values, filters), false),
                false => (SelectionDisposition.Break, true),
                null => (SelectionDisposition.Unknown, true)
            };
        }
    }

    public static PlaylistSelectionResult Evaluate(IReadOnlyList<PlaylistEntry> entries, YtDlpSelectionIntent intent,
        bool partial, IReadOnlySet<int>? selected = null, CancellationToken token = default)
    {
        var plan = Prepare(entries.Count, intent, partial);
        var outcomes = new SelectionDisposition[entries.Count];
        var admitted = new List<int>();
        var halted = false;
        var index = 0;
        foreach (var ordinal in plan.Order)
        {
            if ((index++ & 255) == 0) token.ThrowIfCancellationRequested();
            var entry = entries[ordinal];
            if (selected is not null && !selected.Contains(ordinal)) continue;
            if (halted) { outcomes[ordinal] = SelectionDisposition.Break; continue; }
            if (admitted.Count == intent.MaxAccepted) { outcomes[ordinal] = SelectionDisposition.Limit; continue; }
            (outcomes[ordinal], halted) = plan.Inspect(entry);
            if (outcomes[ordinal] == SelectionDisposition.Accepted) admitted.Add(ordinal);
        }
        return new(admitted, outcomes, plan.Partial, halted);
    }

    public static SelectionDisposition EvaluateVideo(VideoMetadata metadata, YtDlpSelectionIntent intent)
    {
        var facts = new Facts(metadata.Id, metadata.Title, metadata.Channel, metadata.Uploader, metadata.Availability,
            metadata.DurationSeconds, metadata.FileSize, metadata.UploadDate, metadata.AgeLimit);
        var stop = EvaluateFilters(ParseFilters(intent.BreakMatch), facts);
        return stop is true ? EvaluateFacts(intent, facts, ParseFilters(intent.Match)) :
            stop is false ? SelectionDisposition.Break : SelectionDisposition.Unknown;
    }

    private static SelectionDisposition EvaluateFacts(YtDlpSelectionIntent intent, Facts facts, string[][] filters)
    {
        if (facts.Bytes is { } size && (size < intent.MinBytes || size > intent.MaxBytes) || facts.Age is { } age && age > intent.AgeLimit)
            return SelectionDisposition.Rejected;
        if (facts.Bytes is null && (intent.MinBytes is not null || intent.MaxBytes is not null) ||
            facts.Age is null && intent.AgeLimit is not null) return SelectionDisposition.Unknown;
        if (intent is { Date: not null } or { DateBefore: not null } or { DateAfter: not null })
        {
            if (!DateOnly.TryParseExact(facts.Date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var actual))
                return SelectionDisposition.Unknown;
            if (intent.Date is { } exact && actual != ReadDate(exact, intent.ReferenceDate) ||
                intent.DateBefore is { } before && actual > ReadDate(before, intent.ReferenceDate) ||
                intent.DateAfter is { } after && actual < ReadDate(after, intent.ReferenceDate)) return SelectionDisposition.Rejected;
        }
        return EvaluateFilters(filters, facts) switch
        { true => SelectionDisposition.Accepted, false => SelectionDisposition.Rejected, null => SelectionDisposition.Unknown };
    }

    private static int[] Expand(int size, string? expression, bool partial)
    {
        if (expression is null) return Enumerable.Range(0, size).ToArray();
        var output = new List<int>();
        var seen = new HashSet<int>();
        foreach (var entry in ParseItems(expression))
        {
            var reverse = entry.Step < 0;
            if (partial && (entry.Start < 0 || entry.End < 0 || reverse && entry.Start is null))
                throw new ArgumentException("Selection.Incomplete");
            int Normalize(int? value, int fallback) => value is { } index ? index < 0 ? size + index : index - 1 : fallback;
            var start = Normalize(entry.Start, reverse ? size - 1 : 0);
            var end = Normalize(entry.End, reverse ? 0 : size - 1);
            if (entry.Single && (start < 0 || start >= size)) continue;
            start = reverse ? Math.Min(start, size - 1) : Math.Max(start, 0);
            end = reverse ? Math.Max(end, 0) : Math.Min(end, size - 1);
            for (var index = start; index >= 0 && index < size && (reverse ? index >= end : index <= end); index += entry.Step)
                if (seen.Add(index)) output.Add(index);
        }
        return [.. output];
    }

    private static (int? Start, int? End, int Step, bool Single)[] ParseItems(string expression)
    {
        var tokens = expression.Split(',', StringSplitOptions.TrimEntries);
        if (expression.Length > 512 || tokens.Length > 32) throw new ArgumentException("Selection.Invalid");
        return tokens.Select(token =>
        {
            var match = Item().Match(token);
            if (!match.Success) throw new ArgumentException("Selection.Invalid");
            int? Read(int group)
            {
                if (!match.Groups[group].Success || match.Groups[group].Value.Length == 0) return null;
                var index = int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
                return index != 0 && Math.Abs(index) <= Limit ? index : throw new ArgumentException("Selection.Invalid");
            }
            if (Read(1) is { } single) return ((int?)single, (int?)single, 1, true);
            return (Read(2), Read(3), Read(4) ?? 1, false);
        }).ToArray();
    }

    private static DateOnly ReadDate(string text, DateOnly? anchor)
    {
        if (DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
        var relative = RelativeDate().Match(text);
        if (relative.Success && anchor is { } basis)
        {
            var days = relative.Groups[1].Success ? int.Parse(relative.Groups[1].ValueSpan, CultureInfo.InvariantCulture) : 0;
            try { return basis.AddDays(days); }
            catch (ArgumentOutOfRangeException) { }
        }
        throw new ArgumentException("Selection.Invalid");
    }

    private static string[][] ParseFilters(string? expression)
    {
        if (expression is null or "off") return [];
        var branches = expression.Split('|', StringSplitOptions.TrimEntries);
        if (expression.Length > 512 || branches.Length > 8) throw new ArgumentException("Selection.Invalid");
        return branches.Select(branch =>
        {
            var conditions = branch.Split('&', StringSplitOptions.TrimEntries);
            if (conditions.Length > 8) throw new ArgumentException("Selection.Invalid");
            foreach (var condition in conditions)
            {
                var match = Filter().Match(condition);
                if (!match.Success || !Fields.Contains(match.Groups[1].Value) || match.Groups[4].Value.Trim().Length == 0 ||
                    match.Groups[4].Value.Any(char.IsControl)) throw new ArgumentException("Selection.Invalid");
                var field = match.Groups[1].Value;
                var op = match.Groups[3].Value;
                if (field is "duration" or "filesize" or "age_limit" or "upload_date" &&
                    (op == "~" || !decimal.TryParse(match.Groups[4].Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)) ||
                    field is not ("duration" or "filesize" or "age_limit" or "upload_date") && op is not ("=" or "!=" or "~"))
                    throw new ArgumentException("Selection.Invalid");
            }
            return conditions;
        }).ToArray();
    }

    private static bool? EvaluateFilters(string[][] filters, Facts facts)
    {
        if (filters.Length == 0) return true;
        var unknown = false;
        foreach (var branch in filters)
        {
            var missing = false;
            var accepted = true;
            foreach (var condition in branch)
            {
                var match = Filter().Match(condition);
                var field = match.Groups[1].Value;
                var op = match.Groups[3].Value;
                var target = match.Groups[4].Value.Trim();
                var value = facts.Get(field);
                if (value is null) { missing |= !match.Groups[2].Success; continue; }
                var compare = field is "duration" or "filesize" or "age_limit" or "upload_date" &&
                    decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                    ? number.CompareTo(decimal.Parse(target, CultureInfo.InvariantCulture)) : string.Compare(value, target, StringComparison.OrdinalIgnoreCase);
                accepted = op switch { "=" => compare == 0, "!=" => compare != 0, "<" => compare < 0, "<=" => compare <= 0,
                    ">" => compare > 0, ">=" => compare >= 0, _ => value.Contains(target, StringComparison.OrdinalIgnoreCase) };
                if (!accepted) break;
            }
            if (accepted && !missing) return true;
            unknown |= accepted && missing;
        }
        return unknown ? null : false;
    }

    private sealed record Facts(string Id, string Title, string? Channel, string? Uploader, string? Availability,
        double? Duration, long? Bytes, string? Date, int? Age)
    {
        internal string? Get(string name) => name switch
        {
            "id" => Id, "title" => Title, "channel" => Channel, "uploader" => Uploader, "availability" => Availability,
            "duration" => Duration?.ToString("0.######", CultureInfo.InvariantCulture), "filesize" => Bytes?.ToString(CultureInfo.InvariantCulture),
            "upload_date" => Date, "age_limit" => Age?.ToString(CultureInfo.InvariantCulture), _ => null
        };
    }

    [GeneratedRegex(@"\A(?:([-+]?\d{1,5})|([-+]?\d{1,5})?:([-+]?\d{1,5})?(?::([-+]?\d{1,5}))?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Item();
    [GeneratedRegex(@"\Atoday(?:([+-]\d{1,4})days?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex RelativeDate();
    [GeneratedRegex(@"\A([a-z_]+)(\?)?\s*(<=|>=|!=|=|<|>|~)\s*(.+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Filter();
}
