using Android.App;
using Android.Content;
using Android.Database;
using Android.OS;
using Uri = Android.Net.Uri;

namespace ModernTubeDownloader.Android.Runtime;

public abstract class VerifiedOutputProvider : ContentProvider
{
    public static bool Open(Activity activity, RuntimeArtifact artifact, bool share, string chooserTitle) =>
        Open(activity, Path.Combine(artifact.Directory, artifact.Name), share, chooserTitle);

    public static bool Open(Activity activity, string path, bool share, string chooserTitle)
    {
        using var uri = ForPath(activity, path);
        try
        {
            var mime = activity.ContentResolver!.GetType(uri) ?? "application/octet-stream";
            using var intent = new Intent(share ? Intent.ActionSend : Intent.ActionView);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            intent.ClipData = ClipData.NewRawUri(Path.GetFileName(path), uri);
            if (share)
            {
                intent.SetType(mime);
                intent.PutExtra(Intent.ExtraStream, uri);
            }
            else intent.SetDataAndType(uri, mime);
            using var chooser = Intent.CreateChooser(intent, chooserTitle);
            activity.StartActivity(chooser);
            return true;
        }
        catch (Exception error) when (error is ActivityNotFoundException or Java.IO.FileNotFoundException)
        {
            return false;
        }
    }

    private static Uri ForPath(Context context, string path)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(path)!);
        return new Uri.Builder().Scheme("content")!.Authority(context.PackageName + ".outputs")!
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

    protected virtual string? LocateCompleted(Guid jobId, string name) => null;

    private string Locate(Uri uri)
    {
        if (uri.PathSegments is { Count: 3 } published && published[0] == "completed" &&
            Guid.TryParseExact(published[1], "N", out var jobId) && ValidFile(published[2]))
            return LocateCompleted(jobId, published[2]) ?? throw new Java.IO.FileNotFoundException("Output is unavailable.");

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
