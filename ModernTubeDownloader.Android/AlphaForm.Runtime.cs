using ModernFormsNext;
using ModernFormsNext.Virtualization;
using ModernFormsNext.WindowKit.Backend.Android;
using ModernTubeDownloader.Android.Runtime;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using Size = System.Drawing.Size;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm
{
    private Action<RuntimeSnapshot>? renderRuntime;
    private int runtimeUpdatePending;
    private string setupAddress = "", selectedFormat = "";
    private bool embedCaptions;

    private RuntimeSession Runtime => application.Runtime;

    private void OnRuntimeChanged()
    {
        if (Interlocked.Exchange(ref runtimeUpdatePending, 1) != 0) return;
        AndroidWindowKit.Current.Dispatcher.Post(() =>
        {
            Interlocked.Exchange(ref runtimeUpdatePending, 0);
            if (!lifetime.IsCancellationRequested) RefreshRuntimeView();
        });
    }

    private void RefreshRuntimeView() => renderRuntime?.Invoke(Runtime.Snapshot);

    private void HideKeyboard()
    {
        var activity = AndroidWindowKit.Current.ActivityTracker.CurrentActivity;
        if (activity?.Window?.DecorView?.WindowToken is { } token &&
            activity.GetSystemService(global::Android.Content.Context.InputMethodService) is
                global::Android.Views.InputMethods.InputMethodManager ime)
            ime.HideSoftInputFromWindow(token, 0);
    }

    private void AddRuntimeStatus(MobileFlow page)
    {
        var status = Caption("", 11, muted: true, wrap: true);
        status.AccessibleAutomationId = "RuntimeStatus";
        var retry = ActionButton(L("Retry runtime setup", "Ponów przygotowanie"), "RetryRuntime");
        retry.Click += (_, _) => _ = Runtime.InitializeAsync();
        page.Add(status, 65);
        page.Add(retry, 43);
        renderRuntime = snapshot =>
        {
            SetLabel(status, RuntimeSummary(snapshot));
            retry.Visible = !snapshot.Busy && !snapshot.Ready && snapshot.Error is not null;
        };
        RefreshRuntimeView();
    }

    private string RuntimeSummary(RuntimeSnapshot snapshot)
    {
        if (snapshot.Versions is { } versions)
            return L("Runtime ready", "Runtime gotowy") +
                $" · yt-dlp {Component(versions, "ytDlp")} · Python {Component(versions, "python")}\n" +
                $"FFmpeg / FFprobe {Component(versions, "ffmpeg")}\n" +
                $"QuickJS-ng {Component(versions, "quickJs")} · EJS {Component(versions, "ejs")}";
        return snapshot.Error is { } error
            ? L($"Runtime could not start ({error}).", $"Nie udało się uruchomić runtime’u ({error}).")
            : L("Preparing and checking packaged tools…", "Przygotowywanie i weryfikacja narzędzi…");
    }

    private static string? Component(System.Text.Json.JsonElement versions, string name) =>
        versions.GetProperty(name).GetString();

    private void ShowSetup()
    {
        details = true;
        formatPicker = false;
        Replace(DownloadSetup);
    }

    private VideoMetadata? MetadataForSetup(RuntimeSnapshot snapshot) =>
        Runtime.HasAnalysisFor(setupAddress) ? snapshot.Metadata : null;

    private Control DownloadSetup()
    {
        var snapshot = Runtime.Snapshot;
        var metadata = MetadataForSetup(snapshot);
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("Download setup", "Konfiguracja pobierania"), 21, bold: true), 40);
        var sourceHost = new Uri(setupAddress).Host;
        var back = ActionButton(L("Edit address", "Edytuj adres"), "EditAddress");
        back.Click += (_, _) => Navigate(AlphaTab.Home);
        var analyze = ActionButton(metadata is null ? L("Analyze", "Analizuj") : L("Analyze again", "Analizuj ponownie"),
            "AnalyzeSource", primary: metadata is null);
        analyze.Click += (_, _) =>
        {
            selectedFormat = "";
            embedCaptions = false;
            _ = Runtime.AnalyzeAsync(setupAddress);
        };
        page.AddPair(back, analyze, 45);
        var status = Caption("", 11, muted: true, wrap: true);
        status.AccessibleAutomationId = "AnalysisStatus";
        var cancel = ActionButton(L("Cancel analysis", "Anuluj analizę"), "CancelAnalysis");
        cancel.Click += (_, _) =>
        {
            var current = Runtime.Snapshot;
            if (current.Operation == RuntimeOperation.Analyze) Runtime.Cancel(current.Id);
        };
        page.Add(status, 48);
        page.Add(cancel, 45);
        if (metadata is not null)
        {
            page.Add(Caption(metadata.Title, 20, bold: true, wrap: true), metadata.Title.Length > 42 ? 55 : 39);
            var author = metadata.Channel ?? metadata.Uploader;
            var duration = metadata.DurationSeconds is double seconds && seconds is >= 0 and < 31536000
                ? $"{TimeSpan.FromSeconds(seconds):c}" : L("Duration unavailable", "Czas niedostępny");
            var source = string.Join(" · ", new[] { author, duration, metadata.Extractor, sourceHost }.Where(value => !string.IsNullOrEmpty(value)));
            page.Add(Caption(source, 11, muted: true, wrap: true), source.Length > 58 ? 43 : 32);
            AddThumbnail(page, metadata.ThumbnailUrl);
            AddDownloadChoices(page, metadata);
        }
        renderRuntime = current =>
        {
            if (!ReferenceEquals(metadata, MetadataForSetup(current)))
            {
                // A new analysis invalidates a prior selection. Replace the setup only on a metadata change.
                ShowSetup();
                return;
            }
            analyze.Enabled = current.Ready && !current.Busy;
            cancel.Visible = current.Busy && current.Operation == RuntimeOperation.Analyze;
            status.Visible = metadata is null || current.Busy || current.Error is not null;
            var message = !current.Ready
                ? (current.Error is null ? StageText(current.Stage) : RuntimeSummary(current))
                : current.Operation == RuntimeOperation.Analyze ? StageText(current.Stage) : L("Source", "Źródło");
            SetLabel(status, sourceHost + " · " + message + (current.Ready && current.Error is { } error ? $" ({error})" : ""));
        };
        // This call can replace the page only if a different snapshot lands during page creation.
        SetLabel(status, sourceHost);
        analyze.Enabled = snapshot.Ready && !snapshot.Busy;
        status.Visible = metadata is null || snapshot.Busy || snapshot.Error is not null;
        cancel.Visible = snapshot.Busy && snapshot.Operation == RuntimeOperation.Analyze;
        return page;
    }

    private void AddDownloadChoices(MobileFlow page, VideoMetadata metadata)
    {
        if (MediaAvailabilityPolicy.Classify(metadata) != MediaAvailabilityKind.Ready)
        {
            page.Add(Caption(L("This source is unavailable for on-demand download.", "Materiał nie jest dostępny do pobrania."),
                muted: true, wrap: true), 60);
            return;
        }
        var available = metadata.Formats.Where(RuntimeSession.IsSelectableFormat).ToArray();
        var chosen = available.FirstOrDefault(format => format.Id == selectedFormat);
        var format = ActionButton(chosen is null ? L($"Automatic · {available.Length} selectable formats",
            $"Automatycznie · dostępne formaty: {available.Length}") : L($"Format {chosen.Id} · {chosen.Extension}", $"Format {chosen.Id} · {chosen.Extension}"), "ChooseFormat");
        format.Click += (_, _) => ShowFormats(available);
        format.Enabled = available.Length > 0;
        page.Add(format, 46);
        if ((chosen?.HasVideo ?? true) && RuntimeSession.HasVerifiedSubtitleRoute(metadata))
        {
            var captions = ActionButton(embedCaptions ? L("English subtitles · On", "Napisy angielskie · Włączone")
                : L("English subtitles · Off", "Napisy angielskie · Wyłączone"), "ToggleCaptions");
            captions.Click += (_, _) => { embedCaptions = !embedCaptions; ShowSetup(); };
            page.Add(captions, 46);
        }
        var video = ActionButton(L("Download video", "Pobierz wideo"), "DownloadVideo", primary: true);
        var audio = ActionButton(L("Extract M4A", "Wyodrębnij M4A"), "DownloadAudio");
        video.Enabled = chosen is null ? available.Any(format => format.HasVideo || !format.HasAudio) : chosen.HasVideo || !chosen.HasAudio;
        audio.Enabled = chosen is null ? available.Any(format => format.HasAudio || !format.HasVideo) : chosen.HasAudio || !chosen.HasVideo;
        video.Click += (_, _) => StartDownload(false);
        audio.Click += (_, _) => StartDownload(true);
        page.Add(video, 46);
        page.Add(audio, 46);
        void StartDownload(bool extract)
        {
            if (Runtime.Snapshot.Busy) return;
            _ = Runtime.DownloadAsync(setupAddress, metadata, extract, selectedFormat, embedCaptions && !extract);
            Navigate(AlphaTab.Downloads);
        }
    }

    private void ShowFormats(MediaFormat[] available)
    {
        formatPicker = true;
        Replace(() =>
        {
            var panel = new Panel { BackColor = Surface };
            var title = Caption(L("Choose a format", "Wybierz format"), 21, bold: true);
            var back = ActionButton(L("Back to setup", "Wróć do konfiguracji"), "BackToSetup");
            back.Click += (_, _) => ShowSetup();
            var items = new[] { L("Automatic · best available", "Automatycznie · najlepszy dostępny") }
                .Concat(available.Select(DescribeFormat)).ToArray();
            var list = new CollectionView
            {
                AccessibleName = L("Available formats", "Dostępne formaty"), AccessibleAutomationId = "FormatList",
                BackColor = Card, ItemsSource = items, ItemSize = new Size(280, 72), CacheItemCount = 2,
                SelectedIndex = Array.FindIndex(available, item => item.Id == selectedFormat) + 1
            };
            list.ItemTemplate = new FormatRows(this, items);
            list.ItemInvoked += (_, args) =>
            {
                if (args.Index < 0 || args.Index >= items.Length) return;
                selectedFormat = args.Index == 0 ? "" : available[args.Index - 1].Id;
                ShowSetup();
            };
            panel.Controls.AddRange([title, back, list]);
            panel.SizeChanged += (_, _) =>
            {
                var width = Math.Max(0, panel.Width - 28);
                title.SetBounds(14, 6, width, 41);
                back.SetBounds(14, 49, width, 43);
                list.SetBounds(14, 97, width, Math.Max(0, panel.Height - 103));
            };
            return panel;
        });
    }

    private string DescribeFormat(MediaFormat format)
    {
        var kind = format.HasVideo
            ? format.HasAudio ? L("Video + audio", "Wideo + audio") : L("Video only", "Samo wideo")
            : format.HasAudio ? L("Audio", "Audio") : L("Direct media", "Plik bezpośredni");
        var resolution = format.Width is int width && format.Height is int height ? $"{width}×{height}" : format.Resolution;
        var codecs = string.Join(" / ", new[] { format.HasVideo ? format.VideoCodec : null, format.HasAudio ? format.AudioCodec : null }
            .Where(item => !string.IsNullOrEmpty(item)));
        var size = format.FileSize is > 0 ? ByteCount(format.FileSize.Value) :
            format.ApproximateFileSize is > 0 ? $"≈ {ByteCount(format.ApproximateFileSize.Value)}" : L("Size unknown", "Rozmiar nieznany");
        return $"{kind} · {format.Id} · {format.Extension.ToUpperInvariant()}\n" +
            string.Join(" · ", new[] { resolution, format.Fps is double fps ? $"{fps:g} fps" : null, codecs, size }
                .Where(item => !string.IsNullOrEmpty(item)));
    }

    private sealed class FormatRows(AlphaForm form, string[] items) : IItemContainerFactory<Control>
    {
        public Control CreateContainer() => form.Caption("", 11, wrap: true);
        public void PrepareContainer(Control row, int index) => row.AccessibleName = row.Text = items[index];
        public void ClearContainer(Control row, int previousIndex) => row.AccessibleName = row.Text = "";
        public void DiscardContainer(Control row) => row.Dispose();
    }

    private Control DownloadList()
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("Downloads", "Pobrane"), 22, bold: true), 43);
        var title = Caption("", 17, bold: true, wrap: true);
        var stage = Caption("", 13, bold: true, wrap: true);
        stage.AccessibleAutomationId = "DownloadStatus";
        var metrics = Caption("", 12, muted: true, wrap: true);
        metrics.AccessibleAutomationId = "DownloadMetrics";
        var bar = new ProgressBar { Maximum = 100, AccessibleAutomationId = "DownloadProgress",
            AccessibleName = L("Transfer progress", "Postęp transferu") };
        var cancel = ActionButton(L("Cancel", "Anuluj"), "CancelDownload");
        var verified = Caption("", 12, wrap: true);
        verified.AccessibleAutomationId = "VerificationResult";
        var open = ActionButton(L("Open file", "Otwórz plik"), "OpenOutput", primary: true);
        var share = ActionButton(L("Share file", "Udostępnij plik"), "ShareOutput");
        var sharingError = Caption("", 11, muted: true, wrap: true);
        page.Add(title, 56);
        page.Add(stage, 45);
        page.Add(bar, 16);
        page.Add(metrics, 45);
        page.Add(cancel, 44);
        page.Add(verified, 53);
        page.Add(open, 45);
        page.Add(share, 45);
        page.Add(sharingError, 39);
        var shownId = 0;
        cancel.Click += (_, _) => Runtime.Cancel(shownId);
        open.Click += (_, _) => SendOutput(false);
        share.Click += (_, _) => SendOutput(true);
        renderRuntime = snapshot =>
        {
            shownId = snapshot.Id;
            var operation = snapshot.Operation is RuntimeOperation.Analyze or RuntimeOperation.Download;
            SetLabel(title, operation ? snapshot.Title ?? snapshot.SourceHost : L("No download yet", "Brak pobrania"));
            SetLabel(stage, operation ? StageText(snapshot.Stage) + (snapshot.Error is { } error ? $" ({error})" : "") : "");
            stage.Visible = operation;
            var transfer = snapshot.Stage == RuntimeStage.Downloading ? snapshot.Transfer : null;
            bar.Visible = transfer?.Percent is not null;
            bar.Value = transfer?.Percent ?? 0;
            metrics.Visible = transfer is not null;
            if (transfer is not null)
            {
                var total = transfer.Total is > 0 ? $" / {ByteCount(transfer.Total.Value)}" : "";
                var speed = transfer.BytesPerSecond is > 0 ? $" · {ByteCount(transfer.BytesPerSecond.Value)}/s" : "";
                var eta = transfer.SecondsRemaining is >= 0 and < 86400
                    ? $" · ETA {TimeSpan.FromSeconds(transfer.SecondsRemaining.Value):g}" : "";
                SetLabel(metrics, $"{ByteCount(transfer.Bytes)}{total}{speed}{eta}");
            }
            cancel.Visible = operation && snapshot.Busy;
            verified.Visible = open.Visible = share.Visible = snapshot.Output is not null;
            sharingError.Visible = false;
            if (snapshot.Output is { } artifact)
                SetLabel(verified, L("Verified by FFprobe", "Zweryfikowano przez FFprobe") +
                    $" · {artifact.Name} · {ByteCount(artifact.Bytes)}");
        };
        RefreshRuntimeView();
        return page;

        void SendOutput(bool send)
        {
            if (Runtime.Snapshot.Output is not { } output ||
                AndroidWindowKit.Current.ActivityTracker.CurrentActivity is not { } activity) return;
            sharingError.Visible = !VerifiedOutputProvider.Open(activity, output, send,
                send ? L("Share file", "Udostępnij plik") : L("Open file", "Otwórz plik"));
            if (sharingError.Visible) SetLabel(sharingError,
                L("The verified file is unavailable or no compatible app is installed.",
                    "Zweryfikowany plik jest niedostępny lub brak zgodnej aplikacji."));
        }
    }

    private string StageText(RuntimeStage stage) => stage switch
    {
        RuntimeStage.Preparing => L("Preparing tools", "Przygotowywanie narzędzi"),
        RuntimeStage.Analyzing => L("Analyzing media", "Analiza materiału"),
        RuntimeStage.Downloading => L("Downloading", "Pobieranie"),
        RuntimeStage.Merging => L("Merging streams", "Scalanie strumieni"),
        RuntimeStage.Converting => L("Converting", "Konwersja"),
        RuntimeStage.Processing => L("Processing media", "Przetwarzanie materiału"),
        RuntimeStage.Verifying => L("Verifying output", "Weryfikacja pliku"),
        RuntimeStage.Complete => L("Complete", "Zakończono"),
        RuntimeStage.Cancelled => L("Cancelled", "Anulowano"),
        RuntimeStage.TimedOut => L("Timed out", "Przekroczono limit czasu"),
        RuntimeStage.Failed => L("Failed", "Niepowodzenie"),
        _ => L("Ready", "Gotowe")
    };

    private static string ByteCount(double bytes) => bytes >= 1024 * 1024
        ? $"{bytes / (1024 * 1024):0.0} MiB" : bytes >= 1024 ? $"{bytes / 1024:0.0} KiB" : $"{bytes:0} B";
}
