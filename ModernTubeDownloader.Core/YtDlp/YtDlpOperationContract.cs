namespace ModernTubeDownloader.Core.YtDlp;

public enum YtDlpOperation { Metadata, SourcePreview, PlaylistMetadata, Vod, LiveCapture, Subtitles, LiveProbe, ExpertCli }
public enum YtDlpResultKind { MetadataJson, MediaFile, LivePart, SubtitleFiles, EmbeddedSubtitleStream }

[Flags]
public enum YtDlpToolRequirement { None = 0, YtDlp = 1, JavaScript = 2, Ffmpeg = 4, Ffprobe = 8 }

public sealed record YtDlpOperationContract(YtDlpOperation Operation, YtDlpResultKind Result,
    YtDlpToolRequirement RequiredTools)
{
    public static YtDlpOperationContract For(YtDlpOperation operation, bool requiresFfmpeg = false)
    {
        var result = operation switch
        {
            YtDlpOperation.Metadata or YtDlpOperation.SourcePreview or YtDlpOperation.PlaylistMetadata or YtDlpOperation.LiveProbe =>
                YtDlpResultKind.MetadataJson,
            YtDlpOperation.Vod => YtDlpResultKind.MediaFile,
            YtDlpOperation.LiveCapture => YtDlpResultKind.LivePart,
            YtDlpOperation.Subtitles => YtDlpResultKind.SubtitleFiles,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        var tools = YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript;
        if (requiresFfmpeg || operation == YtDlpOperation.LiveCapture)
            tools |= YtDlpToolRequirement.Ffmpeg;
        return new(operation, result, tools);
    }
}
