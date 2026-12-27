using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

var arguments = args.ToList();
if (args is ["--vod-diagnostics-fixture", var gatePath, var vodFixtureMode] && vodFixtureMode is "complete" or "cancel")
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    while (!File.Exists(gatePath)) await Task.Delay(20, deadline.Token);
    if (vodFixtureMode == "cancel") await Task.Delay(Timeout.Infinite, deadline.Token);
    for (var index = 0; index < 40; index++) Console.Error.WriteLine("SECRET-FIXTURE-STDERR");
    Console.WriteLine("SECRET-FIXTURE-STDOUT");
    return 0;
}
if (args is ["--output-json", var sizeText, var repeatText] &&
    int.TryParse(sizeText, out var jsonSize) && jsonSize is >= 1 and <= 200_000 &&
    int.TryParse(repeatText, out var jsonCount) && jsonCount is >= 1 and <= 20_000)
{
    var line = new JsonObject { ["value"] = new string('x', jsonSize) }.ToJsonString();
    using var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 32_768);
    for (var index = 0; index < jsonCount; index++) writer.WriteLine(line);
    return 0;
}
if (args is ["--output-burst", var countText, var longText] &&
    int.TryParse(countText, out var outputCount) && outputCount is >= 0 and <= 2_000_000 &&
    int.TryParse(longText, out var oversized) && oversized is >= 0 and <= 8_000_000)
{
    await Task.WhenAll(Task.Run(() => Emit(Console.OpenStandardOutput(), "OUT", "FINAL|synthetic.mp4")),
        Task.Run(() => Emit(Console.OpenStandardError(), "ERR", "ERROR: HTTP Error 429")));
    return 7;

    void Emit(Stream stream, string prefix, string final)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 32_768);
        for (var index = 0; index < outputCount; index++)
        {
            writer.Write(prefix);
            writer.Write('|');
            writer.WriteLine(index);
        }
        var chunk = new string('x', 8192);
        for (var offset = 0; offset < oversized; offset += chunk.Length)
            writer.Write(chunk.AsSpan(0, Math.Min(chunk.Length, oversized - offset)));
        if (oversized > 0) writer.WriteLine();
        writer.Write(final); // Exercise the final record without a newline.
    }
}
if (args is ["--qa-publish-started-marker", var markerDirectory])
{
    if (Environment.GetEnvironmentVariable("MTD_QA_FAKE_MARKER_PUBLICATION") != "1" ||
        !Path.IsPathFullyQualified(markerDirectory) || !Directory.Exists(markerDirectory))
    { Console.Error.WriteLine("Explicit owned QA marker directory required."); return 76; }
    await PublishStartedMarkerAsync(markerDirectory, async () =>
    {
        // This handshake holds the real staging writer, not an artificial delay.
        // The parent can inspect the publication boundary before releasing it.
        Console.WriteLine("STAGING_READY");
        await Console.Out.FlushAsync();
        if (await Console.In.ReadLineAsync() != "publish")
            throw new InvalidOperationException("The QA marker writer was not released.");
    });
    Console.WriteLine("PUBLISHED");
    await Console.Out.FlushAsync();
    return await Console.In.ReadLineAsync() == "exit" ? 0 : 77;
}
if (args is ["--qa-automation-utf8-echo"])
{
    if (Environment.GetEnvironmentVariable("MTD_QA_AUTOMATION_UTF8") != "1")
    { Console.Error.WriteLine("Explicit QA UTF-8 opt-in required."); return 76; }
    Console.Write(await Console.In.ReadToEndAsync());
    return 0;
}
if (arguments.Contains("--list-extractors"))
{
    Console.WriteLine("youtube\nyoutube:tab\nyoutube:playlist\ntwitch:stream\ntwitch:vod\nvimeo\nTikTok\ngeneric\nBrokenSite (CURRENTLY BROKEN)");
    return 0;
}
if (arguments.Contains("--extractor-descriptions"))
{
    Console.WriteLine("youtube: [youtube] YouTube\nyoutube:tab: YouTube public playlists\ntwitch:stream: [twitch]\nvimeo: [vimeo]\ngeneric: Generic downloader that works on some sites");
    return 0;
}
if (arguments.Contains("--spawn-child-with-inherited-output"))
{
    await Task.Delay(200); // Let the caller assign this process to its Windows job.
    var start = new ProcessStartInfo(Environment.ProcessPath!)
    {
        UseShellExecute = false,
        CreateNoWindow = true
    };
    start.ArgumentList.Add("--sleep-short");
    using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start fake descendant.");
    Console.WriteLine($"CHILD_PID|{child.Id}");
    return 0;
}

if (arguments.Contains("--sleep-short"))
{
    await Task.Delay(TimeSpan.FromSeconds(5));
    return 0;
}

if ((arguments.Contains("--version") || arguments.Contains("-version"))
    && int.TryParse(Environment.GetEnvironmentVariable("MTD_FAKE_VALIDATION_DELAY_MS"), out var validationDelay)
    && validationDelay > 0)
{
    await Task.Delay(Math.Min(validationDelay, 10000));
}

if (arguments.Contains("--sleep"))
{
    await Task.Delay(TimeSpan.FromSeconds(30));
    return 0;
}

if (arguments.Contains("--version"))
{
    Console.WriteLine(Path.GetFileName(Environment.ProcessPath ?? string.Empty).StartsWith("deno", StringComparison.OrdinalIgnoreCase)
        ? "deno 2.3.0"
        : "2026.08.30-test");
    return 0;
}

