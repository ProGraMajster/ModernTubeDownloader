using SkiaSharp;

namespace ModernTubeDownloader.WebRemote;

/// <summary>Fixed public install artwork from the application's embedded brand resource.</summary>
internal static class WebRemotePwaIcons
{
    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> Pngs = new(Create);

    internal static byte[] Get(string name) => Pngs.Value[name];

    private static IReadOnlyDictionary<string, byte[]> Create()
    {
        using var stream = typeof(WebRemotePwaIcons).Assembly.GetManifestResourceStream("ModernTubeDownloader.Assets.AppIcon.png")
            ?? throw new InvalidOperationException("Missing embedded MTD branding.");
        using var source = SKBitmap.Decode(stream) ?? throw new InvalidDataException("Invalid MTD branding.");
        return new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["icon-192.png"] = Encode(source, 192, 192),
            ["icon-512.png"] = Encode(source, 512, 512),
            ["icon-maskable-512.png"] = Encode(source, 512, 352)
        };
    }

    private static byte[] Encode(SKBitmap source, int size, int artworkSize)
    {
        using var artwork = source.Resize(new SKSizeI(artworkSize, artworkSize), new SKSamplingOptions(SKCubicResampler.Mitchell))
            ?? throw new InvalidOperationException("Failed to resize MTD branding.");
        using var image = SKImage.FromBitmap(artwork);
        if (artworkSize == size) return EncodePng(image);

        // The maskable icon has an opaque, full-bleed background. The rounded
        // brand artwork stays inside the central 80% diameter safe circle.
        using var background = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(background))
        {
            canvas.Clear(new SKColor(0x08, 0x0F, 0x20));
            var inset = (size - artworkSize) / 2;
            canvas.DrawImage(image, inset, inset);
        }
        using var maskable = SKImage.FromBitmap(background);
        return EncodePng(maskable);
    }

    private static byte[] EncodePng(SKImage image)
    {
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
