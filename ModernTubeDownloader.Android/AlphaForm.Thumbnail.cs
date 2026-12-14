using ModernFormsNext;
using ModernFormsNext.WindowKit.Backend.Android;
using ModernTubeDownloader.Android.Runtime;
using SkiaSharp;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm
{
    private const int ThumbnailByteLimit = 1024 * 1024;
    private static readonly HttpClient thumbnailClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });
    private PictureBox? thumbnailView;
    private SKBitmap? thumbnail;
    private CancellationTokenSource? thumbnailRequest;

    private void AddThumbnail(MobileFlow page, string? address)
    {
        if (address is null || !RuntimeSession.IsSupportedSource(address)) return;
        var picture = new PictureBox
        {
            SizeMode = PictureBoxSizeMode.Zoom,
            AccessibleName = L("Media thumbnail", "Miniatura materiału"),
            Visible = false
        };
        MakeTransparent(picture);
        page.Add(picture, 115);
        thumbnailView = picture;
        thumbnailRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        thumbnailRequest.CancelAfter(TimeSpan.FromSeconds(6));
        _ = LoadThumbnailAsync(new Uri(address), picture, thumbnailRequest.Token);
    }

    private async Task LoadThumbnailAsync(Uri address, PictureBox picture, CancellationToken token)
    {
        SKBitmap? decoded = null;
        try
        {
            decoded = await Task.Run(() => DownloadThumbnailAsync(address, token), token).ConfigureAwait(false);
            if (decoded is null) return;
            await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(picture, thumbnailView) || picture.Disposing) return;
                thumbnail = decoded;
                picture.Image = decoded;
                picture.Visible = true;
                decoded = null;
            }, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException) { }
        finally { decoded?.Dispose(); }
    }

    private static async Task<SKBitmap?> DownloadThumbnailAsync(Uri uri, CancellationToken token)
    {
        using var response = await thumbnailClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > ThumbnailByteLimit ||
            response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp")) return null;
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is var length && length > 0)
        {
            if (data.Length + length > ThumbnailByteLimit) return null;
            data.Write(buffer, 0, length);
        }
        data.Position = 0;
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width > 2048 || codec.Info.Height > 2048 ||
            (long)codec.Info.Width * codec.Info.Height > 2_500_000) return null;
        token.ThrowIfCancellationRequested();
        var dimensions = codec.GetScaledDimensions(Math.Min(1f, 512f / Math.Max(codec.Info.Width, codec.Info.Height)));
        return SKBitmap.Decode(codec, codec.Info.WithSize(dimensions));
    }

    private void ReleaseThumbnail()
    {
        thumbnailRequest?.Cancel();
        thumbnailRequest?.Dispose();
        thumbnailRequest = null;
        if (thumbnailView is not null) thumbnailView.Image = null;
        thumbnailView = null;
        thumbnail?.Dispose();
        thumbnail = null;
    }
}