if (arguments.Contains("--help"))
{
    Console.WriteLine("""
          --write-subs              Write subtitle files
          --write-auto-subs         Write automatically generated subtitle files
          --sub-langs LANGS         Languages of the subtitles
          --sub-format FORMAT       Subtitle format
          --convert-subs FORMAT     Convert subtitles
        """);
    return 0;
}

if (arguments.Contains("-encoders"))
{
    Console.WriteLine(" A..... aac                  AAC (Advanced Audio Coding)");
    return 0;
}

if (arguments.Contains("-muxers"))
{
    Console.WriteLine("  E ipod                 iPod H.264 MP4");
    return 0;
}

if (arguments.Contains("-version"))
{
    Console.WriteLine("ffmpeg version 8.0-test");
    return 0;
}

if (arguments.Contains("-show_program_version") && arguments.IndexOf("-i") is var probeInput && probeInput >= 0 && probeInput < arguments.Count - 1)
{
    var file = arguments[probeInput + 1];
    var fileName = Path.GetFileNameWithoutExtension(file);
    switch (fileName)
    {
        case "fake-timeout":
            await Task.Delay(TimeSpan.FromSeconds(30));
            return 0;
        case "fake-overflow":
            await Task.WhenAll(Console.Out.WriteAsync(new string('x', 64_000)), Console.Error.WriteAsync(new string('y', 64_000)));
            return 0;
        case "fake-corrupt":
            Console.Error.WriteLine("Synthetic corrupt media.");
            return 3;
        case "fake-json":
            Console.WriteLine("{{");
            return 0;
        case "fake-empty":
            Console.WriteLine("""{"format":{"format_name":"mov,mp4","duration":"2.00"},"streams":[]}""");
            return 0;
        case "fake-probe-gate":
            await File.WriteAllTextAsync(file + ".started", "");
            var deadline = Stopwatch.StartNew();
            while (!File.Exists(file + ".continue") && deadline.Elapsed < TimeSpan.FromSeconds(15))
                await Task.Delay(20);
            if (!File.Exists(file + ".continue")) return 5;
            goto default;
        case "sample" when arguments[probeInput + 1].EndsWith(".wav", StringComparison.OrdinalIgnoreCase):
        case "invalid" when arguments[probeInput + 1].EndsWith(".wav", StringComparison.OrdinalIgnoreCase):
            var header = new byte[44];
            await using (var wav = File.OpenRead(arguments[probeInput + 1]))
                if (await wav.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false) != header.Length ||
                    !header.AsSpan(0, 4).SequenceEqual("RIFF"u8)) return 3;
            Console.WriteLine("""{"program_version":{"version":"8.0-test"},"format":{"format_name":"wav","duration":"1.0"},"streams":[{"codec_type":"audio"}]}""");
            return 0;
        default:
            Console.WriteLine("""{"program_version":{"version":"8.0-test"},"format":{"format_name":"mov,mp4","duration":"2.00"},"streams":[{"codec_type":"video"},{"codec_type":"audio"}]}""");
            return 0;
    }
}

