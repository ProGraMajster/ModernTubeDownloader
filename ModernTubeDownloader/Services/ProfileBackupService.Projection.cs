using System.Text;
using System.Text.RegularExpressions;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Services;

internal sealed partial class ProfileBackupService
{
    // Do not serialize a native model and then try to redact its extensions.
    // These records define the portable allowlist, including every nested object.
    private sealed record Preferences(string Language, AppThemeMode Theme, string Quality, PreferredVideoContainer Container,
        int Parallel, int LiveParallel, bool Retry, int Attempts, bool StoreMetadata, bool Sidecar, bool Thumbnails,
        bool UsePublishDate, int ThumbnailBudget, bool ShowPosition, Captions? Captions, Sponsor? Sponsor)
    {
        internal void Apply(AppSettings local)
        {
            Require(Language == LocaleRegistry.Normalize(Language) && Enum.IsDefined(Theme) && IsQuality(Quality) &&
                Enum.IsDefined(Container) && Parallel is >= 1 and <= 3 && LiveParallel is >= 1 and <= 3 &&
                Attempts is >= 0 and <= 5 && ThumbnailBudget is >= 0 and <= AppSettings.MaximumThumbnailDiskBudgetMiB);
            local.Language = Language;
            local.ThemeMode = Theme;
            local.DefaultQualityPresetId = Quality;
            local.PreferredVideoContainer = Container;
            local.MaxSimultaneousDownloads = Parallel;
            local.MaxSimultaneousLiveRecordings = LiveParallel;
            local.RetryFailedDownloads = Retry;
            local.AdditionalRetryAttempts = Attempts;
            local.StoreMetadataJson = StoreMetadata;
            local.SaveMetadataJsonSidecar = Sidecar;
            local.DownloadThumbnail = Thumbnails;
            local.SetFileCreationTimeFromMediaPublishDate = UsePublishDate;
            local.ThumbnailDiskBudgetMiB = ThumbnailBudget;
            local.ShowQueuePositionNumbers = ShowPosition;
            local.SubtitleDefaults = Captions?.Expand() ?? new();
            local.SponsorBlockDefaults = Sponsor?.Expand() ?? new();
        }
    }

    private sealed record Captions(SubtitleSource Source, string[] Languages, SubtitleFormat Format, bool Embed, bool Keep)
    {
        internal SubtitleOptions Expand()
        {
            Require(Enum.IsDefined(Source) && Enum.IsDefined(Format) && Languages.Length is > 0 and <= 20 &&
                Languages.All(code => code is { Length: > 0 and <= 48 } && PublicLabel(code, "") == code));
            var value = new SubtitleOptions
                { Enabled = true, Source = Source, Languages = [.. Languages], Format = Format, Embed = Embed, KeepFiles = Keep };
            value.Validate();
            return value;
        }
    }

    private sealed record Sponsor(SponsorBlockMode Mode, string[] Categories)
    {
        internal SponsorBlockOptions Expand()
        {
            Require(Mode != SponsorBlockMode.Off && Categories.All(c => c is not null));
            var value = new SponsorBlockOptions { Mode = Mode, Categories = [.. Categories] };
            value.ToYtDlpCategories();
            return value;
        }
    }

    private static Captions? Caption(SubtitleOptions? value) =>
        value is { Enabled: true } && value.Languages.All(code => PublicLabel(code, "") == code)
            ? new(value.Source, [.. value.Languages], value.Format, value.Embed, value.KeepFiles) : null;

    private static Sponsor? Sponsors(SponsorBlockOptions? value) =>
        value is { Mode: not SponsorBlockMode.Off } ? new(value.Mode, [.. value.Categories]) : null;

    private sealed record Preset(Guid Id, string Name, string? Quality, PreferredVideoContainer? Container,
        Captions? Captions, bool SubtitlesOff, Sponsor? Sponsor, bool SponsorOff,
        bool? StoreMetadata, bool? WriteSidecar, bool? UsePublishDate, bool? IncludeThumbnail)
    {
        internal DownloadPreset Expand()
        {
            Require(Name.Length is > 0 and <= 80 && Name.Trim() == Name && Name == PublicLabel(Name, "") &&
                (Quality is null || IsQuality(Quality)) && (Container is null || Enum.IsDefined(Container.Value)) &&
                (!SubtitlesOff || Captions is null) && (!SponsorOff || Sponsor is null));
            return new(Id, Name, 1, new(Quality, Container,
                SubtitlesOff ? new() : Captions?.Expand(), SponsorOff ? new() : Sponsor?.Expand(),
                StoreMetadata, WriteSidecar, UsePublishDate, IncludeThumbnail));
        }
    }

    private sealed record Bounds(MediaRangeMode Mode, TimeSpan? Start, TimeSpan? End)
    {
        internal MediaTimeRange Expand()
        {
            var value = new MediaTimeRange(Mode, Start, End);
            Require(value.Validate(null) is null);
            return value;
        }
    }

