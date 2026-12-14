using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Android.Runtime;

public sealed partial class RuntimeSession
{
    internal QueueRuntimeIdentity? Lease { get; private set; }

    internal LocalDownloadRequest PrepareJob(Guid jobId, string address, VideoMetadata metadata,
        bool audio, string chosen, bool subtitles, string? fixture)
    {
        var source = fixture is null ? ValidateDurableSource(address) : ValidateFixture(fixture);
        if (jobId == Guid.Empty || !Snapshot.Ready || !ReferenceEquals(Snapshot.Metadata, metadata) ||
            !string.Equals(source, Volatile.Read(ref analyzedUrl), StringComparison.Ordinal))
            throw new InvalidOperationException("ANALYZE_SOURCE_FIRST");
        var plan = BuildPlan(metadata, audio, chosen, subtitles && !audio);
        var selected = metadata.Formats.First(item => item.Id == plan.Format.Split('+')[0]);
        var resolution = selected.Width is int width && selected.Height is int height ? $"{width}×{height}" : null;
        return new(LocalDownloadRequest.CurrentVersion, jobId, source, metadata.ExtractorKey ?? metadata.Extractor,
            metadata.Id, metadata.Title, resolution, chosen.Length == 0 ? "automatic" : "exact", plan, fixture,
            StableThumbnail(metadata.ThumbnailUrl));
    }

    internal Task AnalyzeFixtureForQueueAsync(string fixture) =>
        PerformAsync(RuntimeOperation.Analyze, "fixture", async token =>
        {
            analyzedUrl = null;
            var source = ValidateFixture(fixture);
            var metadata = await AnalyzeSourceAsync(null, fixture, token).ConfigureAwait(false);
            analyzedUrl = source;
            Publish(Snapshot with { Metadata = metadata });
        });

    public bool HasQueueAnalysisFor(string source, string? fixture) =>
        fixture is null ? HasAnalysisFor(source) : string.Equals(ValidateFixture(fixture), Volatile.Read(ref analyzedUrl), StringComparison.Ordinal);

    internal Task ExecuteJobAsync(LocalDownloadRequest request, DownloadAttempt owner, string workspace, CancellationToken queueToken) =>
        PerformAsync(RuntimeOperation.Download, request.Fixture is null ? Host(request.Source) : "fixture", async token =>
        {
            await ReadyAsync(token).ConfigureAwait(false);
            if (request.Plan.Runtime != Lease || request.Plan.Catalog != package!.Catalog.Identity)
                throw new InvalidDataException("QUEUE_RUNTIME_CHANGED");
            var source = request.Fixture is null ? ValidateDurableSource(request.Source) : null;
            if (request.Fixture is not null && ValidateFixture(request.Fixture) != request.Source)
                throw new InvalidDataException("QUEUE_FIXTURE_MISMATCH");
            Publish(Snapshot with { Stage = RuntimeStage.Analyzing, Title = request.Title });
            var media = await AnalyzeSourceAsync(source, request.Fixture, token, owner).ConfigureAwait(false);
            if (request.MediaId != media.Id || request.Extractor != (media.ExtractorKey ?? media.Extractor))
                throw new InvalidDataException("QUEUE_SOURCE_CHANGED");

            var plan = BuildPlan(media, request.Plan.Audio, request.Plan.Format, request.Plan.Subtitles);
            if (plan.FormatSignature != request.Plan.FormatSignature || plan.OutputFormat != request.Plan.OutputFormat ||
                plan.RequiredTools != request.Plan.RequiredTools || plan.NeedsAudio != request.Plan.NeedsAudio ||
                !plan.Options.SequenceEqual(request.Plan.Options))
                throw new InvalidDataException("QUEUE_FORMAT_CHANGED");

            Publish(Snapshot with { Stage = RuntimeStage.Downloading });
            var output = await ExecutePlanAsync(plan, source, request.Fixture, workspace, owner, token).ConfigureAwait(false);
            Publish(Snapshot with { Output = output });
        }, owner, queueToken);

    internal static string ValidateDurableSource(string input)
    {
        var source = ValidateUrl(input);
        var uri = new Uri(source);
        // The queue persists the source as entered. Unknown query parameters can be signed URLs or credentials.
        // Direct sources must use a stable path. Keep the conventional public watch locator on YouTube.
        var youtube = uri.IdnHost is "youtube.com" or "www.youtube.com" or "m.youtube.com";
        var publicWatch = youtube && uri.AbsolutePath == "/watch" && uri.Query is { Length: 14 } query &&
            query.StartsWith("?v=", StringComparison.Ordinal) &&
            query[3..].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
        if (uri.Fragment.Length != 0 || (uri.Query.Length != 0 && !publicWatch) ||
            Uri.UnescapeDataString(uri.AbsolutePath).Split('/').Any(segment =>
                segment.Contains('=') || segment.StartsWith("token", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("signature", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("QUEUE_SOURCE_REQUIRES_PUBLIC_LINK");
        return source;
    }

    private static string ValidateFixture(string fixture) => fixture is "media" or "media-slow" or "combined" or "delayed"
        ? $"fixture:{fixture}" : throw new ArgumentException("QUEUE_FIXTURE_MISMATCH");

    private static string? StableThumbnail(string? candidate)
    {
        if (candidate is null) return null;
        try { return ValidateDurableSource(candidate); }
        catch (ArgumentException) { return null; }
    }
}
