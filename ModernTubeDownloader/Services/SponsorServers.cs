using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed record SponsorServer(string Name, string Origin, Guid Revision)
{
    internal const string DefaultOrigin = "https://sponsor.ajay.app";
    public override string ToString() => $"{Name}  ·  {Origin}";

    internal static string Validate(string address)
    {
        if (address is not { Length: > 8 and <= 262 } || !address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("SponsorServer.Address");
        if (!address.All(char.IsAscii)) throw new ArgumentException("SponsorServer.Address");
        var host = address[8..].ToLowerInvariant();
        if (host.EndsWith('/')) host = host[..^1];
        if (host.EndsWith(":443", StringComparison.Ordinal)) host = host[..^4];
        var labels = host.Split('.');
        if (host.Length > 253 || labels.Length < 2 || labels.Any(label => label.Length is 0 or > 63 ||
            label[0] == '-' || label[^1] == '-' || label.StartsWith("xn--", StringComparison.Ordinal) ||
            label.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '-')) ||
            labels[^1].Length < 2 || !labels[^1].All(char.IsAsciiLetter) ||
            labels[^1] is "localhost" or "local" or "internal" or "lan" or "home" or "corp" or "arpa" or "onion" or "test" or "invalid" ||
            IPAddress.TryParse(host, out _)) throw new ArgumentException("SponsorServer.Address");
        return "https://" + host;
    }

    internal static void CheckRoute(string origin, YtDlpNetworkIntent? network)
    {
        var uri = new Uri(origin);
        if (network is { Proxy: YtDlpProxyMode.Explicit } or { ProxyEndpoint: not null } or { SourceAddress: not null }
            or { IpFamily: not YtDlpIpFamily.System } or { Extractor: YtDlpExtractorProfile.Generic } ||
            network?.Proxy != YtDlpProxyMode.Direct && (HttpClient.DefaultProxy.GetProxy(uri) is { } proxy && proxy != uri ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HTTPS_PROXY")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALL_PROXY"))))
            throw new ArgumentException("SponsorServer.Route");
    }
}

internal sealed class SponsorServers(AppPaths paths)
{
    private static readonly AtomicJsonFile.PathGateRegistry gates = new();
    private readonly string file = Path.Combine(paths.RootDirectory, "sponsor-servers.json");

    // The built-in endpoint is a constant. Only a revocation generation is persisted.
    private readonly string generation = Path.Combine(paths.RootDirectory, "sponsor-consent.json");

    internal async Task<SponsorServer> DefaultAsync(bool approve, bool revoke, CancellationToken token)
    {
        using var gate = await gates.AcquireAsync(generation, token).ConfigureAwait(false);
        Guid revision;
        if (!revoke && OrganizerPathSafety.CheckAncestors(generation) is not null)
        {
            using var input = new FileStream(ToolCleanupFile.Open(generation, false, false), FileAccess.Read);
            if (input.Length is <= 0 or > 128) throw new InvalidDataException("SponsorServer.Changed");
            revision = await JsonSerializer.DeserializeAsync<Guid>(input, JsonDefaults.Options, token).ConfigureAwait(false);
            if (revision == Guid.Empty) throw new InvalidDataException("SponsorServer.Changed");
        }
        else
        {
            if ((!approve && !revoke) || OrganizerPathSafety.CheckAncestors(generation + ".tmp") is not null)
                throw new InvalidDataException("SponsorServer.Changed");
            revision = Guid.NewGuid();
            await AtomicJsonFile.WriteAsync(generation, revision, token).ConfigureAwait(false);
        }
        return new("SponsorBlock", SponsorServer.DefaultOrigin, revision);
    }

    internal async Task<SponsorServer[]> ReadAsync(CancellationToken token)
    {
        if (OrganizerPathSafety.CheckAncestors(file) is null) return [];
        using var input = new FileStream(ToolCleanupFile.Open(file, false, false), FileAccess.Read);
        if (input.Length is <= 0 or > 65536) throw new InvalidDataException("SponsorServer.Changed");
        var rows = await JsonSerializer.DeserializeAsync<SponsorServer[]>(input, JsonDefaults.Options, token).ConfigureAwait(false);
        if (rows is null || rows.Length > 24 || rows.Any(row => row is null || !ValidName(row.Name) ||
            SponsorServer.Validate(row.Origin) != row.Origin || row.Revision == Guid.Empty) ||
            rows.DistinctBy(row => row.Name, StringComparer.OrdinalIgnoreCase).Count() != rows.Length ||
            rows.DistinctBy(row => row.Revision).Count() != rows.Length) throw new InvalidDataException("SponsorServer.Changed");
        return rows;
    }

