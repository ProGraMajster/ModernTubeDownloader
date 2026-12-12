namespace ModernTubeDownloader.Settings;

internal sealed record LegacyYtDlpConfiguration(string Value, Guid Revision)
{
    public bool IsActive => !string.IsNullOrWhiteSpace(Value);
    public override string ToString() => "Legacy yt-dlp configuration";
}