    private static Bounds Range(MediaTimeRange? range) => range is null
        ? new(MediaRangeMode.Full, null, null) : new(range.Mode, range.Start, range.End);

    private sealed record Media(Guid Id, string Source, string MediaId, string Title, string Channel, string Quality,
        Guid? PlaylistImportId, string PlaylistId, string PlaylistTitle, int? PlaylistIndex, Bounds Range)
    {
        internal void Validate(bool sourceRequired)
        {
            Require(Id != Guid.Empty && (Source == "" ? !sourceRequired : Source == PublicUrl(Source)) &&
                IdText(MediaId) == MediaId && Title == PublicLabel(Title, "") && Channel == PublicLabel(Channel, "") &&
                Quality == PublicLabel(Quality, "") && PlaylistId == IdText(PlaylistId) && PlaylistImportId != Guid.Empty &&
                PlaylistTitle == PublicLabel(PlaylistTitle, "") && PlaylistIndex is null or >= 0);
            Range.Expand();
        }
    }

    private sealed record Queued(Media Info, DateTimeOffset Added, DateTimeOffset? Completed,
        PreferredVideoContainer Container, DownloadPriority Priority, string FinalFile, DownloadOutputOptions? Output)
    {
        internal DownloadQueueItem Expand()
        {
            Info.Validate(true);
            Require(IsQuality(Info.Quality) && Enum.IsDefined(Container) && Enum.IsDefined(Priority) &&
                MediaPath(FinalFile) == FinalFile && Added != default);
            // Never reuse a workspace from a different installation. Cancelled is inert
            // even when a target profile has AutoResumeAfterRestart enabled.
            return new()
            {
                Id = Info.Id, SourceUrl = Info.Source, VideoId = Info.MediaId, Title = Info.Title, Channel = Info.Channel,
                QualityPresetId = Info.Quality, PlaylistImportId = Info.PlaylistImportId, PlaylistId = Info.PlaylistId,
                PlaylistTitle = Info.PlaylistTitle, PlaylistIndex = Info.PlaylistIndex, RequestedRange = Info.Range.Expand(),
                AddedAt = Added, CompletedAt = Completed, PreferredVideoContainer = Container, Priority = Priority,
                FinalFile = FinalFile.Length > 0 ? FinalFile : null, OutputOptions = Output,
                Status = Completed.HasValue ? DownloadStatus.Completed : DownloadStatus.Cancelled,
                StatusMessageKey = Completed.HasValue ? "Queue.Detail.Completed" : "Queue.Detail.Cancelled",
                StatusMessage = ""
            };
        }
    }

    private sealed record Past(Media Info, DateTimeOffset Completed, string FinalPath, bool Live,
        int? Part, bool Partial, double? DurationSeconds, long? Bytes, string? Sha256, string? PresetId)
    {
        internal DownloadHistoryEntry Expand()
        {
            Info.Validate(false);
            Require((PresetId is null || IsQuality(PresetId)) && MediaPath(FinalPath) == FinalPath &&
                (Sha256 is null || IsDigest(Sha256)) && Bytes is null or >= 0 && DurationSeconds is null or > 0 &&
                Part is null or > 0 && Completed != default);
            return new(Info.Id, Info.Title, Info.Source, Info.MediaId, Info.Channel, Info.Quality, FinalPath, Completed,
                "Completed", QualityPresetId: PresetId, PlaylistId: Info.PlaylistId, PlaylistTitle: Info.PlaylistTitle,
                PlaylistIndex: Info.PlaylistIndex, RequestedRange: Info.Range.Expand(), LivePartIndex: Part, WasLiveRecording: Live,
                WasPartial: Partial, DurationSeconds: DurationSeconds, FileSizeBytes: Bytes)
                { PlaylistImportId = Info.PlaylistImportId, FileSha256 = Sha256 };
        }
    }

    private sealed record Recording(Guid Id, string Source, string MediaId, string Title, string Channel, string Quality,
        PreferredVideoContainer Container, DateTimeOffset Created, TimeSpan Duration, bool Completed, int Part)
    {
        internal LiveSession Expand()
        {
            Require(Id != Guid.Empty && Source.Length != 0 && PublicUrl(Source) == Source &&
                MediaId == IdText(MediaId) && Title == PublicLabel(Title, "") && Channel == PublicLabel(Channel, "") &&
                IsQuality(Quality) && Enum.IsDefined(Container) && Created != default && Duration >= TimeSpan.Zero && Part > 0);
            return new()
            {
                Id = Id, SourceUrl = Source, MediaId = MediaId, Title = Title, Channel = Channel, QualityPresetId = Quality,
                Container = Container, CreatedAt = Created, RecordedDuration = Duration, PartIndex = Part, ResumeEnabled = false,
                State = Completed ? LiveSessionState.Completed : LiveSessionState.Cancelled
            };
        }
    }

