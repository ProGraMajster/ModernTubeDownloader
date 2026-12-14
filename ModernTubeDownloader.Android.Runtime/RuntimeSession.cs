using System.Collections.Immutable;
using System.Text.Json;
using Android.Content;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Android.Runtime;

public enum RuntimeOperation { None, Initialize, Analyze, Download, Diagnostic }
public enum RuntimeStage { Idle, Preparing, Analyzing, Downloading, Merging, Converting, Processing, Verifying, Diagnostic, Complete, Cancelled, TimedOut, Failed }
public sealed record RuntimeArtifact(string Directory, string Name, long Bytes, JsonElement Probe, string[] Subtitles);
public sealed record DiagnosticRow(string Time, string Code, JsonElement? Measurements = null, string? Reason = null);
public sealed record RuntimeSnapshot(int Id = 0, RuntimeOperation Operation = RuntimeOperation.None,
    RuntimeStage Stage = RuntimeStage.Idle, bool Busy = false, string? Error = null, string SourceHost = "",
    string? Title = null, VideoMetadata? Metadata = null, DownloadTransfer? Transfer = null,
    RuntimeArtifact? Output = null, JsonElement? Versions = null, string? Abi = null, DownloadAttempt? Attempt = null)
{
    public bool Ready => Versions is not null;
}

public sealed partial class RuntimeSession(Context context)
{
    private readonly Context application = context.ApplicationContext!;
    private readonly Queue<DiagnosticRow> log = new();
    private readonly object logGate = new();
    private readonly object admission = new();
    private RuntimeSnapshot snapshot = new();
    private RuntimePackage? package;
    private WorkerProcess? worker;
    private YtDlpRuntimeIdentity? runtimeIdentity;
    private CancellationTokenSource? active;
    private int nextOperation;
    private string? analyzedUrl;

    public event Action? Changed;
    public RuntimeSnapshot Snapshot => Volatile.Read(ref snapshot);

    public IReadOnlyList<DiagnosticRow> Diagnostics
    {
        get { lock (logGate) return log.ToArray(); }
    }

    public Task InitializeAsync() => PerformAsync(RuntimeOperation.Initialize, "", ReadyAsync);

    public Task AnalyzeAsync(string address) => PerformAsync(RuntimeOperation.Analyze, Host(address), async token =>
    {
        analyzedUrl = null;
        var source = ValidateUrl(address);
        var metadata = await AnalyzeSourceAsync(source, null, token);
        analyzedUrl = source;
        Publish(Snapshot with { Metadata = metadata });
        Record("METADATA_READY", JsonSerializer.SerializeToElement(new { formats = metadata.Formats.Count }));
    });

    public Task DownloadAsync(string address, VideoMetadata expected, bool audio, string selected, bool subtitles) =>
        PerformAsync(RuntimeOperation.Download, Host(address), async token =>
        {
            var source = ValidateUrl(address);
            if (!ReferenceEquals(Snapshot.Metadata, expected) || analyzedUrl != source)
                throw new InvalidOperationException("ANALYZE_SOURCE_FIRST");
            var output = await DownloadSourceAsync(expected, source, null, audio, selected, subtitles, token);
            Publish(Snapshot with { Output = output });
        });

    public static bool IsSupportedSource(string address)
    {
        try { _ = ValidateUrl(address); return true; }
        catch (ArgumentException) { return false; }
    }

    public bool HasAnalysisFor(string address) => IsSupportedSource(address) &&
        string.Equals(Volatile.Read(ref analyzedUrl), ValidateUrl(address), StringComparison.Ordinal);

    public static bool IsSelectableFormat(MediaFormat format) => SafeFormat(format.Id) &&
        (!format.AdditionalData.TryGetValue("has_drm", out var drm) || drm.ValueKind != JsonValueKind.True) &&
        format.Extension is "m4a" or "mkv" or "mp4" or "mp3" or "opus" or "webm" &&
        (format.HasAudio || format.HasVideo || IsOpaqueDirect(format));

    public static bool HasVerifiedSubtitleRoute(VideoMetadata metadata) =>
        SubtitleTrackReader.Read(metadata).Any(track => !track.IsAutomatic && track.LanguageCode == "en");

    public void Cancel(int id)
    {
        lock (admission)
            if (Snapshot.Id == id) active?.Cancel();
    }

    private static string Host(string address) => Uri.TryCreate(address.Trim(), UriKind.Absolute, out var url) ? url.Host : "";