if (arguments.Contains("--dump-single-json"))
{
    if ((arguments.LastOrDefault() ?? "").Contains("/auth-refresh", StringComparison.Ordinal))
    {
        var index = arguments.IndexOf("--cookies");
        var fresh = index >= 0 && File.ReadLines(arguments[index + 1]).Any(line => line.Split('\t') is { Length: 7 } columns && columns[5] == "mtd_refresh_fresh");
        if (!fresh || arguments.Last().Contains("second-failure", StringComparison.Ordinal))
        { Console.Error.WriteLine("ERROR: Sign in; authentication required"); return 1; }
        Console.WriteLine(new JsonObject { ["id"] = "auth-refresh", ["title"] = "Synthetic refreshed auth probe", ["formats"] = new JsonArray(),
            ["auth_argument_count"] = arguments.Count(a => a == "--cookies"), ["jar_exists"] = true }.ToJsonString());
        return 0;
    }
    // Only synthetic auth integration tests use this route. Never real browser credentials.
    if ((arguments.LastOrDefault() ?? "").Contains("/auth-probe",StringComparison.Ordinal))
    {
        var cookieIndex=arguments.IndexOf("--cookies");
        var jar=cookieIndex>=0?arguments[cookieIndex+1]:null;
        var value=jar is null?"":File.ReadLines(jar).Where(l=>!l.StartsWith('#')||l.StartsWith("#HttpOnly_",StringComparison.Ordinal))
            .Select(l=>l.Split('\t')).FirstOrDefault(c=>c.Length==7)?[6]??"";
        Console.Error.WriteLine("Synthetic diagnostic "+value);
        Console.WriteLine(new JsonObject { ["id"]="auth-probe",["title"]="Synthetic auth probe",["formats"]=new JsonArray(),
            ["auth_argument_count"]=arguments.Count(a=>a=="--cookies"),["jar_exists"]=jar is not null&&File.Exists(jar),
            ["http_headers"]=new JsonObject{["Cookie"]=value} }.ToJsonString());
        return arguments.Last().Contains("auth-probe-error",StringComparison.Ordinal)?1:0;
    }
    var richPlaylist = Environment.GetEnvironmentVariable("MTD_FAKE_PLAYLIST_VISUAL") == "1";
    var checkUrl = arguments.LastOrDefault() ?? string.Empty;
    const string failureRoute = "https://example.test/analysis-failure/";
    if (checkUrl.StartsWith(failureRoute, StringComparison.Ordinal))
    {
        // Disabled authentication must never supply a jar or ask a browser for cookies.
        if (arguments.Any(value => value is "--cookies" or "--cookies-from-browser")) return 73;
        const string challenge = "ERROR: [youtube] fixture: Sign in to confirm you’re not a bot. Use --cookies-from-browser or --cookies for the authentication.";
        Console.OutputEncoding = new UTF8Encoding(false);
        Console.Error.WriteLine(checkUrl[failureRoute.Length..] switch
        {
            "curly" => challenge,
            "straight" => challenge.Replace('’', '\''),
            "secret" => challenge + " Authorization: Bearer MTD_DUMMY_CANARY_41217",
            "cookies" => "ERROR: Could not read cookies from browser. token=MTD_DUMMY_CANARY_41217",
            "suppressed" => "ERROR: fixture failure --cookies-from-browser",
            "network" => "ERROR: connection reset",
            "unavailable" => "ERROR: Video unavailable",
            _ => "ERROR: fixture failure 496"
        });
        return 1;
    }
    if (checkUrl.StartsWith("https://example.test/03/empty/", StringComparison.Ordinal))
    {
        var emptyVideo = new JsonObject
        {
            ["id"] = "empty03", ["title"] = "No formats", ["formats"] = new JsonArray()
        };
        switch (checkUrl.Split('/').Last())
        {
            case "direct": emptyVideo["url"] = "https://example.test/clip.mp4"; break;
            case "live": emptyVideo["live_status"] = "is_live"; break;
            case "upcoming": emptyVideo["live_status"] = "is_upcoming"; break;
            case "private": emptyVideo["availability"] = "private"; break;
            case "player": emptyVideo["_type"] = "url_transparent"; break;
        }
        Console.WriteLine(emptyVideo.ToJsonString());
        return 0;
    }
    if (checkUrl == "https://example.test/3g/no-formats")
    {
        if (arguments.LastOrDefault(value => value is "--ignore-no-formats-error" or "--no-ignore-no-formats-error")
            != "--ignore-no-formats-error")
        {
            Console.Error.WriteLine("ERROR: No video formats found!");
            return 1;
        }
        Console.WriteLine("""{"id":"3g","title":"Metadata-only fixture","uploader":"Fixture channel","duration":52,"formats":[]}""");
        return 0;
    }
    if (checkUrl.StartsWith("https://example.test/source/unavailable", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("ERROR: Video unavailable");
        return 1;
    }
    if (checkUrl == "https://example.test/source/invalid-metadata")
    {
        Console.WriteLine("{invalid-json");
        return 0;
    }
    if (checkUrl.Contains("/source/unsupported", StringComparison.OrdinalIgnoreCase) ||
        checkUrl.Contains("/source/auth", StringComparison.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine(checkUrl.Contains("/auth") ? "ERROR: Login required; confirm your age" : "ERROR: Unsupported URL");
        return 1;
    }
    if (int.TryParse(Environment.GetEnvironmentVariable("MTD_FAKE_METADATA_DELAY_MS"), out var metadataDelay) && metadataDelay > 0)
        await Task.Delay(Math.Min(metadataDelay, 10000));
    // Explicit opt-in for native QA: the harness owns this unique directory and
    // releases only the requested metadata after observing/capturing its real
    // analysis state. Unrelated LIVE probes must not publish the ready witness.
    // Production cancellation still terminates this tool through its process owner.
    if (Environment.GetEnvironmentVariable("MTD_QA_FAKE_METADATA_GATE") is { Length: > 0 } metadataGate)
    {
        if (!Path.IsPathFullyQualified(metadataGate) || !Directory.Exists(metadataGate))
        { Console.Error.WriteLine("ERROR: Invalid owned QA metadata gate."); return 75; }
        string requestPrefix;
        try
        {
            await using var scope = File.OpenRead(Path.Combine(metadataGate, "request-prefix.txt"));
            var bytes = new byte[4097];
            var count = await scope.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false);
            if (count is 0 or > 4096) throw new InvalidDataException("Invalid QA scope length.");
            requestPrefix = new UTF8Encoding(false, true).GetString(bytes, 0, count).Trim('\uFEFF', ' ', '\r', '\n', '\t');
            if (requestPrefix.Length == 0 || requestPrefix.Any(char.IsWhiteSpace) ||
                !Uri.TryCreate(requestPrefix, UriKind.Absolute, out var prefixUri) ||
                prefixUri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(prefixUri.Host) ||
                prefixUri.UserInfo.Length != 0 || prefixUri.Fragment.Length != 0)
                throw new InvalidDataException("Invalid QA request prefix.");
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException)
        { Console.Error.WriteLine("ERROR: Missing or invalid owned QA metadata request prefix."); return 75; }
        if (checkUrl.StartsWith(requestPrefix, StringComparison.Ordinal))
        {
            using var self = Process.GetCurrentProcess();
            var marker = Path.Combine(metadataGate, self.Id + ".ready.json");
            await File.WriteAllTextAsync(marker + ".tmp", new JsonObject
            {
                ["processId"] = self.Id,
                ["startUtcTicks"] = self.StartTime.ToUniversalTime().Ticks,
                ["sourceUrl"] = checkUrl
            }.ToJsonString());
            File.Move(marker + ".tmp", marker);
            var waiting = Stopwatch.StartNew();
            var release = Path.Combine(metadataGate, "release");
            while (!File.Exists(release))
            {
                if (waiting.Elapsed >= TimeSpan.FromSeconds(30))
                { Console.Error.WriteLine("ERROR: Owned QA metadata gate was not released within 30 seconds."); return 75; }
                await Task.Delay(25);
            }
        }
    }
    var sourceUrl = ValueAfter(arguments, "--") ?? arguments.LastOrDefault() ?? string.Empty;
    if (sourceUrl.StartsWith("ytsearch10:", StringComparison.Ordinal))
    {
        var phrase = sourceUrl["ytsearch10:".Length..];
        if (ValueAfter(arguments, "--playlist-end") != "10" ||
            ValueAfter(arguments, "--use-extractors") != "youtube:search,youtube" ||
            !arguments.Contains("--ignore-config") || !arguments.Contains("--no-plugin-dirs") ||
            !arguments.Contains("--skip-download") || arguments.Contains("--cookies"))
            return 65;
        if (phrase == "Stage 3H slow") await Task.Delay(TimeSpan.FromSeconds(8));
        if (phrase is not ("-żółć \"gęś\"" or "Stage 3H slow" or "Stage 3H new" or "Stage 3H empty")) return 66;
        var searchEntries = new JsonArray();
        if (phrase != "Stage 3H empty")
            foreach (var ordinal in phrase == "Stage 3H new" ? new[] { 4, 5 } : new[] { 1, 2, 3 })
            {
                var id = $"mtd3h{ordinal:000000}";
                searchEntries.Add(new JsonObject
                {
                    ["_type"] = "url", ["ie_key"] = "Youtube", ["id"] = id,
                    ["url"] = $"https://www.youtube.com/watch?v={id}", ["title"] = $"Search result {ordinal}",
                    ["uploader"] = "Fixture author", ["duration"] = 20 + ordinal
                });
            }
        Console.WriteLine(new JsonObject
        {
            ["_type"] = "playlist", ["extractor_key"] = "YoutubeSearch", ["id"] = phrase, ["entries"] = searchEntries
        }.ToJsonString());
        return 0;
    }
    if (sourceUrl.Contains("/playlist?", StringComparison.OrdinalIgnoreCase) ||
        sourceUrl.Contains("/playlist/", StringComparison.OrdinalIgnoreCase))
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("MTD_FAKE_PLAYLIST_COUNT"), out var configuredCount)
            ? Math.Clamp(configuredCount, 0, 500) : 12;
        var stage3H = Uri.TryCreate(sourceUrl, UriKind.Absolute, out var fixture) && fixture.Host == "example.test" &&
            fixture.AbsolutePath.StartsWith("/playlist/stage-3h/", StringComparison.Ordinal) &&
            int.TryParse(fixture.Segments[^1], out _);
        if (stage3H) count = Math.Clamp(int.Parse(fixture!.Segments[^1]), 1, 53);
        if (richPlaylist && sourceUrl.Contains("list=empty", StringComparison.Ordinal)) count = 0;
        if (richPlaylist && sourceUrl.Contains("list=error", StringComparison.Ordinal))
        { Console.Error.WriteLine("ERROR: Synthetic playlist analysis failed"); return 1; }
        if (richPlaylist && sourceUrl.Contains("list=slow", StringComparison.Ordinal)) await Task.Delay(10000);
        var entries = new JsonArray();
        for (var index = 1; index <= count; index++)
        {
            var id = $"p{index:000}";
            entries.Add(new JsonObject
            {
                ["id"] = id,
                ["title"] = richPlaylist ? PlaylistTitle(index) : index == 3 ? "[Private video]" : $"Playlist sample {index:000}",
                ["webpage_url"] = stage3H ? $"https://example.test/stage-3h/watch?id={id}" :
                    richPlaylist ? $"https://www.youtube.com/watch?v={id}" : $"https://example.test/watch?id={id}",
                ["playlist_index"] = index,
                ["duration"] = richPlaylist ? PlaylistDuration(index) : 40 + index,
                ["thumbnail"] = richPlaylist && index != 4 ? $"https://example.test/dashboard/fixture-{(index - 1) % 6}.png" : null,
                ["channel"] = "Test Channel",
                ["availability"] = index == 3 ? "private" : richPlaylist && index == 9 ? "deleted" : "public"
            });
        }
        Console.WriteLine(new JsonObject
        {
            ["_type"] = "playlist",
            ["id"] = "synthetic-playlist",
            ["title"] = richPlaylist ? "SYNTHETIC QA — Podróże, muzyka i 日本語 🎬" : "Integration playlist",
            ["channel"] = "Test Channel",
            ["webpage_url"] = sourceUrl,
            ["entries"] = entries
        }.ToJsonString());
        return 0;
    }
    var metadataJson = """
        {"id":"sample123","webpage_url":"https://example.test/watch/sample123","original_url":"https://example.test/watch/sample123","title":"Integration Sample","description":"Synthetic metadata emitted only by the integration-test tool.","uploader":"Test Uploader","channel":"Test Channel","channel_id":"channel-test","duration":12.5,"duration_string":"00:12","upload_date":"20260830","view_count":1234,"like_count":100,"comment_count":8,"thumbnail":null,"tags":["test"],"categories":["Testing"],"language":"en","availability":"public","age_limit":0,"live_status":"not_live","extractor":"test","extractor_key":"Test","unknown_future_field":{"preserved":true},"chapters":[{"title":"Start","start_time":0,"end_time":12.5}],"subtitles":{"en":[{"ext":"vtt","url":"https://example.test/sub.vtt"}]},"automatic_captions":{},"formats":[{"format_id":"137","ext":"mp4","width":1920,"height":1080,"resolution":"1920x1080","fps":30,"vcodec":"avc1.640028","acodec":"none","vbr":4500,"protocol":"https","filesize":1000,"format_note":"1080p"},{"format_id":"22","ext":"mp4","width":1280,"height":720,"resolution":"1280x720","fps":30,"vcodec":"avc1.64001F","acodec":"mp4a.40.2","tbr":1800,"protocol":"https","filesize":800,"format_note":"720p"},{"format_id":"140","ext":"m4a","vcodec":"none","acodec":"mp4a.40.2","abr":129,"asr":44100,"audio_channels":2,"protocol":"https","filesize":200,"format_note":"medium"}]}
        """;
    var title = Environment.GetEnvironmentVariable("MTD_FAKE_METADATA_TITLE");
    var thumbnail = Environment.GetEnvironmentVariable("MTD_FAKE_METADATA_THUMBNAIL");
    var sourceUri = Uri.TryCreate(sourceUrl, UriKind.Absolute, out var parsedUri) ? parsedUri : null;
    if (sourceUri?.Host == "www.youtube.com" && sourceUri.Query.StartsWith("?v=mtd3h", StringComparison.Ordinal))
    {
        var metadata = JsonNode.Parse(metadataJson)!.AsObject();
        metadata["id"] = sourceUri.Query == "?v=mtd3h000099" ? "mtd3h000098" : sourceUri.Query[3..];
        metadata["webpage_url"] = sourceUrl;
        metadata["original_url"] = sourceUrl;
        metadata["extractor_key"] = "Youtube";
        metadata["extractor"] = "youtube";
        Console.WriteLine(metadata.ToJsonString());
        return 0;
    }
    if (sourceUri?.Host == "example.test" && sourceUri.AbsolutePath == "/stage-3h/watch" &&
        sourceUri.Query == "?id=p047")
    {
        if (!arguments.Contains("--ignore-no-formats-error"))
        { Console.Error.WriteLine("ERROR: No video formats found"); return 1; }
        var metadata = JsonNode.Parse(metadataJson)!.AsObject();
        metadata["id"] = "p047";
        metadata["title"] = "Playlist sample p047";
        metadata["webpage_url"] = sourceUrl;
        metadata["original_url"] = sourceUrl;
        metadata["formats"] = new JsonArray();
        Console.WriteLine(metadata.ToJsonString());
        return 0;
    }
    if (sourceUrl.Contains("/source/opaque", StringComparison.Ordinal))
    {
        var opaque = JsonNode.Parse(metadataJson)!.AsObject();
        opaque["webpage_url"] = sourceUrl;
        opaque["original_url"] = sourceUrl;
        opaque["formats"] = new JsonArray(new JsonObject
        {
            ["format_id"] = sourceUri!.AbsolutePath.Split('/').Last(), ["ext"] = "mp4",
            ["width"] = 1280, ["height"] = 720, ["protocol"] = "https",
            ["url"] = "https://media.example.test/direct.mp4"
        });
        Console.WriteLine(opaque.ToJsonString());
        return 0;
    }
    if (sourceUrl.Contains("/source/generic") || sourceUrl.Contains("/source/private"))
    {
        var sourceMetadata = JsonNode.Parse(metadataJson)!.AsObject();
        sourceMetadata["extractor"] = sourceUrl.Contains("/generic") ? "generic" : "test";
        sourceMetadata["extractor_key"] = sourceUrl.Contains("/generic") ? "Generic" : "Test";
        sourceMetadata["availability"] = sourceUrl.Contains("/private") ? "private" : "public";
        Console.WriteLine(sourceMetadata.ToJsonString());
        return 0;
    }
    var liveRoute = sourceUri?.AbsolutePath.StartsWith("/live/", StringComparison.OrdinalIgnoreCase) == true;
    if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(thumbnail) || liveRoute ||
        sourceUri?.Query.Contains("id=", StringComparison.OrdinalIgnoreCase) == true ||
        (richPlaylist && sourceUri?.Query.Contains("v=", StringComparison.OrdinalIgnoreCase) == true))
    {
        var metadata = JsonNode.Parse(metadataJson)!.AsObject();
        if (!string.IsNullOrWhiteSpace(title)) metadata["title"] = title;
        if (!string.IsNullOrWhiteSpace(thumbnail)) metadata["thumbnail"] = thumbnail;
        if (liveRoute)
        {
            var status = sourceUri!.AbsolutePath.EndsWith("/active", StringComparison.OrdinalIgnoreCase)
                ? "is_live" : sourceUri.AbsolutePath.EndsWith("/upcoming", StringComparison.OrdinalIgnoreCase)
                    ? "is_upcoming" : sourceUri.AbsolutePath.EndsWith("/processing", StringComparison.OrdinalIgnoreCase)
                        ? "post_live" : "was_live";
            metadata["id"] = sourceUri.AbsolutePath.Split('/').Last();
            metadata["webpage_url"] = sourceUrl;
            metadata["original_url"] = sourceUrl;
            metadata["live_status"] = status;
            metadata["is_live"] = status == "is_live";
            metadata["was_live"] = status == "was_live";
            metadata["release_date"] = "20260829";
            metadata["release_timestamp"] = sourceUri.Query.Contains("id=visual", StringComparison.Ordinal)
                ? DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds() : 1787990400;
            metadata["extractor_key"] = "Youtube";
            metadata["extractor"] = "youtube";
        }
        if (sourceUri is not null)
        {
            var id = MediaQueryId(sourceUri, richPlaylist);
            if (!string.IsNullOrWhiteSpace(id))
            {
                metadata["id"] = id;
                metadata["title"] = $"Playlist sample {id}";
                if (richPlaylist && id.StartsWith('p') && int.TryParse(id.AsSpan(1), out var ordinal))
                {
                    metadata["title"] = PlaylistTitle(ordinal);
                    metadata["duration"] = PlaylistDuration(ordinal);
                    metadata["thumbnail"] = ordinal == 4 ? null : $"https://example.test/dashboard/fixture-{(ordinal - 1) % 6}.png";
                    if (ordinal == 5 && metadata["formats"] is JsonArray formats)
                        metadata["formats"] = new JsonArray(formats.Where(format => format?["vcodec"]?.GetValue<string>() == "none").Select(format => format!.DeepClone()).ToArray());
                }
                metadata["webpage_url"] = sourceUrl;
                metadata["original_url"] = sourceUrl;
            }
        }
        metadataJson = metadata.ToJsonString();
    }
    Console.WriteLine(metadataJson);
    return 0;
}

