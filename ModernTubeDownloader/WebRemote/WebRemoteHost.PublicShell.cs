using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ModernTubeDownloader.WebRemote;

public sealed partial class WebRemoteHost
{
    private sealed record PublicAsset(string Type, byte[] Body);
    private sealed record PublicShell(Dictionary<string, PublicAsset> Assets, string Revision, byte[] Worker);
    private static readonly Lazy<PublicShell> Shell = new(CreatePublicShell);

    private static void MapPublicShell(WebApplication app)
    {
        var shell = Shell.Value;
        foreach (var (path, asset) in shell.Assets)
        {
            app.MapGet(path, (HttpContext context) =>
            {
                if (context.Request.Path.Value == path && !context.Request.QueryString.HasValue)
                {
                    context.Response.Headers.CacheControl = "public, max-age=0, must-revalidate";
                    context.Response.Headers["X-MTD-Public-Revision"] = shell.Revision;
                }
                return Results.Bytes(asset.Body, asset.Type);
            });
        }
        app.MapGet("/sw.js", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            return Results.Bytes(shell.Worker, "text/javascript; charset=utf-8");
        });
    }

    private static PublicShell CreatePublicShell()
    {
        static byte[] Embedded(string name)
        {
            using var stream = typeof(WebRemoteHost).Assembly.GetManifestResourceStream($"ModernTubeDownloader.WebRemote.wwwroot.{name}")
                ?? throw new InvalidOperationException($"Missing web remote resource: {name}");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }

        // Only immutable assets shared by all profiles may be added here.
        var assets = new Dictionary<string, PublicAsset>(StringComparer.Ordinal)
        {
            ["/"] = new("text/html; charset=utf-8", Embedded("index.html")),
            ["/locales.json"] = new("application/json; charset=utf-8",
                JsonSerializer.SerializeToUtf8Bytes(RemoteLocalizationCatalog.Current.Value, JsonSerializerOptions.Web)),
            ["/manifest.webmanifest"] = new("application/manifest+json", Embedded("manifest.webmanifest"))
        };
        foreach (var name in new[] { "app.css", "remote-queue.css", "time-input.css" })
            assets.Add("/" + name, new("text/css; charset=utf-8", Embedded(name)));
        foreach (var name in new[] { "time-input.js", "i18n.js", "support.js", "app.js" })
            assets.Add("/" + name, new("text/javascript; charset=utf-8", Embedded(name)));
        foreach (var name in new[] { "icon-192.png", "icon-512.png", "icon-maskable-512.png" })
            assets.Add("/" + name, new("image/png", WebRemotePwaIcons.Get(name)));

        var template = Embedded("sw.js");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, asset) in assets.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{path}\0{asset.Type}\0"));
            hash.AppendData(SHA256.HashData(asset.Body));
        }
        hash.AppendData(template);
        var revision = Convert.ToHexStringLower(hash.GetHashAndReset());
        var worker = Encoding.UTF8.GetString(template).Replace("__MTD_PUBLIC_REVISION__", revision, StringComparison.Ordinal);
        return new(assets, revision, Encoding.UTF8.GetBytes(worker));
    }
}
