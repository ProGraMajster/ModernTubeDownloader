using System.Collections.Immutable;
using System.Text.Json;
using Android.Content;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Android.Runtime.Poc;

internal sealed record Artifact(string Directory, string Name, long Bytes, JsonElement Probe, string[] Subtitles);
internal sealed record DiagnosticRow(string Time, string Code, JsonElement? Measurements = null, string? Reason = null);

internal sealed class PocSession(Context context)
{
    private readonly Context application = context.ApplicationContext!;
    private readonly Queue<DiagnosticRow> log = new();
    private readonly object logGate = new();
    private RuntimePackage? package;
    private WorkerProcess? worker;
    private YtDlpRuntimeIdentity? runtimeIdentity;
    private CancellationTokenSource? active;
    private string? analyzedUrl;
    internal event Action? Changed;
    internal string Url { get; set; } = "";
    internal string SelectedFormat { get; set; } = "";
    internal bool EmbedSubtitles { get; set; }
    internal bool Busy => active is not null;
    internal string Status { get; private set; } = "Checking packaged runtime";
    internal int Progress { get; private set; }
    internal string Speed { get; private set; } = "";
    internal JsonElement? Versions { get; private set; }
    internal string? Abi => package?.Manifest.Abi;
    internal VideoMetadata? Metadata { get; private set; }
    internal Artifact? Output { get; private set; }

    internal IReadOnlyList<DiagnosticRow> Diagnostics
    {
        get { lock (logGate) return log.ToArray(); }
    }

    internal Task InitializeAsync() => PerformAsync("Checking packaged runtime", async token => await ReadyAsync(token));

    internal Task AnalyzeAsync() => PerformAsync("Analyzing source", async token =>
    {
        var source = ValidateUrl(Url);
        analyzedUrl = null;
        Metadata = null;
        SelectedFormat = "";
        var metadata = await AnalyzeSourceAsync(source, null, token);
        analyzedUrl = source;
        Metadata = metadata;
        Record("METADATA_READY", JsonSerializer.SerializeToElement(new { formats = metadata.Formats.Count }));
    });

    internal Task DownloadAsync(bool audio) => PerformAsync(audio ? "Downloading audio" : "Downloading video", async token =>
    {
        var source = ValidateUrl(Url);
        var metadata = Metadata;
        if (metadata is null || analyzedUrl != source)
            throw new InvalidOperationException("ANALYZE_SOURCE_FIRST");
        Output = await DownloadSourceAsync(metadata, source, null, audio, SelectedFormat, EmbedSubtitles, token);
    });

    internal Task CheckHttpsAsync() => PerformAsync("Verifying HTTPS peer", async token =>
    {
        await ReadyAsync(token);
        await RunAsync(new("https"), token);
    });