    private sealed record BatchRow(Guid Id, string Url, string Title, string Quality, PreferredVideoContainer Container,
        Bounds Range, Guid? QueueId, bool Completed)
    {
        internal BatchImportEntry Expand(int ordinal)
        {
            Require(Id != Guid.Empty && Url.Length != 0 && PublicUrl(Url) == Url && Title == PublicLabel(Title, "") &&
                IsQuality(Quality) && Enum.IsDefined(Container) && QueueId != Guid.Empty);
            return new()
            {
                Id = Id, Ordinal = ordinal, Url = Url, Identity = BatchImportParser.Identity(Url), Source = new Uri(Url).Host,
                Title = Title, Quality = Quality, Container = Container, Range = Range.Expand(), QueueItemId = QueueId,
                Status = Completed ? BatchEntryStatus.Completed :
                    QueueId.HasValue ? BatchEntryStatus.AddedToQueue : BatchEntryStatus.Pending
            };
        }
    }

    private sealed record BatchGroup(Guid Id, string Title, DateTimeOffset Created, string Quality,
        PreferredVideoContainer Container, BatchRow[] Rows)
    {
        internal BatchImportSession Expand()
        {
            Require(Id != Guid.Empty && Created != default && Title == PublicLabel(Title, "") &&
                Enum.IsDefined(Container) && IsQuality(Quality) && Rows.Length <= BatchImportParser.MaximumEntries);
            return new()
            {
                Id = Id, ListName = Title, FileName = "Batch", CreatedAt = Created, DefaultQuality = Quality,
                DefaultContainer = Container, AutomaticRequested = false, DestinationConfirmed = false,
                Paused = true, WorkflowPhase = BatchWorkflowPhase.Paused
            };
        }
    }

    [GeneratedRegex(@"(?i)(?:secret|sekret|canary|password|passwd|authorization|cookie|bearer|token|credential|api[ _-]?key|private[ _-]?key|x-[\w-]+[: =]|signature|basic\s+[a-z0-9+/]{8,}|(?:https?|file)\s*:|://|www\.|[\w.-]+@[\w.-]+|[?&][^\s]*=|[a-z0-9_-]{48,}|%[0-9a-f]{2}|[a-z0-9_-]{8,}\.[a-z0-9_-]{8,}\.[a-z0-9_-]{8,})", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Sensitive();

    internal static string PublicLabel(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || value.Any(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)) return fallback;
        var text = value.Normalize(NormalizationForm.FormKC);
        return Sensitive().IsMatch(text) || text.Contains('=') || text.Contains(':') ? fallback : value.Trim();
    }

    private static string IdText(string? value) => value is { Length: > 0 and <= 128 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? PublicLabel(value, "") : "";

    private static bool IsQuality(string value) => QualityPreset.All.Any(q => q.Id == value);

    private static string PublicUrl(string? value)
    {
        if (value is not { Length: > 0 and <= 2048 } || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback || !uri.Host.Contains('.') ||
            !YtDlpMetadataService.TryValidateSourceUrl(value, out _, out _)) return "";
        // Reconstruct from a known route and an exact identifier. A clean-looking
        // arbitrary path can itself be a signed capability. Never export that path.
        string? id = null;
        if (uri.Host is "www.youtube.com" or "youtube.com" or "m.youtube.com")
        {
            if (uri.AbsolutePath == "/watch") id = System.Web.HttpUtility.ParseQueryString(uri.Query)["v"];
            else if (uri.AbsolutePath.Split('/') is ["", "live" or "shorts", var video]) id = video;
        }
        else if (uri.Host == "youtu.be" && uri.AbsolutePath.Split('/') is ["", var video]) id = video;
        else if (uri.Host is "vimeo.com" or "www.vimeo.com" && uri.AbsolutePath.Split('/') is ["", var number] &&
            number.Length is >= 1 and <= 12 && number.All(char.IsAsciiDigit))
            return "https://vimeo.com/" + number;
        return SavedListDiscovery.IsVideo(id) && IdText(id).Length == 11 ? "https://www.youtube.com/watch?v=" + id : "";
    }

    private static string MediaPath(string? value)
    {
        if (value is not { Length: > 3 and <= 512 } || PublicLabel(value[3..], "") != value[3..] ||
            Path.GetExtension(value).ToLowerInvariant() is not (".mp4" or ".mkv" or ".webm" or ".m4a" or ".mp3" or
                ".opus" or ".aac" or ".ogg" or ".wav" or ".flac" or ".mov" or ".avi" or ".m4v")) return "";
        try { return OrganizerPathSafety.LocalPath(value); }
        catch (IOException) { return ""; }
    }
}