if (arguments.Contains("--skip-download") &&
    (arguments.Contains("--write-subs") || arguments.Contains("--write-auto-subs")))
{
    var outputDirectory = ValueAfter(arguments, "-P") ?? Environment.CurrentDirectory;
    Directory.CreateDirectory(outputDirectory);
    await File.WriteAllTextAsync(Path.Combine(outputDirectory, "subtitle-arguments.json"),
        System.Text.Json.JsonSerializer.Serialize(arguments));
    var language = (ValueAfter(arguments, "--sub-langs") ?? "en").Split(',')[0];
    var format = ValueAfter(arguments, "--convert-subs") ?? "vtt";
    await File.WriteAllTextAsync(Path.Combine(outputDirectory, $"subtitle.{language}.{format}"),
        format == "srt" ? "1\n00:00:00,000 --> 00:00:01,000\nTest\n" : "WEBVTT\n\n00:00:00.000 --> 00:00:01.000\nTest\n");
    return 0;
}

if (ValueAfter(arguments, "-f") == "ipod" && ValueAfter(arguments, "-c:a") == "copy")
{
    var output = arguments[^1];
    if (File.Exists(Path.Combine(Path.GetDirectoryName(output)!, "fixture-corrupt-audio")))
        await File.WriteAllTextAsync(output, "synthetic corrupt M4A");
    return 0;
}