    private static bool ValidName(string name) => name is { Length: > 0 and <= 40 } && name.Trim() == name &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_');

    internal async Task<SponsorServer?> SaveAsync(string name, string? address, Guid? previous, CancellationToken token)
    {
        if (!ValidName(name)) throw new ArgumentException("SponsorServer.Address");
        using var gate = await gates.AcquireAsync(file, token).ConfigureAwait(false);
        var rows = (await ReadAsync(token).ConfigureAwait(false)).ToList();
        var match = rows.SingleOrDefault(x => StringComparer.OrdinalIgnoreCase.Equals(x.Name, name));
        if (match?.Revision != previous || match is null && (address is null || rows.Count == 24))
            throw new ArgumentException("SponsorServer.Changed");
        if (match is not null) rows.Remove(match);
        SponsorServer? next = address is null ? null : new(name, SponsorServer.Validate(address), Guid.NewGuid());
        if (next is not null) rows.Add(next);
        if (OrganizerPathSafety.CheckAncestors(file + ".tmp") is not null) throw new IOException("SponsorServer.Changed");
        await AtomicJsonFile.WriteAsync(file, rows, token).ConfigureAwait(false);
        return next;
    }

    internal async Task<SponsorServer> ResolveAsync(SponsorGrant grant, CancellationToken token)
    {
        try
        {
            var server = grant.Processor switch
            {
                null => (await ReadAsync(token).ConfigureAwait(false)).SingleOrDefault(x => x.Revision == grant.Revision),
                SponsorProcessor.Isolated or SponsorProcessor.NativeKeyframes => await DefaultAsync(false, false, token).ConfigureAwait(false),
                _ => null
            };
            if (server is not null && server.Revision == grant.Revision && grant.OriginHash == SponsorGrant.Hash(server.Origin)) return server;
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidDataException or JsonException or UnauthorizedAccessException) { }
        throw new InvalidDataException("SponsorServer.Changed");
    }
}

// A missing discriminator is the original schema 13 profile contract.
internal enum SponsorProcessor { Isolated = 1, NativeKeyframes = 2 }

internal sealed record SponsorSelection(SponsorServer Server, bool Consent, bool Reencode, bool KeepFull,
    SponsorProcessor? Processor = null)
{
    internal const string Format = "b[ext=mp4][vcodec^=avc1][acodec^=mp4a]";
    internal static bool Compatible(MediaFormat format) => format.Extension == "mp4" &&
        format.VideoCodec?.StartsWith("avc1", StringComparison.Ordinal) == true &&
        format.AudioCodec?.StartsWith("mp4a", StringComparison.Ordinal) == true;

    internal static void RequireSource(VideoMetadata metadata)
    {
        if (metadata.DurationSeconds is not (> 0 and <= 7200) || !metadata.Formats.Any(Compatible))
            throw new ArgumentException("SponsorServer.Scope");
        if (metadata.Chapters.Count != 0) throw new ArgumentException("SponsorCut.Input");
    }

    internal YtDlpMediaIntent Plan(VideoMetadata metadata, PreferredVideoContainer container, MediaTimeRange? range,
        SubtitleOptions? subtitles, SponsorBlockOptions options, YtDlpMediaIntent? media)
    {
        if (!Consent || options.Mode == SponsorBlockMode.Remove && !Reencode)
            throw new ArgumentException("SponsorServer.ConsentRequired");
        if (SponsorServer.Validate(Server.Origin) != Server.Origin || Server.Revision == Guid.Empty)
            throw new ArgumentException("SponsorServer.Address");
        if (Processor is not null)
        {
            if (Server.Origin != SponsorServer.DefaultOrigin || !Enum.IsDefined(Processor.Value))
                throw new ArgumentException("SponsorServer.Changed");
            if (Processor == SponsorProcessor.NativeKeyframes)
            {
                if (!LocalVideoComments.IsPublicVideo(metadata, metadata.Id) || options.Mode != SponsorBlockMode.Remove ||
                    media?.Postprocess?.ForceKeyframes != true || KeepFull)
                    throw new ArgumentException("SponsorServer.Scope");
                DownloadOptionCompatibilityValidator.CheckNativeSponsor(options, media, "");
                return media;
            }
            RequireSource(metadata);
            if (media?.Postprocess?.ForceKeyframes is not null) throw new ArgumentException("PostOptions.KeyframeConflict");
            if (media?.Mode is not (null or YtDlpFormatMode.Mtd) && (media.Mode != YtDlpFormatMode.Native || media.Format != Format))
                throw new ArgumentException("SponsorCut.Input");
            if (container is not (PreferredVideoContainer.Auto or PreferredVideoContainer.Mp4))
                throw new ArgumentException("SponsorCut.Container");
        }
        var post = media?.Postprocess;
        var workflow = media?.Workflow;
        var categories = options.ToYtDlpCategories();
        var input = media is null ? null : media with { Output = null, Workflow = null, Postprocess = null };
        if (!LocalVideoComments.IsPublicVideo(metadata, metadata.Id) || metadata.MetadataOnly ||
            metadata.DurationSeconds is <= 0 or > 7200 ||
            range is { Mode: not MediaRangeMode.Full } || container is not (PreferredVideoContainer.Auto or PreferredVideoContainer.Mp4)
            || subtitles?.Enabled == true || categories is null || categories.Split(',').Any(c => c is "chapter" or "poi_highlight") ||
            post is not null && (post != new YtDlpPostprocessIntent(SponsorChapterTitle: post.SponsorChapterTitle) ||
                options.Mode != SponsorBlockMode.Mark && post.SponsorChapterTitle is not null) ||
            workflow is not null && workflow != new YtDlpWorkflowIntent(Archive: workflow.Archive, Network: workflow.Network) ||
            input is not null && input != YtDlpMediaIntent.Default && input != new YtDlpMediaIntent(YtDlpFormatMode.Native, Format))
            throw new ArgumentException("SponsorServer.Scope");
        SponsorServer.CheckRoute(Server.Origin, workflow?.Network);
        var network = (workflow?.Network ?? new()) with { WithoutCredentials = true };
        return YtDlpMediaPolicy.Freeze(new(YtDlpFormatMode.Native, Format, Output: media?.Output,
            Workflow: new(Archive: workflow?.Archive, Network: network)))!;
    }
}

