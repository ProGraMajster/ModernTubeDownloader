namespace ModernTubeDownloader.Models;

public enum MediaVerificationStatus { NotChecked, Verified, Warning, Failed, Unavailable }

public enum MediaVerificationCode
{
    Recognized, FileMissing, AccessDenied, FileUnavailable, UnsupportedFile,
    ToolUnavailable, Timeout, ProbeFailed, OutputLimit, InvalidOutput, NoStreams,
    DurationUnknown, ContainerMismatch, SizeChanged, DurationChanged, FileChanged
}

public sealed record MediaVerification(
    MediaVerificationStatus Status, MediaVerificationCode Code, DateTimeOffset VerifiedAt,
    string? ToolVersion = null, int? ExitCode = null, double? DurationSeconds = null,
    bool HasVideo = false, bool HasAudio = false);
