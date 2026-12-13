using System.Text.RegularExpressions;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public enum DownloadArchiveMode { Disabled, SkipExisting, DownloadAgain }
public enum DownloadArchiveOrigin { Imported, VerifiedPublication }

public sealed record DownloadArchiveIntent(string Name, DownloadArchiveMode Mode, bool StopOnExisting = false, bool PerInput = true);
public sealed record DownloadArchiveIdentity(string Provider, string MediaId);
public sealed record DownloadArchiveEntry(DownloadArchiveIdentity Identity, DownloadArchiveOrigin Origin, DateTimeOffset RecordedAt,
    Guid? JobId = null);
public sealed record DownloadArchiveReceipt(string Name, DownloadArchiveIdentity Identity, Guid JobId);

public static partial class YtDlpArchivePolicy
{
    public static bool OwnsOption(string name) => name is "--download-archive" or "--no-download-archive" or
        "--break-on-existing" or "--no-break-on-existing" or "--break-per-input" or "--no-break-per-input" or "--force-write-archive";

    public static DownloadArchiveIntent? Freeze(DownloadArchiveIntent? intent)
    {
        if (intent is null) return null;
        if (!Enum.IsDefined(intent.Mode) || !IsName(intent.Name) || !intent.PerInput ||
            intent.StopOnExisting && intent.Mode != DownloadArchiveMode.SkipExisting)
            throw new ArgumentException("Archive.Invalid");
        return intent with { Name = intent.Name.ToLowerInvariant() };
    }

    public static bool IsName(string? name) => name is not null && ScopeName().IsMatch(name) &&
        !DeviceName().IsMatch(name);

    public static DownloadArchiveIdentity? Identify(VideoMetadata metadata) => Identify(metadata.ExtractorKey ?? metadata.Extractor, metadata.Id);

    public static DownloadArchiveIdentity? Identify(string? provider, string? id) => provider is not null && id is not null &&
        Provider().IsMatch(provider) && MediaId().IsMatch(id) ? new(provider.ToLowerInvariant(), id) : null;

    public static DownloadArchiveIdentity? ParseArchiveLine(string line)
    {
        if (line.Length > 256) return null;
        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return tokens.Length == 2 ? Identify(tokens[0], tokens[1]) : null;
    }

    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScopeName();
    [GeneratedRegex(@"\A(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();
    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9_.:-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Provider();
    [GeneratedRegex(@"\A[a-zA-Z0-9_-][a-zA-Z0-9_.:-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex MediaId();
}