if (arguments.Contains("-f"))
{
    var format = ValueAfter(arguments, "-f") ?? "unknown";
    var outputDirectory = ValueAfter(arguments, "-P") ?? Environment.CurrentDirectory;
    var sourceUrl = ValueAfter(arguments, "--") ?? string.Empty;
    if (sourceUrl.Contains("id=retry403", StringComparison.OrdinalIgnoreCase))
    {
        var itemDirectory = Path.GetDirectoryName(Path.GetDirectoryName(outputDirectory));
        if (!string.IsNullOrWhiteSpace(itemDirectory))
        {
            Directory.CreateDirectory(itemDirectory);
            var firstFailure = Path.Combine(itemDirectory, ".synthetic-403-complete");
            if (!File.Exists(firstFailure))
            {
                await File.WriteAllTextAsync(firstFailure, "403");
                Console.Error.WriteLine("ERROR: HTTP Error 403: Forbidden");
                return 1;
            }
        }
    }
    var videoId = "sample123";
    if (Uri.TryCreate(sourceUrl, UriKind.Absolute, out var videoUri))
    {
        var queryId = MediaQueryId(videoUri, Environment.GetEnvironmentVariable("MTD_FAKE_PLAYLIST_VISUAL") == "1");
        if (!string.IsNullOrWhiteSpace(queryId)) videoId = queryId;
    }
    Directory.CreateDirectory(outputDirectory);
    await File.WriteAllTextAsync(Path.Combine(outputDirectory, "media-arguments.json"),
        System.Text.Json.JsonSerializer.Serialize(arguments));
    if (sourceUrl.Contains("id=resume503", StringComparison.OrdinalIgnoreCase))
    {
        var partial = Path.Combine(outputDirectory, "Integration Sample [resume503].mp4.part");
        var marker = Path.Combine(Directory.GetParent(outputDirectory)!.Parent!.FullName, ".synthetic-resume-503");
        if (!File.Exists(marker))
        {
            await File.WriteAllBytesAsync(partial, Encoding.UTF8.GetBytes("first-fragments|"));
            await File.WriteAllTextAsync(marker, "failed-once");
            Console.Error.WriteLine("ERROR: HTTP Error 503: Service Unavailable");
            return 1;
        }
        var resumed = Path.Combine(outputDirectory, "Integration Sample [resume503].mp4");
        if (File.Exists(partial))
        {
            await File.AppendAllTextAsync(partial, "later-fragments");
            File.Move(partial, resumed, overwrite: true);
        }
        else await File.WriteAllTextAsync(resumed, "fresh-representation");
        Console.WriteLine($"MTD_FILE|{resumed}");
        return 0;
    }
    if (sourceUrl.Contains("/live/active", StringComparison.OrdinalIgnoreCase))
    {
        var mode = Uri.TryCreate(sourceUrl, UriKind.Absolute, out var liveUri)
            ? liveUri.Query.TrimStart('?').Split('&').FirstOrDefault(value => value.StartsWith("behavior=", StringComparison.OrdinalIgnoreCase))?.Split('=', 2).Last()
            : null;
        mode ??= Environment.GetEnvironmentVariable("MTD_FAKE_LIVE_BEHAVIOR") ?? "natural";
        var partial = Path.Combine(outputDirectory, "capture.mkv.part");
        await File.WriteAllBytesAsync(partial, Encoding.UTF8.GetBytes("synthetic-live-audio-video-fragments"));
        await PublishStartedMarkerAsync(outputDirectory);
        Console.WriteLine("MTD_PROGRESS|downloading|0|32|0|4|0|LIVE");
        if (mode == "diskfull")
        {
            Console.Error.WriteLine("ERROR: unable to write data: [Errno 28] No space left on device");
            return 1;
        }
        if (mode == "split-fail")
        {
            File.Delete(partial);
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, "capture.f137.mp4.part"), "video-only");
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, "capture.f140.m4a.part"), "audio-only");
            Console.Error.WriteLine("ERROR: HTTP Error 503: Service Unavailable");
            return 1;
        }
        if (mode == "wait")
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            return 0;
        }
        if (mode == "fail-once")
        {
            var marker = Path.Combine(Path.GetDirectoryName(outputDirectory)!, ".synthetic-live-failed-once");
            if (!File.Exists(marker))
            {
                await File.WriteAllTextAsync(marker, "1");
                Console.Error.WriteLine("ERROR: HTTP Error 503: Service Unavailable");
                return 1;
            }
        }
        if (mode == "fail-always")
        {
            Console.Error.WriteLine("ERROR: HTTP Error 503: Service Unavailable");
            return 1;
        }
        var liveOutput = Path.Combine(outputDirectory, "capture.mkv");
        File.Move(partial, liveOutput, overwrite: true);
        Console.WriteLine($"MTD_FILE|{liveOutput}");
        return 0;
    }
    var extension = format == "140" ? "m4a" : "mp4";
    if (sourceUrl.Contains("hold=1", StringComparison.Ordinal))
    {
        await PublishStartedMarkerAsync(outputDirectory);
        while (!File.Exists(Path.Combine(outputDirectory, ".test-finish.json")))
            await Task.Delay(20);
    }
    var output = Path.Combine(outputDirectory, $"Integration Sample [{videoId}].{extension}");
    var playlistTransfer = Environment.GetEnvironmentVariable("MTD_FAKE_PLAYLIST_VISUAL") == "1";
    if (playlistTransfer && videoId == "p002")
    {
        var attemptDirectory = Path.GetDirectoryName(outputDirectory)!;
        await File.WriteAllTextAsync(Path.Combine(attemptDirectory, ".playlist-failure-ready"), "synthetic");
        if (!File.Exists(Path.Combine(attemptDirectory, ".playlist-retry-allow")))
        {
            Console.Error.WriteLine("ERROR: Unsupported URL: synthetic playlist failure");
            return 1;
        }
    }
    if (sourceUrl.Contains("/review-transfer", StringComparison.Ordinal) || (playlistTransfer && videoId == "p001"))
    {
        // Isolated visual QA only: progress derives from bytes written by this
        // process. The normal executor/parser/queue/widget paths consume it.
        const int total = 6 * 1024 * 1024;
        var block = new byte[256 * 1024];
        var watch = Stopwatch.StartNew();
        await using (var file = new FileStream(output, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            for (var step = 0; step < 16; step++)
            {
                await file.WriteAsync(block); await file.FlushAsync();
                var count = file.Length; var speed = count / Math.Max(.001, watch.Elapsed.TotalSeconds);
                Console.WriteLine(FormattableString.Invariant($"MTD_PROGRESS|downloading|{count}|{total}|{total}|{speed:F0}|2|{100d * count / total:F1}%"));
                await Task.Delay(150);
            }
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, ".review-transfer-ready"), Environment.ProcessId.ToString());
            while (!File.Exists(Path.Combine(outputDirectory, ".review-transfer-release"))) await Task.Delay(20);
            while (file.Length < total) await file.WriteAsync(block);
        }
        Console.WriteLine($"MTD_PROGRESS|finished|{total}|{total}|{total}|0|0|100.0%");
        Console.WriteLine($"MTD_FILE|{output}");
        return 0;
    }
    Console.WriteLine("MTD_PROGRESS|downloading|50|100|100|25|2| 50.0%");
    if (int.TryParse(Environment.GetEnvironmentVariable("MTD_FAKE_DOWNLOAD_DELAY_MS"), out var downloadDelay) && downloadDelay > 0)
        await Task.Delay(Math.Min(downloadDelay, 10000));
    var requestedSection = ValueAfter(arguments, "--download-sections") ?? "full";
    await File.WriteAllBytesAsync(output, Encoding.UTF8.GetBytes($"fake-{format}-media|section={requestedSection}"));
    Console.WriteLine("MTD_PROGRESS|finished|100|100|100|25|0|100.0%");
    Console.WriteLine($"MTD_FILE|{output}");
    return 0;
}

