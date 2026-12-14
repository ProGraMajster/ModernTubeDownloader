namespace ModernTubeDownloader.Models;

public static class MediaSourceAddress
{
    public static bool IsHttpMediaAddress(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var address) &&
        address.Scheme is "http" or "https" && address.Host.Length != 0 && address.UserInfo.Length == 0;
}
