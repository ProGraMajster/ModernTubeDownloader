using Android.App;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Widget;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Android.Runtime.Poc;

[Activity(Name = "com.programajster.moderntubedownloader.runtimepoc.MainActivity", MainLauncher = true,
    Exported = true, Label = "MTD Runtime PoC", Theme = "@android:style/Theme.Material.Light.NoActionBar")]
public sealed class MainActivity : Activity
{
    private static PocSession? state;
    private PocSession Session => state!;
    private TextView device = null!, metadata = null!, status = null!, logs = null!;
    private EditText url = null!;
    private Spinner formats = null!;
    private ProgressBar progress = null!;
    private Button analyze = null!, download = null!, audio = null!, cancel = null!, fixture = null!, https = null!,
        open = null!, share = null!, export = null!, lifetime = null!;
    private CheckBox subtitles = null!;
    private IReadOnlyList<string> formatIds = [];
    private VideoMetadata? shownMetadata;
    private bool destroyed;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var newSession = state is null;
        state ??= new PocSession(this);
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var padding = (int)(16 * Resources!.DisplayMetrics!.Density);
        column.SetPadding(padding, padding, padding, padding);
        var scroll = new ScrollView(this);
        scroll.AddView(column);
        SetContentView(scroll);
        Text(column, "ModernTubeDownloader Runtime PoC", 22);
        device = Text(column, "", 14);
        url = new EditText(this) { Hint = "HTTPS media URL", Text = Session.Url, InputType = InputTypes.ClassText | InputTypes.TextVariationUri };
        url.SetSingleLine();
        url.TextChanged += (_, _) => Session.Url = url.Text ?? "";
        column.AddView(url);
        analyze = Button(column, "Analyze", Session.AnalyzeAsync);
        metadata = Text(column, "", 15);
        formats = new Spinner(this);
        formats.ItemSelected += (_, args) =>
        {
            if (args.Position < formatIds.Count) Session.SelectedFormat = formatIds[args.Position];
        };
        column.AddView(formats);
        subtitles = new CheckBox(this) { Text = "Convert and embed English subtitles in MKV", Checked = Session.EmbedSubtitles };
        subtitles.CheckedChange += (_, _) => Session.EmbedSubtitles = subtitles.Checked;
        column.AddView(subtitles);
        download = Button(column, "Download", () => Session.DownloadAsync(false));
        audio = Button(column, "Download Audio", () => Session.DownloadAsync(true));
        cancel = Button(column, "Cancel", () => { Session.Cancel(); return Task.CompletedTask; });
        progress = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 100 };
        column.AddView(progress);
        status = Text(column, "", 15);
        open = Button(column, "Open output", () => OpenOrShare(false));
        share = Button(column, "Share output", () => OpenOrShare(true));
        fixture = Button(column, "Run on-device test fixture", Session.FixtureSuiteAsync);
        lifetime = Button(column, "Run worker lifetime tests", Session.WorkerLifetimeSuiteAsync);
        https = Button(column, "Check HTTPS", Session.CheckHttpsAsync);
        export = Button(column, "Export diagnostics", () =>
        {
            Send(Session.Export(), true);
            return Task.CompletedTask;
        });
        logs = Text(column, "", 13);
        Session.Changed += OnUpdated;
        Refresh();
#if POC_EMULATOR
        if (newSession && Intent?.GetBooleanExtra("mtd_poc_fixture", false) == true)
            _ = Session.FixtureSuiteAsync();
        else if (newSession && Intent?.GetBooleanExtra("mtd_poc_https", false) == true)
            _ = Session.CheckHttpsAsync();
        else