if (ValueAfter(arguments, "-show_entries") is { } liveProbeFields &&
    Environment.GetEnvironmentVariable("MTD_TEST_LIVE_PROBES") is { Length: > 0 } probes &&
    Path.IsPathFullyQualified(probes) && File.Exists(Path.Combine(probes, "live.fixture")))
{
    var type = liveProbeFields == "format=duration" ? "duration" : "media";
    await File.AppendAllTextAsync(Path.Combine(probes, "ffprobe.tsv"), $"{Environment.ProcessId}\t{type}\t{Path.GetFileName(arguments[^1])}\n");
}

if (ValueAfter(arguments, "-show_entries") ==
    "format=duration,start_time,format_name:stream=index,codec_type,codec_name,width,height,avg_frame_rate:stream_tags=language,title:stream_disposition=attached_pic,default,forced")
{
    var file = arguments[^1];
    var contents = File.Exists(file) ? File.ReadAllText(file) : string.Empty;
    if (contents.Length == 0 || contents.Contains("fake-opaque-invalid-media", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Invalid data found when processing input");
        return 1;
    }
    var videoOnly = file.Contains(".f137.", StringComparison.Ordinal) || contents.Contains("fake-opaque-silent-media", StringComparison.Ordinal);
    var audioOnly = file.Contains(".f140.", StringComparison.Ordinal);
    var disposition = new { attached_pic = 0, @default = 1, forced = 0 };
    var streams = new List<object>();
    if (!audioOnly)
        streams.Add(new { index = 0, codec_type = "video", codec_name = "h264", width = 1280, height = 720,
            avg_frame_rate = "30/1", disposition });
    if (!videoOnly)
        streams.Add(new { index = streams.Count, codec_type = "audio", codec_name = "aac", avg_frame_rate = "0/0",
            tags = new { language = "eng" }, disposition });
    var duration = audioOnly || contents.Contains("duration=6", StringComparison.Ordinal) ? "6.0" : "8.0";
    var formatName = Path.GetExtension(file).ToLowerInvariant() is ".mp4" or ".m4a" ? "mov,mp4" : "matroska";
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {
        streams,
        format = new { duration, start_time = "0.0", format_name = formatName }
    }));
    return 0;
}

