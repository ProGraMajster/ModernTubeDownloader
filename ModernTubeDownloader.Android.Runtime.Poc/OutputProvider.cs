using Android.App;
using Android.Content;
using Android.Database;
using Android.OS;
using Uri = Android.Net.Uri;

namespace ModernTubeDownloader.Android.Runtime.Poc;

[ContentProvider(new[] { Authority }, Name = "com.programajster.moderntubedownloader.runtimepoc.OutputProvider",
    Exported = false, GrantUriPermissions = true)]
public sealed class OutputProvider : ContentProvider
{
    private const string Authority = "com.programajster.moderntubedownloader.runtimepoc.outputs";

    internal static Uri ForPath(string path)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(path)!);
        return new Uri.Builder().Scheme("content")!.Authority(Authority)!
            .AppendPath(directory.Parent!.Name)!.AppendPath(directory.Name)!
            .AppendPath(Path.GetFileName(path))!.Build()!;
    }

    internal static bool ValidFile(string name) =>
        name is "media.mp4" or "media.mkv" or "media.webm" or "media.m4a" or "media.opus" or "media.mp3";

    public override bool OnCreate() => true;

    public override string GetType(Uri uri) => Path.GetExtension(Locate(uri)) switch
    {
        ".mp4" => "video/mp4",
        ".mkv" => "video/x-matroska",
        ".webm" => "video/webm",
        ".m4a" => "audio/mp4",
        ".mp3" => "audio/mpeg",
        ".opus" => "audio/opus",
        _ => "application/json"
    };

    public override ICursor Query(Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        var file = new FileInfo(Locate(uri));
        var columns = projection ?? ["_display_name", "_size"];
        var cursor = new MatrixCursor(columns);
        cursor.AddRow(columns.Select<string, Java.Lang.Object?>(column => column switch
        {
            "_display_name" => new Java.Lang.String(file.Name),
            "_size" => Java.Lang.Long.ValueOf(file.Length),
            _ => null
        }).ToArray()!);
        return cursor;
    }

    public override ParcelFileDescriptor? OpenFile(Uri uri, string mode)
    {
        if (mode != "r") throw new Java.Lang.SecurityException("Only read grants are supported.");
        using var file = new Java.IO.File(Locate(uri));
        return ParcelFileDescriptor.Open(file, ParcelFileMode.ReadOnly);
    }

    private string Locate(Uri uri)
    {
        if (uri.PathSegments is not { Count: 3 } segments || !Guid.TryParseExact(segments[1], "N", out _) ||
            !(segments[0] == "operations" && ValidFile(segments[2]) ||
              segments[0] == "reports" && segments[2] == "diagnostics.json"))
            throw new Java.IO.FileNotFoundException("Invalid output identifier.");
        var folder = Path.Combine(Context!.FilesDir!.AbsolutePath, segments[0], segments[1]);
        var file = Path.Combine(folder, segments[2]);
        if (!File.Exists(file) || (segments[0] == "operations" &&
            (!File.Exists(Path.Combine(folder, ".verified")) || File.ReadAllText(Path.Combine(folder, ".verified")) != segments[2])))
            throw new Java.IO.FileNotFoundException("Output is unavailable.");
        return file;
    }

    public override Uri? Insert(Uri uri, ContentValues? values) => throw new NotSupportedException();
    public override int Delete(Uri uri, string? selection, string[]? selectionArgs) => throw new NotSupportedException();
    public override int Update(Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => throw new NotSupportedException();
}