// Isolated jobs persist native Off. NativeKeyframes authorizes an explicit upstream re-encode.
internal sealed record SponsorGrant(Guid Revision, string OriginHash, SponsorBlockMode Mode, string Categories,
    string? Title, bool KeepFull, string Proof, SponsorProcessor? Processor = null)
{
    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal static SponsorGrant Create(DownloadQueueItem item, SponsorSelection choice, SponsorBlockOptions options, string? title)
    {
        var request = new SponsorGrant(choice.Server.Revision, Hash(choice.Server.Origin), options.Mode,
            options.ToYtDlpCategories()!, title, choice.KeepFull, "", choice.Processor);
        return request with { Proof = Convert.ToBase64String(ProtectedData.Protect(request.Binding(item, item.MediaIntent!),
            null, DataProtectionScope.CurrentUser)) };
    }

    private byte[] Binding(DownloadQueueItem item, YtDlpMediaIntent media) => SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { Request = this with { Proof = "" }, item.Id, item.JobSessionId,
            item.SourceUrl, item.VideoId, item.PreferredVideoContainer, item.QualityPresetId, Media = media }, JsonDefaults.Options));

    internal void Verify(DownloadQueueItem item, YtDlpMediaIntent? media, string legacy)
    {
        try
        {
            var native = Processor == SponsorProcessor.NativeKeyframes;
            var validMode = native
                ? item.NativeSponsorCut == this && item.LocalSponsor is null && media?.Postprocess?.ForceKeyframes == true &&
                    media.Postprocess.DisableSponsorBlock == false && Mode == SponsorBlockMode.Remove &&
                    item.SponsorBlockOptions.Mode == Mode && item.SponsorBlockOptions.ToYtDlpCategories() == Categories && !KeepFull
                : item.NativeSponsorCut is null && Processor is null or SponsorProcessor.Isolated &&
                    item.SponsorBlockOptions is { Mode: SponsorBlockMode.Off } && media is { Mode: YtDlpFormatMode.Native, Format: SponsorSelection.Format,
                        Postprocess: null, Workflow.Network.WithoutCredentials: true } && item.SubtitleOptions is { Enabled: false };
            if (Proof is { Length: > 0 and < 4096 } && media is not null && validMode &&
                (Processor is null || OriginHash == Hash(SponsorServer.DefaultOrigin)) && LocalVideoComments.CanApplyOptions(item) &&
                item.RequestedRange is { Mode: MediaRangeMode.Full } && item.ScheduledStart is null &&
                item.PlaylistId is null && item.PlaylistImportId is null && item.LiveSession is null && string.IsNullOrWhiteSpace(legacy) &&
                CryptographicOperations.FixedTimeEquals(Binding(item, media), ProtectedData.Unprotect(Convert.FromBase64String(Proof),
                    null, DataProtectionScope.CurrentUser))) return;
        }
        catch (Exception error) when (error is CryptographicException or FormatException) { }
        throw new ArgumentException("SponsorServer.Changed");
    }
}