if (arguments.Contains("-show_entries") && ValueAfter(arguments, "-show_entries") == "format=duration")
{
    Console.WriteLine(File.Exists(arguments[^1]) && File.ReadAllText(arguments[^1]).Contains("duration=6", StringComparison.Ordinal) ? "6.0" : "8.0");
    return 0;
}

if (arguments.Contains("-progress"))
{
    var output = arguments[^1];
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    if (output.Contains("simulate-merge-diskfull", StringComparison.Ordinal))
    {
        await File.WriteAllTextAsync(output, "synthetic-partial-output");
        Console.Error.WriteLine("Error writing trailer: No space left on device");
        return -28;
    }
    Console.WriteLine("out_time_us=6250000");
    await File.WriteAllBytesAsync(output, Encoding.UTF8.GetBytes("fake-remuxed-media"));
    if (ValueAfter(arguments, "-i") is { } input && File.Exists(input) &&
        File.ReadAllText(input).Contains("fake-opaque-remux-bad-media", StringComparison.Ordinal))
        await File.WriteAllTextAsync(output, "fake-opaque-invalid-media");
    if (ValueAfter(arguments, "-t") is { } cap)
        await File.AppendAllTextAsync(output, $"|duration={cap}");
    Console.WriteLine("progress=end");
    return 0;
}

