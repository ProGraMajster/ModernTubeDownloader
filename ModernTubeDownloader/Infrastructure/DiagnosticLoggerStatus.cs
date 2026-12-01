namespace ModernTubeDownloader.Infrastructure;

internal sealed record DiagnosticLoggerStatus(DiagnosticLevel Level, int Error, int LastFailure, long Written,
    long DroppedNormal, long DroppedPriority, int SegmentsOpened, int Pending, DateTimeOffset? LastWrite);
