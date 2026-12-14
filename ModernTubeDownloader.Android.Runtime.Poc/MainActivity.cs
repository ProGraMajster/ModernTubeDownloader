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
    private static RuntimeSession? state;
    private RuntimeSession Session => state!;
    private static string draft = "", selected = "";
    private static bool embedSubtitles;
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
        state ??= new RuntimeSession(this);
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var padding = (int)(16 * Resources!.DisplayMetrics!.Density);
        column.SetPadding(padding, padding, padding, padding);
        var scroll = new ScrollView(this);
        scroll.AddView(column);
        SetContentView(scroll);
        Text(column, "ModernTubeDownloader Runtime PoC", 22);
        device = Text(column, "", 14);
        url = new EditText(this) { Hint = "HTTPS media URL", Text = draft, InputType = InputTypes.ClassText | InputTypes.TextVariationUri };
        url.SetSingleLine();
        url.TextChanged += (_, _) => draft = url.Text ?? "";
        column.AddView(url);
        analyze = Button(column, "Analyze", () => { selected = ""; return Session.AnalyzeAsync(draft); });
        metadata = Text(column, "", 15);
        formats = new Spinner(this);
        formats.ItemSelected += (_, args) =>
        {
            if (args.Position < formatIds.Count) selected = formatIds[args.Position];
        };
        column.AddView(formats);
        subtitles = new CheckBox(this) { Text = "Convert and embed English subtitles in MKV", Checked = embedSubtitles };
        subtitles.CheckedChange += (_, _) => embedSubtitles = subtitles.Checked;
        column.AddView(subtitles);
        download = Button(column, "Download", () => DownloadAsync(false));
        audio = Button(column, "Download Audio", () => DownloadAsync(true));
        cancel = Button(column, "Cancel", () => { Session.Cancel(Session.Snapshot.Id); return Task.CompletedTask; });
        progress = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 100 };
        column.AddView(progress);
        status = Text(column, "", 15);
        open = Button(column, "Open output", () => OpenOrShare(false));
        share = Button(column, "Share output", () => OpenOrShare(true));
        fixture = Button(column, "Run on-device test fixture", Session.FixtureSuiteAsync);
        lifetime = Button(column, "Run worker lifetime tests", Session.WorkerLifetimeSuiteAsync);
        https = Button(column, "Check HTTPS", Session.CheckHttpsAsync);
        export = Button(column, "Export diagnostics", async () =>
        {
            var path = await Task.Run(Session.Export);
            if (!destroyed) Send(path, true);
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
        if (IsFinishing) Session.Cancel(Session.Snapshot.Id);
        base.OnDestroy();
    }

    private void OnUpdated() => RunOnUiThread(() =>
    {
        if (!destroyed) Refresh();
    });

    private void Refresh()
    {
        var snapshot = Session.Snapshot;
        var ready = snapshot.Versions;
        device.Text = $"{Build.Manufacturer} {Build.Model} · Android API {(int)Build.VERSION.SdkInt} · {snapshot.Abi ?? Build.SupportedAbis?.FirstOrDefault()}";
        if (ready is { } versions)
            device.Text += $"\nPython {versions.GetProperty("python").GetString()} · yt-dlp {versions.GetProperty("ytDlp").GetString()}" +
                $"\nFFmpeg {versions.GetProperty("ffmpeg").GetString()} · FFprobe {versions.GetProperty("ffprobe").GetString()}" +
                $"\nQuickJS-ng {versions.GetProperty("quickJs").GetString()} · EJS {versions.GetProperty("ejs").GetString()}" +
                $" · {versions.GetProperty("pageSize").GetInt32() / 1024} KiB pages\nRuntime ready";
        status.Text = snapshot.Stage.ToString() + (snapshot.Error is { } error ? $" ({error})" : "") +
            (snapshot.Transfer?.BytesPerSecond is double speed ? $" · {speed / 1024:F1} KiB/s" : "");
        progress.Progress = snapshot.Stage == RuntimeStage.Complete ? 100 : snapshot.Transfer?.Percent ?? 0;
        url.Enabled = analyze.Enabled = fixture.Enabled = lifetime.Enabled = https.Enabled = !snapshot.Busy;
        download.Enabled = audio.Enabled = formats.Enabled = subtitles.Enabled = !snapshot.Busy && snapshot.Metadata is not null;
        cancel.Enabled = snapshot.Busy;
        open.Enabled = share.Enabled = snapshot.Output is not null;
        export.Enabled = Session.Diagnostics.Count > 0;
        if (!ReferenceEquals(shownMetadata, snapshot.Metadata))
        {
            var current = snapshot.Metadata;
            shownMetadata = current;
            metadata.Text = current is null ? "" : $"{current.Title} ({current.Formats.Count} formats)";
            var choices = current?.Formats.Where(RuntimeSession.IsSelectableFormat).ToArray() ?? [];
            formatIds = new[] { "" }.Concat(choices.Select(format => format.Id)).ToArray();
            formats.Adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerDropDownItem,
                new[] { "Best (shared selector)" }.Concat(choices.Select(format =>
                    $"{format.Id} · {format.Extension} · {format.Resolution ?? (format.HasAudio ? "Audio" : "Video")}")).ToArray());
            formats.SetSelection(Math.Max(0, Array.IndexOf(formatIds.ToArray(), selected)));
        }
        logs.Text = string.Join('\n', Session.Diagnostics.TakeLast(14).Select(row => $"{row.Time[11..19]}  {row.Code}"));
    }

    private Task DownloadAsync(bool audio) => Session.Snapshot.Metadata is { } current
        ? Session.DownloadAsync(draft, current, audio, audio ? "" : selected, embedSubtitles) : Task.CompletedTask;

    private Task OpenOrShare(bool shareOutput)
    {
        if (Session.Snapshot.Output is { } artifact) Send(Path.Combine(artifact.Directory, artifact.Name), shareOutput);
        return Task.CompletedTask;
    }

    private void Send(string path, bool shareOutput)
    {
        if (!VerifiedOutputProvider.Open(this, path, shareOutput, shareOutput ? "Share file" : "Open file"))
            Toast.MakeText(this, "No app can open this file", ToastLength.Short)!.Show();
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