Console.Error.WriteLine("ERROR: Unsupported fake-tool invocation");
return 2;

static string? ValueAfter(IReadOnlyList<string> values, string option)
{
    for (var index = 0; index < values.Count - 1; index++)
        if (values[index] == option)
            return values[index + 1];
    return null;
}

static async Task PublishStartedMarkerAsync(string directory, Func<Task>? stagingWriterReady = null)
{
    var marker = Path.Combine(directory, ".test-started.json");
    var staging = marker + ".tmp";
    // The final name is a readiness event used by another process. Publishing
    // that name while WriteAllTextAsync still owns its writer exposes a partial
    // PID or a sharing violation. Close the staging handle before the rename.
    await using (var stream = new FileStream(staging, FileMode.Create, FileAccess.Write,
                     FileShare.None, 4096, FileOptions.Asynchronous))
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        await stream.FlushAsync();
        if (stagingWriterReady is not null) await stagingWriterReady();
    }
    File.Move(staging, marker, overwrite: true);
}

// Deterministic metadata for opt-in native QA; never used by the application.
static string PlaylistTitle(int index) => index switch
{
    1 => "SYNTHETIC QA — Szwajcaria: jeziora, góry i długa podróż przez alpejskie przełęcze — pełny tytuł filmu 🌄",
    2 => "SYNTHETIC QA — 日本の風景と静かな音楽 • Zażółć gęślą jaźń 🎬",
    3 => "[Private video]",
    4 => "SYNTHETIC QA — Bez miniatury i czasu trwania",
    5 => "SYNTHETIC QA — Tylko audio • nocne radio 🎵",
    6 => "SYNTHETIC QA — Krótki klip",
    9 => "[Deleted video]",
    12 => "SYNTHETIC QA — Ostatnia pozycja: bardzo długi tytuł sprawdza przewijanie i zachowanie wyboru po zmianie strony 日本語",
    _ => $"SYNTHETIC QA — Materiał {index:000}"
};
static double? PlaylistDuration(int index) => index switch { 2 => 90061, 4 => null, 5 => 10800, 6 => 3, _ => 40 + index };

static string? MediaQueryId(Uri uri, bool allowVideoKey)
{
    var parameters = uri.Query.TrimStart('?').Split('&');
    // Existing fixtures use id= even when v= is also present. The additional
    // YouTube-shaped key is opt-in for visual playlist fixtures only.
    var pair = parameters.FirstOrDefault(value => value.StartsWith("id=", StringComparison.OrdinalIgnoreCase))
        ?? (allowVideoKey ? parameters.FirstOrDefault(value => value.StartsWith("v=", StringComparison.OrdinalIgnoreCase)) : null);
    return pair?.Split('=', 2).Last();
}
