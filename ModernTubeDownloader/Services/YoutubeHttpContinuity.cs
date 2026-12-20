using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

// HttpFD treats --http-chunk-size 0 as "inherit". YouTube installs a 10 MiB
// default on individual formats. NextFragment appends even with zero retries.
// Resolve once under the original tool leases, then download that exact result.
internal static class YoutubeHttpContinuity
{
    internal static bool Applies(string? source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return false;
        var host = uri.IdnHost.TrimEnd('.');
        return uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase) ||
            host is "youtube.com" or "youtu.be" or "youtube-nocookie.com" ||
            host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".youtu.be", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<ProcessRunResult> RunAsync(IProcessRunner runner, ProcessRunRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resolution = await runner.RunAsync(Resolve(request), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (resolution.OutputTruncated) throw new InvalidDataException("Transfer.UnverifiedHttpResponse");
        if (!resolution.IsSuccess) return resolution with { StandardOutput = [] };
        var transfer = Transfer(request, resolution);
        token.ThrowIfCancellationRequested();
        return await runner.RunAsync(transfer, token).ConfigureAwait(false);
    }

    internal static ProcessRunRequest Resolve(ProcessRunRequest download)
    {
        var args = download.Arguments.SkipLast(2).ToList();
        args.Remove("--no-simulate");
        // No postprocessor/filename markers in the private JSON stream.
        // SponsorBlock runs in after_filter even during simulation. Keep it on transfer only.
        foreach (var option in new[] { "--print", "--sponsorblock-mark", "--sponsorblock-remove", "--sponsorblock-chapter-title" })
            while (args.IndexOf(option) is >= 0 and var index) args.RemoveRange(index, 2);
        args.AddRange(["--simulate", "--dump-single-json", "--clean-info-json", "--encoding", "utf-8",
            "--", download.Arguments[^1]]);
        return new(download.FileName, args)
        {
            SearchPathPrefix = download.SearchPathPrefix,
            CaptureCharactersPerStream = 8 * 1024 * 1024,
            StopOnCaptureLimit = true
        };
    }

    internal static ProcessRunRequest Transfer(ProcessRunRequest download, ProcessRunResult resolution)
    {
        if (!resolution.IsSuccess || resolution.OutputTruncated) throw Invalid();
        try
        {
            if (JsonNode.Parse(resolution.StandardOutputText) is not JsonObject info ||
                info["_type"]?.GetValue<string>() is not (null or "video") ||
                info["formats"] is not JsonArray { Count: > 0 } formats ||
                string.IsNullOrEmpty(info["id"]?.GetValue<string>())) throw Invalid();
            RemoveChunks(info);
            var selected = info["format_id"]?.GetValue<string>().Split('+') ?? [];
            foreach (var node in formats)
            {
                var format = node as JsonObject ?? throw Invalid();
                RemoveChunks(format);
                if (format["protocol"]?.GetValue<string>() != "http_dash_segments" ||
                    !selected.Contains(format["format_id"]?.GetValue<string>())) continue;
                // A serialized generator is not a fragment list. Re-extraction would
                // discard the reviewed selection and could restore chunk defaults.
                if (format["fragments"] is not JsonArray { Count: > 0 } segments) throw Invalid();
                string? previous = null;
                foreach (var segment in segments)
                {
                    // Whole consecutive media objects in one representation only.
                    // Initialization and byte ranges break this comparison.
                    var path = segment?["duration"] is not null && segment["range"] is null && segment["byte_range"] is null
                        ? (segment?["url"] ?? segment?["path"])?.GetValue<string>() : null;
                    if (path is { Length: > 0 } && path == previous) throw Invalid();
                    previous = path;
                }
            }
            // These are derived by the selector. Rebuild them from the sanitized formats.
            info.Remove("requested_formats");
            info.Remove("requested_downloads");
            var args = download.Arguments.SkipLast(2).ToList();
            // download_with_info_file can retry webpage_url through an extractor.
            // Clear previous selections (including aliases), then permit only the unsupported-URL sentinel.
            // The input is the fresh result in memory. No file or user JSON is accepted.
            args.AddRange(["--use-extractors", "-all,end", "--load-info-json", "-"]);
            return download with { Arguments = args, StandardInputBytes = JsonSerializer.SerializeToUtf8Bytes(info) };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        { throw Invalid(); }

        static void RemoveChunks(JsonObject entry)
        {
            if (entry["downloader_options"] is JsonObject options) options.Remove("http_chunk_size");
        }
        static InvalidDataException Invalid() => new("Transfer.UnverifiedHttpResponse");
    }
}