    public string Export()
    {
        var directory = NewDirectory("reports");
        var path = Path.Combine(directory, "diagnostics.json");
        var report = new
        {
            device = global::Android.OS.Build.Model,
            api = (int)global::Android.OS.Build.VERSION.SdkInt,
            abi = Snapshot.Abi,
            runtime = runtimeIdentity,
            versions = Snapshot.Versions,
            events = Diagnostics,
            output = Snapshot.Output is { } output ? new { output.Bytes, output.Probe, output.Subtitles } : null,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(report, RuntimePackage.Json));
        return path;
    }

    private Task PerformAsync(RuntimeOperation operation, string sourceHost, Func<CancellationToken, Task> action,
        DownloadAttempt? owner = null, CancellationToken queueToken = default)
    {
        CancellationTokenSource cancellation;
        int id;
        lock (admission)
        {
            if (active is not null) return Task.CompletedTask;
            active = cancellation = CancellationTokenSource.CreateLinkedTokenSource(queueToken);
            id = ++nextOperation;
            Volatile.Write(ref snapshot, Snapshot with
            {
                Id = id, Operation = operation, Busy = true, Error = null, Transfer = null, Attempt = owner,
                Stage = operation switch
                {
                    RuntimeOperation.Initialize => RuntimeStage.Preparing,
                    RuntimeOperation.Analyze => RuntimeStage.Analyzing,
                    RuntimeOperation.Download => RuntimeStage.Downloading,
                    _ => RuntimeStage.Diagnostic
                },
                SourceHost = operation == RuntimeOperation.Initialize ? Snapshot.SourceHost : sourceHost,
                Metadata = operation == RuntimeOperation.Analyze ? null : Snapshot.Metadata,
                Output = operation == RuntimeOperation.Download ? null : Snapshot.Output,
                Title = operation switch
                {
                    RuntimeOperation.Download => Snapshot.Metadata?.Title,
                    RuntimeOperation.Analyze => sourceHost,
                    _ => null
                }
            });
        }
        Changed?.Invoke();
        return Task.Run(async () =>
        {
            var terminal = RuntimeStage.Complete;
            string? error = null;
            try
            {
                await action(cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                terminal = RuntimeStage.Cancelled;
                Record("CANCELLED");
            }
            catch (Exception exception)
            {
                terminal = exception is TimeoutException ? RuntimeStage.TimedOut : RuntimeStage.Failed;
                error = WorkerProcess.SafeCode(exception.Message);
                if (error == "INVALID_CODE") error = WorkerProcess.SafeCode(exception.GetType().Name);
                Record(error, reason: exception is TimeoutException
                    ? DiagnosticReason.TOOL_PROCESS_TIMEOUT : DiagnosticReason.TOOL_PROCESS_FAILED);
            }
            finally
            {
                lock (admission)
                {
                    cancellation.Dispose();
                    Volatile.Write(ref snapshot, Snapshot with { Stage = terminal, Busy = false, Error = error });
                    active = null;
                }
                Changed?.Invoke();
            }
        });
    }

    private void Publish(RuntimeSnapshot next)
    {
        Volatile.Write(ref snapshot, next);
        Changed?.Invoke();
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
        }, timeout: TimeSpan.FromSeconds(45));
        if (observed is not { } found || !ejs || found.GetProperty("ytDlp").GetString() != package.Manifest.YtDlp ||
            found.GetProperty("python").GetString() != package.Manifest.Python ||
            found.GetProperty("ejs").GetString() != package.Manifest.Ejs ||
            found.GetProperty("quickJs").GetString() != package.Manifest.QuickJs ||
            found.GetProperty("ffmpeg").GetString() is not { Length: > 10 } ffmpeg ||
            !package.Manifest.Ffmpeg.StartsWith(ffmpeg, StringComparison.Ordinal) ||
            found.GetProperty("ffprobe").GetString() != ffmpeg)
            throw new InvalidDataException("RUNTIME_VERSION_MISMATCH");
        var api = (int)global::Android.OS.Build.VERSION.SdkInt;
        runtimeIdentity = new(package.Manifest.YtDlp, $"android-{package.Manifest.Abi}-cpython-{package.Manifest.Python}-api{api}",
            package.Fingerprint);
        Lease = new(runtimeIdentity, package.Manifest.Python, package.Manifest.Ffmpeg, package.Manifest.Ffmpeg,
            package.Manifest.QuickJs, package.Manifest.Ejs);
        Record("RUNTIME_READY", found);
        Publish(Snapshot with { Versions = found, Abi = package.Manifest.Abi });
    }

    private async Task<VideoMetadata> AnalyzeSourceAsync(string? source, string? fixture, CancellationToken token, DownloadAttempt? owner = null)
    {
        await ReadyAsync(token);
        _ = Resolve(YtDlpOperationContract.For(YtDlpOperation.Metadata), []);
        VideoMetadata? metadata = null;
        await RunAsync(new("analyze", source, fixture, ["--skip-download"]), token, row =>
        {
            if (row.GetProperty("event").GetString() == "metadata")
                metadata = YtDlpMetadataReader.ReadVideo([row.GetProperty("data").GetRawText()], source ?? "");
        }, timeout: TimeSpan.FromSeconds(fixture is null ? 75 : 100), owner: owner);
        return metadata ?? throw new InvalidDataException("METADATA_MISSING");
    }

    private async Task<RuntimeArtifact> DownloadSourceAsync(VideoMetadata metadata, string? source, string? fixture,
        bool audio, string chosen, bool subtitles, CancellationToken token)
    {
        await ReadyAsync(token);
        var plan = BuildPlan(metadata, audio, chosen, subtitles);
        return await ExecutePlanAsync(plan, source, fixture, NewDirectory("operations"), null, token);
    }

    private QueueDownloadPlan BuildPlan(VideoMetadata metadata, bool audio, string chosen, bool subtitles)
    {
        MediaAvailabilityPolicy.EnsureDownloadable(metadata);
        var format = chosen;
        var opaque = metadata.Formats.Count == 1 && IsOpaqueDirect(metadata.Formats[0]) ? metadata.Formats[0] : null;
        if (audio && format.Length == 0)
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
        var selected = format.Split('+').Select(id => metadata.Formats.First(item => item.Id == id)).ToArray();
        if (selected.Any(item => item.AdditionalData.TryGetValue("has_drm", out var drm) && drm.ValueKind == JsonValueKind.True) ||
            (audio && (selected.Length != 1 || !selected[0].HasAudio && !IsOpaqueDirect(selected[0]))) ||
            (!audio && !selected.Any(item => item.HasVideo || IsOpaqueDirect(item))))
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
        var signature = JsonSerializer.SerializeToUtf8Bytes(selected.Select(item =>
            new { item.Id, item.Extension, item.VideoCodec, item.AudioCodec, item.Height, item.Width, item.Fps, item.Protocol }), RuntimePackage.Json);
        var outputFormat = audio ? "m4a" : subtitles ? "mkv" :
            selected.Length > 1 ? "mp4" : selected[0].Extension;
        if (!VerifiedOutputProvider.ValidFile("media." + outputFormat)) throw new InvalidDataException("FORMAT_CONTAINER_UNAVAILABLE");
        return new(typed.Catalog, Lease!, typed.Operation.RequiredTools,
            typed.Options.Select(option => new QueueOption(option.Name,
                option.Arguments.IsEmpty ? null : ((YtDlpArgument.Text)option.Arguments[0]).Value,
                option.Level)).ToArray(), format,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(signature)), outputFormat, subtitles, audio, selected.Any(item => item.HasAudio));
    }

    private async Task<RuntimeArtifact> ExecutePlanAsync(QueueDownloadPlan plan, string? source, string? fixture,
        string directory, DownloadAttempt? owner, CancellationToken token)
    {
        var argv = plan.Options.SelectMany(option => option.Text is null
            ? new[] { option.Name } : new[] { option.Name, option.Text }).ToArray();
        Record("MANAGED_ARGUMENTS", JsonSerializer.SerializeToElement(new
        {
            preview = string.Join(' ', plan.Options.Select(item => item.Text is null ? item.Name : item.Name + " <Text>"))
        }));
        RuntimeArtifact? artifact = null;
        await RunAsync(new("download", source, fixture, argv), token, row =>
        {
            if (row.GetProperty("event").GetString() != "artifact") return;
            var name = row.GetProperty("name").GetString()!;
            if (!VerifiedOutputProvider.ValidFile(name) || !File.Exists(Path.Combine(directory, name)))
                throw new InvalidDataException("INVALID_ARTIFACT");
            artifact = new(directory, name, row.GetProperty("bytes").GetInt64(), row.GetProperty("probe").Clone(),
                row.GetProperty("subtitles").EnumerateArray().Select(value => value.GetString()!).ToArray());
            Record("ARTIFACT_PROBED", row.Clone());
        }, directory, owner: owner);
        var output = artifact ?? throw new InvalidDataException("ARTIFACT_MISSING");
        var streamTypes = StreamTypes(output).ToHashSet();
        var expectedExtension = plan.OutputFormat;
        if (output.Bytes <= 0 || new FileInfo(Path.Combine(output.Directory, output.Name)).Length != output.Bytes ||
            Path.GetExtension(output.Name) != "." + expectedExtension)
            throw new InvalidDataException("ARTIFACT_SIZE_OR_TYPE");
        RequireContainer(output, expectedExtension switch { "m4a" => "mp4", "mkv" => "matroska", "opus" => "ogg", _ => expectedExtension });
        if (plan.Audio)
        {
            if (streamTypes.Contains("video")) throw new InvalidDataException("AUDIO_OUTPUT_NOT_VERIFIED");
            RequireCodec(output, "audio", "aac");
        }
        else if (!streamTypes.Contains("video") || (plan.NeedsAudio && !streamTypes.Contains("audio")))
            throw new InvalidDataException("VIDEO_OUTPUT_NOT_VERIFIED");
        if (plan.Subtitles && !plan.Audio)
        {
            if (output.Subtitles.Length == 0) throw new InvalidDataException("SUBTITLE_OUTPUT_NOT_VERIFIED");
            RequireCodec(output, "subtitle", "subrip");
        }
        token.ThrowIfCancellationRequested();
        if (owner is null) File.WriteAllText(Path.Combine(output.Directory, ".verified"), output.Name);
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
        string? directory = null, TimeSpan? timeout = null, DownloadAttempt? owner = null) =>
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
                case "progress" when row.GetProperty("state").GetString() == "downloading":
                    Publish(Snapshot with { Stage = RuntimeStage.Downloading, Transfer = new(
                        (long)(Number(row, "downloaded") ?? 0), (long?)Number(row, "total"),
                        Number(row, "speed"), Number(row, "eta")) });
                    break;
                case "phase":
                    var stage = row.GetProperty("name").GetString() switch
                    {
                        "merging" => RuntimeStage.Merging,
                        "converting" => RuntimeStage.Converting,
                        "verifying" => RuntimeStage.Verifying,
                        _ => RuntimeStage.Processing
                    };
                    Record("PHASE_" + stage.ToString().ToUpperInvariant());
                    Publish(Snapshot with { Stage = stage });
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
        }, token, timeout, owner, owner is not null && request.Operation == "download" ? WorkerLimits.Transfer : null);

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
        var tag = application.PackageName!.EndsWith(".runtimepoc", StringComparison.Ordinal) ? "MtdRuntimePoc" : "MtdAndroidRuntime";
        global::Android.Util.Log.Info(tag, JsonSerializer.Serialize(row, RuntimePackage.Json));
    }

    private static double? Number(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) && number >= 0 && number <= long.MaxValue ? number : null;

    private static YtDlpOptionInput Text(string name, string value) => new(name, [new YtDlpArgument.Text(value)]);
    private static bool SafeFormat(string id) =>
        id is { Length: > 0 and <= 100 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool IsOpaqueDirect(MediaFormat format) =>
        !format.HasAudio && !format.HasVideo && format.Protocol is "http" or "https" &&
        format.Extension is "mp4" or "webm" or "mkv" or "m4a" or "mp3" or "opus" &&
        (!format.AdditionalData.TryGetValue("has_drm", out var drm) || drm.ValueKind != JsonValueKind.True);

    private static string ValidateUrl(string address) =>
        Uri.TryCreate(address.Trim(), UriKind.Absolute, out var url) && url.Scheme == "https" &&
        address.All(c => !char.IsControl(c)) && url.UserInfo.Length == 0 && url.Host.Length != 0 && url.AbsoluteUri.Length < 4096
            ? url.AbsoluteUri : throw new ArgumentException("HTTPS_SOURCE_REQUIRED");

    private static IEnumerable<string?> StreamTypes(RuntimeArtifact artifact) =>
        artifact.Probe.GetProperty("streams").EnumerateArray().Select(row => row.GetProperty("type").GetString());

    private static void RequireCodec(RuntimeArtifact artifact, string type, string codec)
    {
        if (!artifact.Probe.GetProperty("streams").EnumerateArray().Any(row =>
                row.GetProperty("type").GetString() == type && row.GetProperty("codec").GetString() == codec))
            throw new InvalidDataException("FIXTURE_CODEC_" + type);
    }

    private static void RequireContainer(RuntimeArtifact artifact, string container)
    {
        if (!(artifact.Probe.GetProperty("container").GetString() ?? "").Split(',').Contains(container))
            throw new InvalidDataException("FIXTURE_CONTAINER_" + container);
    }
}
