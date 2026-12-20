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
        return host is "youtube.com" or "youtu.be" or "youtube-nocookie.com" ||
            host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".youtu.be", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
    }

    internal static ProcessRunRequest Resolve(ProcessRunRequest download)
    {
        var args = download.Arguments.SkipLast(2).ToList();
        args.Remove("--no-simulate");
        // No postprocessor/filename markers in the private JSON stream.
        while (args.IndexOf("--print") is >= 0 and var index) args.RemoveRange(index, 2);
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
            foreach (var format in formats) RemoveChunks(format as JsonObject ?? throw Invalid());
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