#endif
        if (newSession)
            _ = Session.InitializeAsync();
    }

    protected override void OnDestroy()
    {
        destroyed = true;
        Session.Changed -= OnUpdated;
        if (IsFinishing) Session.Cancel();
        base.OnDestroy();
    }

    private void OnUpdated() => RunOnUiThread(() =>
    {
        if (!destroyed) Refresh();
    });

    private void Refresh()
    {
        var ready = Session.Versions;
        device.Text = $"{Build.Manufacturer} {Build.Model} · Android API {(int)Build.VERSION.SdkInt} · {Session.Abi ?? Build.SupportedAbis?.FirstOrDefault()}";
        if (ready is { } versions)
            device.Text += $"\nPython {versions.GetProperty("python").GetString()} · yt-dlp {versions.GetProperty("ytDlp").GetString()}" +
                $"\nFFmpeg {versions.GetProperty("ffmpeg").GetString()} · FFprobe {versions.GetProperty("ffprobe").GetString()}" +
                $"\nQuickJS-ng {versions.GetProperty("quickJs").GetString()} · EJS {versions.GetProperty("ejs").GetString()}" +
                $" · {versions.GetProperty("pageSize").GetInt32() / 1024} KiB pages\nRuntime ready";
        status.Text = Session.Status + (Session.Speed.Length > 0 ? $" · {Session.Speed}" : "");
        progress.Progress = Session.Progress;
        url.Enabled = analyze.Enabled = fixture.Enabled = lifetime.Enabled = https.Enabled = !Session.Busy;
        download.Enabled = audio.Enabled = formats.Enabled = subtitles.Enabled = !Session.Busy && Session.Metadata is not null;
        cancel.Enabled = Session.Busy;
        open.Enabled = share.Enabled = Session.Output is not null;
        export.Enabled = Session.Diagnostics.Count > 0;
        if (!ReferenceEquals(shownMetadata, Session.Metadata))
        {
            var current = Session.Metadata;
            shownMetadata = current;
            metadata.Text = current is null ? "" : $"{current.Title} ({current.Formats.Count} formats)";
            var choices = current?.Formats.Where(format => PocSession.SafeFormat(format.Id)).ToArray() ?? [];
            formatIds = new[] { "" }.Concat(choices.Select(format => format.Id)).ToArray();
            formats.Adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerDropDownItem,
                new[] { "Best (shared selector)" }.Concat(choices.Select(format =>
                    $"{format.Id} · {format.Extension} · {format.Resolution ?? (format.HasAudio ? "Audio" : "Video")}")).ToArray());
            formats.SetSelection(Math.Max(0, Array.IndexOf(formatIds.ToArray(), Session.SelectedFormat)));
        }
        logs.Text = string.Join('\n', Session.Diagnostics.TakeLast(14).Select(row => $"{row.Time[11..19]}  {row.Code}"));
    }

    private Task OpenOrShare(bool shareOutput)
    {
        if (Session.Output is { } artifact) Send(Path.Combine(artifact.Directory, artifact.Name), shareOutput);
        return Task.CompletedTask;
    }

    private void Send(string path, bool shareOutput)
    {
        var uri = OutputProvider.ForPath(path);
        var type = ContentResolver!.GetType(uri) ?? "application/octet-stream";
        using var intent = new Intent(shareOutput ? Intent.ActionSend : Intent.ActionView);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        intent.ClipData = ClipData.NewRawUri(Path.GetFileName(path), uri);
        if (shareOutput)
        {
            intent.SetType(type);
            intent.PutExtra(Intent.ExtraStream, uri);
        }
        else
            intent.SetDataAndType(uri, type);
        try { StartActivity(Intent.CreateChooser(intent, shareOutput ? "Share file" : "Open file")); }
        catch (ActivityNotFoundException) { Toast.MakeText(this, "No app can open this file", ToastLength.Short)!.Show(); }
    }

    private TextView Text(LinearLayout column, string value, float size)
    {
        var label = new TextView(this) { Text = value, TextSize = size };
        column.AddView(label);
        return label;
    }

    private Button Button(LinearLayout column, string title, Func<Task> command)
    {
        var button = new Button(this) { Text = title };
        button.SetAllCaps(false);
        button.Click += async (_, _) => await command();
        column.AddView(button);
        return button;
    }
}
