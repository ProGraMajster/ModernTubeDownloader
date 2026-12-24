using System.Globalization;
using System.Text.Json.Serialization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Authentication;

namespace ModernTubeDownloader.Settings;

public enum FileConflictBehavior
{
    Rename,
    Overwrite,
    Fail
}

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

public sealed class AppSettings : IJsonOnDeserializing, IJsonOnDeserialized
{
    private readonly object legacyArgumentsGate = new();
    private LegacyYtDlpConfiguration legacyArguments = new(string.Empty, Guid.Empty);
    private bool loadingLegacyArguments;

    void IJsonOnDeserializing.OnDeserializing() => loadingLegacyArguments = true;
    void IJsonOnDeserialized.OnDeserialized() => loadingLegacyArguments = false;
    public CommandPaletteShortcut PaletteShortcut { get; set; }
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? AdditionalSettings { get; set; }
    public StartupSettings Startup { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();
    public DiagnosticSettings Diagnostics { get; set; } = new();
    public NotificationSettings Notifications { get; set; } = new();
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;
    public string Language { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("pl", StringComparison.OrdinalIgnoreCase)
        ? "pl"
        : "en";

    public string TemporaryDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ModernTubeDownloader", "Temp");

    public string FinalOutputDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "YouTube");

    public string DefaultQualityPresetId { get; set; } = "best";
    public PreferredVideoContainer PreferredVideoContainer { get; set; } = PreferredVideoContainer.Auto;
    public bool BrowserIntegrationEnabled { get; set; } = true;
    public bool EnableWebRemote { get; set; }
    public bool WebRemoteRequireAuthentication { get; set; } = true;
    public bool WebRemoteShareReadiness { get; set; }
    public bool WebRemoteUseHttps { get; set; }
    public int WebRemotePort { get; set; } = 18765;
    // Explicit address selection prevents accidentally binding VPN, public or wildcard interfaces.
    public string WebRemoteBindAddress { get; set; } = "127.0.0.1";
    public bool KeepTemporaryFilesAfterSuccessfulMerge { get; set; }
    public int MaxSimultaneousDownloads { get; set; } = 1;
    public bool RetryFailedDownloads { get; set; } = true;
    public bool AllowMetadataOnlyAnalysis { get; set; }
    public int AdditionalRetryAttempts { get; set; } = 2;
    public bool ResumeInterruptedDownloads { get; set; } = true;
    public bool PreservePartialDownloadsOnFailure { get; set; } = true;
    public bool AutoResumeAfterRestart { get; set; }
    public int MinimumLiveCheckSeconds { get; set; } = 30;
    public int MaximumLiveCheckSeconds { get; set; } = 60;
    public int MaxSimultaneousLiveRecordings { get; set; } = 1;
    public bool PreservePartialLiveOnFailure { get; set; } = true;
    public bool ResumeLiveOnFailure { get; set; } = true;
    public bool AutoResumeLiveAfterRestart { get; set; }
    public bool PreservePartialLiveOnCancel { get; set; }
    public bool EnableInterDownloadDelay { get; set; }
    public int MinimumInterDownloadDelaySeconds { get; set; } = 3;
    public int MaximumInterDownloadDelaySeconds { get; set; } = 20;
    public bool QueuePaused { get; set; }
    public bool ShowQueuePositionNumbers { get; set; } = true;
    public bool UseCustomYtDlp { get; set; }
    public bool AutoCleanManagedTools { get; set; } = true;
    public string? CustomYtDlpPath { get; set; }
    public bool ExpertCacheEnabled { get; set; }
    public bool UseCustomFfmpeg { get; set; }
    public string? CustomFfmpegPath { get; set; }
    public string? CustomFfprobePath { get; set; }
    public bool AutoVerifyCompletedMedia { get; set; }
    public bool UseCustomDeno { get; set; }
    public string? CustomDenoPath { get; set; }

    // Legacy JSON properties remain readable so existing users keep their paths.
    public string? YtDlpPath
    {
        get => CustomYtDlpPath;
        set
        {
            CustomYtDlpPath = value;
            if (!string.IsNullOrWhiteSpace(value)) UseCustomYtDlp = true;
        }
    }

    public string? FfmpegPath
    {
        get => CustomFfmpegPath;
        set
        {
            CustomFfmpegPath = value;
            if (!string.IsNullOrWhiteSpace(value)) UseCustomFfmpeg = true;
        }
    }
    public string FilenameTemplate { get; set; } = "%(title).160s [%(id)s].%(ext)s";
    public bool OverwriteExistingFiles { get; set; }
    public FileConflictBehavior ConflictBehavior { get; set; } = FileConflictBehavior.Rename;
    public bool StoreMetadataJson { get; set; } = true;
    public bool SetFileCreationTimeFromMediaPublishDate { get; set; } = true;
    public bool SaveMetadataJsonSidecar { get; set; } = true;
    public bool DownloadThumbnail { get; set; } = true;
    internal const int DefaultThumbnailDiskBudgetMiB = 256;
    internal const int MaximumThumbnailDiskBudgetMiB = 4096;
    public int ThumbnailDiskBudgetMiB { get; set; } = DefaultThumbnailDiskBudgetMiB;
    public string CustomYtDlpArguments
    {
        get => LegacyArguments.Value;
        set
        {
            lock (legacyArgumentsGate)
            {
                var normalized = value ?? string.Empty;
                if (!string.Equals(legacyArguments.Value, normalized, StringComparison.Ordinal))
                    legacyArguments = new(normalized, loadingLegacyArguments ? legacyArguments.Revision : Guid.NewGuid());
            }
        }
    }

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Guid CustomYtDlpArgumentsRevision
    {
        get => LegacyArguments.Revision;
        private set
        {
            lock (legacyArgumentsGate) legacyArguments = legacyArguments with { Revision = value };
        }
    }

    internal LegacyYtDlpConfiguration LegacyArguments
    {
        get { lock (legacyArgumentsGate) return legacyArguments; }
    }

    internal AppSettings CopyForPersistence()
    {
        lock (legacyArgumentsGate) return (AppSettings)MemberwiseClone();
    }

    public SubtitleOptions SubtitleDefaults { get; set; } = new();
    public bool UseCookieFile { get; set; }
    // Null migrates old UseCookieFile; explicit None never falls back to another source.
    public AuthenticationSource? CookieSource { get; set; }
    public string? CookieFilePath { get; set; }
    public SponsorBlockOptions SponsorBlockDefaults { get; set; } = new();
}