    internal Task FixtureSuiteAsync() => PerformAsync("Running on-device fixture", async token =>
    {
        await ReadyAsync(token);
        var metadata = await AnalyzeSourceAsync(null, "media", token);
        if (!metadata.Title.Contains("gęślą", StringComparison.Ordinal) || metadata.Formats.Count < 2)
            throw new InvalidDataException("FIXTURE_METADATA_INVALID");
        Record("FIXTURE_METADATA_UNICODE");
        var exact = metadata.Formats.First(format => format.HasVideo && !format.HasAudio).Id;
        var video = await DownloadSourceAsync(metadata, null, "media", false, exact, false, token);
        RequireCodec(video, "video", "h264");
        RequireContainer(video, "mp4");
        if (StreamTypes(video).Contains("audio")) throw new InvalidDataException("FIXTURE_VIDEO_FORMAT");
        Record("FIXTURE_EXACT_VIDEO");

        var merged = await DownloadSourceAsync(metadata, null, "media", false, "", false, token);
        RequireCodec(merged, "video", "h264");
        RequireCodec(merged, "audio", "aac");
        RequireContainer(merged, "mp4");
        Record("FIXTURE_MP4_MERGE");

        var combined = await AnalyzeSourceAsync(null, "combined", token);
        if (!combined.Formats.Any(format => format.HasAudio && format.HasVideo))
            throw new InvalidDataException("FIXTURE_MUXED_INPUT_MISSING");
        var audio = await DownloadSourceAsync(combined, null, "combined", true, "", false, token);
        RequireCodec(audio, "audio", "aac");
        if (StreamTypes(audio).Contains("video")) throw new InvalidDataException("FIXTURE_AUDIO_FORMAT");
        Record("FIXTURE_EXTRACT_AUDIO");

        var subtitled = await DownloadSourceAsync(metadata, null, "media", false, "", true, token);
        RequireCodec(subtitled, "subtitle", "subrip");
        RequireContainer(subtitled, "matroska");
        if (subtitled.Subtitles is not ["media.en.srt"] ||
            !File.ReadAllText(Path.Combine(subtitled.Directory, subtitled.Subtitles[0])).Contains("Zażółć", StringComparison.Ordinal))
            throw new InvalidDataException("FIXTURE_SUBTITLE_CONVERSION");
        Output = subtitled;
        Record("FIXTURE_MKV_CONVERSION_EMBEDDING");

        var cancelledDirectory = NewDirectory("operations");
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            cancellation.CancelAfter(TimeSpan.FromSeconds(15));
            var sawTransfer = false;
            try
            {
                await worker!.RunAsync(new("download", Fixture: "slow"), cancelledDirectory, row =>
                {
                    if (row.GetProperty("event").GetString() != "progress" ||
                        !row.TryGetProperty("downloaded", out var bytes) || bytes.ValueKind != JsonValueKind.Number ||
                        !bytes.TryGetInt64(out var count) || count == 0 || Number(row, "speed") <= 0) return;
                    sawTransfer = true;
                    Record("FIXTURE_TRANSFER_PROGRESS", row.Clone());
                    cancellation.Cancel();
                }, cancellation.Token);
                throw new InvalidOperationException("FIXTURE_CANCEL_COMPLETED");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && sawTransfer)
            {
                if (File.Exists(Path.Combine(cancelledDirectory, "media.mp4")))
                    throw new InvalidDataException("FIXTURE_CANCEL_PUBLISHED");
                Record("FIXTURE_CANCEL_AND_REAP");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("FIXTURE_NO_TRANSFER_PROGRESS");
            }
        }
        _ = await AnalyzeSourceAsync(null, "media", token);
        Record("FIXTURE_REUSE_AFTER_CANCEL");
        Record("FIXTURE_PASS");
    });

    internal void Cancel() => active?.Cancel();

    internal Task WorkerLifetimeSuiteAsync() => PerformAsync("Running worker lifetime fixtures", async token =>
    {
        await ReadyAsync(token);
        var metadata = await AnalyzeSourceAsync(null, "delayed", token);
        if (metadata.Formats.Count < 2) throw new InvalidDataException("LIFETIME_ANALYSIS_FORMATS");
        Record("LIFETIME_LONG_ANALYSIS_PASS");

        var transfer = NewDirectory("operations");
        var observed = false;
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            try
            {
                await RunAsync(new("download", Fixture: "slow"), cancellation.Token, row =>
                {
                    if (row.GetProperty("event").GetString() != "progress" || Number(row, "downloaded") < 8 * 1024 * 1024) return;
                    observed = true;
                    cancellation.Cancel();
                }, transfer, TimeSpan.FromSeconds(25));
            }
            catch (OperationCanceledException) when (observed && !token.IsCancellationRequested) { }
        }
        if (!observed || File.Exists(Path.Combine(transfer, "media.mp4")))
            throw new InvalidDataException("LIFETIME_TRANSFER_INVALID");
        Record("LIFETIME_TRANSFER_CANCEL_PASS");

        var ffmpeg = new WorkerRequest("lifecycle", Fixture: "ffmpeg");
        await RunAsync(ffmpeg, token, timeout: TimeSpan.FromSeconds(80));
        Record("LIFETIME_LONG_FFMPEG_PASS");
        var childStarted = false;
        var childCancelled = false;
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            try
            {
                await RunAsync(ffmpeg, cancellation.Token, row =>
                {
                    if (row.GetProperty("event").GetString() != "fixture-ffmpeg") return;
                    childStarted = true;
                    cancellation.CancelAfter(TimeSpan.FromSeconds(2));
                });
            }
            catch (OperationCanceledException) when (childStarted && cancellation.IsCancellationRequested && !token.IsCancellationRequested)
            { childCancelled = true; }
        }
        if (!childCancelled) throw new InvalidDataException("LIFETIME_FFMPEG_CANCEL_MISSING");
        Record("LIFETIME_FFMPEG_CANCEL_PASS");

        try
        {
            await RunAsync(new("lifecycle", Fixture: "wait"), token, timeout: TimeSpan.FromSeconds(2));
            throw new InvalidDataException("LIFETIME_TIMEOUT_MISSING");
        }
        catch (TimeoutException error) when (error.Message == "WORKER_TIMEOUT") { }
        Record("LIFETIME_TIMEOUT_PASS");
        _ = await AnalyzeSourceAsync(null, "media", token);
        Record("LIFETIME_FIXTURE_PASS");
    });

    internal string Export()
    {
        var directory = NewDirectory("reports");
        var path = Path.Combine(directory, "diagnostics.json");
        var report = new
        {
            device = global::Android.OS.Build.Model,
            api = (int)global::Android.OS.Build.VERSION.SdkInt,
            abi = Abi,
            runtime = runtimeIdentity,
            versions = Versions,
            events = Diagnostics,
            output = Output is { } output ? new { output.Bytes, output.Probe, output.Subtitles } : null,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(report, RuntimePackage.Json));
        return path;
    }

    private async Task PerformAsync(string status, Func<CancellationToken, Task> action)
    {
        if (active is not null) return;
        using var cancellation = new CancellationTokenSource();
        active = cancellation;
        Status = status;
        Progress = 0;
        Speed = "";
        Changed?.Invoke();
        try
        {
            await action(cancellation.Token);
            Status = "Complete";
            Progress = 100;
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled";
            Record("CANCELLED");
        }
        catch (Exception exception)
        {
            var code = WorkerProcess.SafeCode(exception.Message);
            if (code == "INVALID_CODE") code = WorkerProcess.SafeCode(exception.GetType().Name);
            Status = $"Failed ({code})";
            Record(code, reason: exception is TimeoutException
                ? DiagnosticReason.TOOL_PROCESS_TIMEOUT : DiagnosticReason.TOOL_PROCESS_FAILED);
        }
        finally
        {
            active = null;
            Speed = "";
            Changed?.Invoke();
        }
    }

    private async Task ReadyAsync(CancellationToken token)
    {
        if (runtimeIdentity is not null) return;
        package ??= await Task.Run(() => RuntimePackage.Prepare(application), token);
        worker ??= new WorkerProcess(package);
        Record("PACKAGE_VERIFIED", JsonSerializer.SerializeToElement(new { package.VerifiedBytes, package.PreparationMs }));
        JsonElement? observed = null;
        var ejs = false;
        await RunAsync(new("readiness"), token, row =>
        {
            if (row.GetProperty("event").GetString() == "versions") observed = row.Clone();
            if (row.TryGetProperty("code", out var code) && code.GetString() == "ejs-challenge-verified") ejs = true;
        });
        if (observed is not { } found || !ejs || found.GetProperty("ytDlp").GetString() != package.Manifest.YtDlp ||
            found.GetProperty("python").GetString() != package.Manifest.Python ||
            found.GetProperty("ejs").GetString() != package.Manifest.Ejs ||
            found.GetProperty("quickJs").GetString() != package.Manifest.QuickJs ||
            found.GetProperty("ffmpeg").GetString() is not { Length: > 10 } ffmpeg ||
            !package.Manifest.Ffmpeg.StartsWith(ffmpeg, StringComparison.Ordinal) ||
            found.GetProperty("ffprobe").GetString() != ffmpeg)
            throw new InvalidDataException("RUNTIME_VERSION_MISMATCH");
        Versions = found;
        var api = (int)global::Android.OS.Build.VERSION.SdkInt;
        runtimeIdentity = new(package.Manifest.YtDlp, $"android-{package.Manifest.Abi}-cpython-{package.Manifest.Python}-api{api}",
            package.Fingerprint);
        Record("RUNTIME_READY", found);
    }

    private async Task<VideoMetadata> AnalyzeSourceAsync(string? source, string? fixture, CancellationToken token)
    {
        await ReadyAsync(token);
        _ = Resolve(YtDlpOperationContract.For(YtDlpOperation.Metadata), []);
        VideoMetadata? metadata = null;
        await RunAsync(new("analyze", source, fixture, ["--skip-download"]), token, row =>
        {
            if (row.GetProperty("event").GetString() == "metadata")
                metadata = YtDlpMetadataReader.ReadVideo([row.GetProperty("data").GetRawText()], source ?? "");
        });
        return metadata ?? throw new InvalidDataException("METADATA_MISSING");
    }

    private async Task<Artifact> DownloadSourceAsync(VideoMetadata metadata, string? source, string? fixture,
        bool audio, string chosen, bool subtitles, CancellationToken token)
    {
        await ReadyAsync(token);
        MediaAvailabilityPolicy.EnsureDownloadable(metadata);
        var format = chosen;
        var opaque = metadata.Formats.Count == 1 && IsOpaqueDirect(metadata.Formats[0]) ? metadata.Formats[0] : null;
        if (audio)
        {
            format = metadata.Formats.Any(item => item.HasAudio && !item.HasVideo)
                ? FormatSelector.Select(metadata, QualityPreset.All.First(preset => preset.AudioOnly)).AudioFormatId!
                : metadata.Formats.LastOrDefault(item => item.HasAudio)?.Id ?? opaque?.Id
                    ?? throw new InvalidOperationException("SOURCE_AUDIO_UNAVAILABLE");
        }
        else if (format.Length == 0)
        {
            format = opaque?.Id ?? string.Join('+', FormatSelector.Select(metadata, QualityPreset.Find("best")).FormatIds);
        }
        if (format.Split('+').Any(id => !SafeFormat(id) || !metadata.Formats.Any(item => item.Id == id)))
            throw new InvalidDataException("FORMAT_SELECTION_INVALID");
        var options = new List<YtDlpOptionInput> { Text("--format", format) };
        if (audio) options.AddRange([new("--extract-audio", []), Text("--audio-format", "m4a")]);
        else if (subtitles)
        {
            if (!SubtitleTrackReader.Read(metadata).Any(track => !track.IsAutomatic && track.LanguageCode == "en"))
                throw new InvalidDataException("ENGLISH_SUBTITLE_TRACK_UNAVAILABLE");
            options.AddRange([Text("--merge-output-format", "mkv"), Text("--remux-video", "mkv"),
                new("--write-subs", []), Text("--sub-langs", "en"), Text("--sub-format", "srt/best"),
                Text("--convert-subs", "srt"), new("--embed-subs", [])]);
        }
        else if (format.Contains('+'))
            options.Add(Text("--merge-output-format", "mp4"));
        var operation = YtDlpOperationContract.For(YtDlpOperation.Vod, requiresFfmpeg: true);
        var typed = Resolve(operation with { RequiredTools = operation.RequiredTools | YtDlpToolRequirement.Ffprobe }, [.. options]);
        var argv = typed.Options.SelectMany(option =>
            new[] { option.Name }.Concat(option.Arguments.Select(argument => ((YtDlpArgument.Text)argument).Value))).ToArray();
        Record("MANAGED_ARGUMENTS", JsonSerializer.SerializeToElement(new { preview = typed.RedactedPreview() }));
        Artifact? artifact = null;
        var directory = NewDirectory("operations");
        await RunAsync(new("download", source, fixture, argv), token, row =>
        {
            if (row.GetProperty("event").GetString() != "artifact") return;
            var name = row.GetProperty("name").GetString()!;
            if (!OutputProvider.ValidFile(name) || !File.Exists(Path.Combine(directory, name)))
                throw new InvalidDataException("INVALID_ARTIFACT");
            artifact = new(directory, name, row.GetProperty("bytes").GetInt64(), row.GetProperty("probe").Clone(),
                row.GetProperty("subtitles").EnumerateArray().Select(value => value.GetString()!).ToArray());
            Record("ARTIFACT_PROBED", row.Clone());
        }, directory);
        var output = artifact ?? throw new InvalidDataException("ARTIFACT_MISSING");
        var streamTypes = StreamTypes(output).ToHashSet();
        if (audio && (!streamTypes.Contains("audio") || streamTypes.Contains("video")))
            throw new InvalidDataException("AUDIO_OUTPUT_NOT_VERIFIED");
        if (subtitles && !audio && (!streamTypes.Contains("subtitle") || output.Subtitles.Length == 0))
            throw new InvalidDataException("SUBTITLE_OUTPUT_NOT_VERIFIED");
        File.WriteAllText(Path.Combine(output.Directory, ".verified"), output.Name);
        return output;
    }

    private YtDlpEffectiveOptions Resolve(YtDlpOperationContract operation, ImmutableArray<YtDlpOptionInput> options)
    {
        var catalog = package!.Catalog;
        var available = YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript |
            YtDlpToolRequirement.Ffmpeg | YtDlpToolRequirement.Ffprobe;
        ImmutableHashSet<YtDlpOperation> vod = [YtDlpOperation.Vod];
        var policies = catalog.Options.ToImmutableDictionary(option => option.Name, option => new YtDlpOptionPolicy(
            option.Arity == 0 ? [] : [YtDlpArgumentKind.Text], vod,
            RequiredTools: option.Name is "--format" or "--write-subs" or "--sub-langs" or "--sub-format"
                ? YtDlpToolRequirement.None : YtDlpToolRequirement.Ffmpeg,
            RequiresAny: option.Name switch
            {
                "--audio-format" => ["--extract-audio"],
                "--convert-subs" or "--embed-subs" or "--sub-langs" or "--sub-format" => ["--write-subs"],
                _ => null
            }));
        var profile = new YtDlpCapabilityProfile(ExecutionTarget.Local, catalog.Identity, runtimeIdentity!, available, policies);
        var result = YtDlpOptionResolver.Resolve(catalog, profile, runtimeIdentity!, ExecutionTarget.Local, operation, [], [], [], options);
        return result.Snapshot ?? throw new InvalidOperationException("ANDROID_OPTION_POLICY_REJECTED");
    }

    private Task RunAsync(WorkerRequest request, CancellationToken token, Action<JsonElement>? extra = null,
        string? directory = null, TimeSpan? timeout = null) =>
        worker!.RunAsync(request, directory ?? NewDirectory("operations"), row =>
        {
            switch (row.GetProperty("event").GetString())
            {
                case "diagnostic":
                    var code = WorkerProcess.SafeCode(row.GetProperty("code").GetString());
                    var measurements = code == "ejs-live-solved" && row.TryGetProperty("solvedChallenges", out var solved) &&
                        solved.TryGetInt32(out var count) && count > 0
                        ? JsonSerializer.SerializeToElement(new { solvedChallenges = count })
                        : (JsonElement?)null;
                    Record(code, measurements);
                    break;
                case "progress":
                    var total = Number(row, "total");
                    Progress = total > 0 ? (int)Math.Clamp(Number(row, "downloaded") * 100 / total, 0, 100) : 0;
                    var speed = Number(row, "speed");
                    Speed = speed > 0 ? $"{speed / 1024:F1} KiB/s" : "";
                    Changed?.Invoke();
                    break;
                case "completed":
                    Record("WORKER_COMPLETED", row.Clone());
                    break;
                case "python-initialized":
                    Record("PYTHON_INITIALIZED", row.Clone());
                    break;
                case "worker":
                    Record("WORKER_STARTED", row.Clone());
                    break;
                case "worker-signal":
                    Record("WORKER_SIGNAL", row.Clone());
                    break;
                case "worker-exit":
                    Record("WORKER_EXIT", row.Clone());
                    break;
                case "fixture-ffmpeg":
                    Record("LIFETIME_FFMPEG_STARTED", row.Clone());
                    break;
            }
            extra?.Invoke(row);
        }, token, timeout);

    private string NewDirectory(string kind)
    {
        var path = Path.Combine(application.FilesDir!.AbsolutePath, kind, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private void Record(string code, JsonElement? measurements = null, DiagnosticReason? reason = null)
    {
        var row = new DiagnosticRow(DateTimeOffset.UtcNow.ToString("O"), code, measurements, reason?.ToString());
        lock (logGate)
        {
            if (log.Count >= 100) log.Dequeue();
            log.Enqueue(row);
        }
        global::Android.Util.Log.Info("MtdRuntimePoc", JsonSerializer.Serialize(row, RuntimePackage.Json));
        Changed?.Invoke();
    }

    private static double Number(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : 0;

    private static YtDlpOptionInput Text(string name, string value) => new(name, [new YtDlpArgument.Text(value)]);
    internal static bool SafeFormat(string id) =>
        id is { Length: > 0 and <= 100 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool IsOpaqueDirect(MediaFormat format) =>
        !format.HasAudio && !format.HasVideo && format.Protocol is "http" or "https" &&
        format.Extension is "mp4" or "webm" or "mkv" or "m4a" or "mp3" or "opus" &&
        (!format.AdditionalData.TryGetValue("has_drm", out var drm) || drm.ValueKind != JsonValueKind.True);

    private static string ValidateUrl(string address) =>
        Uri.TryCreate(address.Trim(), UriKind.Absolute, out var url) && url.Scheme == "https" &&
        url.UserInfo.Length == 0 && url.Host.Length != 0 && url.AbsoluteUri.Length < 4096
            ? url.AbsoluteUri : throw new ArgumentException("HTTPS_SOURCE_REQUIRED");

    private static IEnumerable<string?> StreamTypes(Artifact artifact) =>
        artifact.Probe.GetProperty("streams").EnumerateArray().Select(row => row.GetProperty("type").GetString());

    private static void RequireCodec(Artifact artifact, string type, string codec)
    {
        if (!artifact.Probe.GetProperty("streams").EnumerateArray().Any(row =>
                row.GetProperty("type").GetString() == type && row.GetProperty("codec").GetString() == codec))
            throw new InvalidDataException("FIXTURE_CODEC_" + type);
    }

    private static void RequireContainer(Artifact artifact, string container)
    {
        if (!(artifact.Probe.GetProperty("container").GetString() ?? "").Split(',').Contains(container))
            throw new InvalidDataException("FIXTURE_CONTAINER_" + container);
    }
}
