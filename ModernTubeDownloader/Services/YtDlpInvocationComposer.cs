using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Services;

internal sealed record YtDlpSubtitleInvocation(YtDlpJobSnapshot Snapshot, string? Format);
internal sealed record YtDlpMediaInvocation(YtDlpMediaIntent Intent, YtDlpConfigurationLevel Level, string? MtdFormat,
    string? TransferWorkspace = null);

internal static class YtDlpInvocationComposer
{
    internal static IReadOnlyList<string> Compose(IEnumerable<string> prefix, string? legacyArguments,
        IEnumerable<string> suffix, string sourceUrl)
    {
        return [.. prefix, .. CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(legacyArguments),
            .. suffix, "--", sourceUrl];
    }

    internal static IReadOnlyList<string> SubtitleArguments(YtDlpSubtitleInvocation request,
        YtDlpRuntimeEvidence runtime, YtDlpToolRequirement available)
    {
        var result = YtDlpSubtitlePolicy.Resolve(request.Snapshot, runtime.Identity, available, request.Format);
        if (result.Snapshot is not { Operation.Operation: YtDlpOperation.Subtitles } effective)
            throw new YtDlpJobOptionException(result.Issues.Any(issue => issue.Issue == YtDlpOptionIssue.ToolUnavailable)
                ? YtDlpJobOptionError.ComponentsUnavailable : YtDlpJobOptionError.SnapshotUnsupported);

        var tokens = new List<string>();
        foreach (var option in effective.Options)
        {
            // Embedding is an artifact-publication decision. The Windows FFmpeg adapter
            // already owns that operation after verification of the downloaded sidecars.
            if (option.Name is "--embed-subs" or "--no-embed-subs") continue;
            // Baseline compatibility omits negative switches as the previous builder did.
            if (runtime.Status != YtDlpReviewStatus.Reviewed && (option.Name is "--no-write-subs" or "--no-write-auto-subs"))
                continue;
            if (!runtime.AdvertisedOptions.Contains(option.Name))
                throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
            tokens.Add(option.Name);
            foreach (var argument in option.Arguments)
            {
                if (argument is not YtDlpArgument.Text text)
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
                tokens.Add(text.Value);
            }
        }
        return tokens;
    }

    internal static IReadOnlyList<string> MediaArguments(YtDlpMediaInvocation request,
        YtDlpRuntimeEvidence runtime, YtDlpToolRequirement available)
    {
        if (runtime.Status != YtDlpReviewStatus.Reviewed || !YtDlpReviewedReleases.Allows(runtime.Identity, YtDlpMediaPolicy.Id))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
        var result = YtDlpMediaPolicy.Resolve(request.Intent, request.Level, runtime.Identity, available, request.MtdFormat);
        if (result.Snapshot is not { } effective)
            throw new YtDlpJobOptionException(result.Issues.Any(issue => issue.Issue == YtDlpOptionIssue.ToolUnavailable)
                ? YtDlpJobOptionError.ComponentsUnavailable : YtDlpJobOptionError.SnapshotUnsupported);
        return effective.Options.SelectMany(option => new[] { option.Name }.Concat(option.Arguments.Select(argument =>
            argument is YtDlpArgument.Text text ? text.Value : throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported)))).ToArray();
    }
}
