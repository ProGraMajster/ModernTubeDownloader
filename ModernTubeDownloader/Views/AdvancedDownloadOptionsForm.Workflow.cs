using System.Globalization;
using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class AdvancedDownloadOptionsForm
{
    private TextBox selectionItems = null!, minimumBytes = null!, maximumBytes = null!, selectionDate = null!,
        selectionAfter = null!, selectionBefore = null!, selectionMatch = null!, selectionBreak = null!,
        selectionAge = null!, selectionLimit = null!, selectionErrors = null!;
    private CheckBox selectionRandom = null!;
    private ComboBox selectionLazy = null!, selectionFailFast = null!, selectionBreakPerInput = null!;
    private TextBox archiveName = null!;
    private ComboBox archiveMode = null!;
    private CheckBox archiveBreak = null!;
    private TextBox fragments = null!, rate = null!, throttledRate = null!, httpRetries = null!, fileRetries = null!,
        fragmentRetries = null!, retrySleep = null!, buffer = null!, chunk = null!;
    private ComboBox resize = null!, skipFragments = null!, keepFragments = null!, continueDownload = null!,
        part = null!, hlsMpegTs = null!;
    private ComboBox proxyMode = null!, ipFamily = null!, extractorProfile = null!;
    private TextBox proxyEndpoint = null!, sourceAddress = null!, socketTimeout = null!, acceptLanguage = null!,
        sleepRequests = null!, sleepDownload = null!, maxSleepDownload = null!, sleepSubtitles = null!, extractorRetries = null!;
    private CheckBox withoutCredentials = null!;
    private ComboBox? automaticXff;
    private TextBox? verificationProxy;
    private Label? routeNotice;
    private CheckBox? routeConsent;
    private ComboBox streamVideo = null!, streamAudio = null!, formatAvailability = null!;
    private ComboBox mediaFixup = null!, dynamicDash = null!, splitHls = null!;
    private DateOnly? selectionReference;
    private int WorkflowControlsBottom { get; set; }

    private void InitializeWorkflowControls(YtDlpWorkflowIntent? workflow, bool localRoute, bool editTransfer)
    {
        var defaults = workflow?.Selection ?? new();
        selectionReference = defaults.ReferenceDate;
        var top = 3004;
        workflowCategories.Add((top, "Selection.Title", true));
        var title = AppUi.Heading(text["Selection.Title"], 17);
        title.SetBounds(20, top, 590, 30);
        content.Controls.Add(title);
        top += 36;
        selectionItems = Field("Selection.Items", defaults.Items);
        minimumBytes = Field("Selection.MinimumBytes", defaults.MinBytes?.ToString(CultureInfo.InvariantCulture));
        maximumBytes = Field("Selection.MaximumBytes", defaults.MaxBytes?.ToString(CultureInfo.InvariantCulture));
        selectionDate = Field("Selection.Date", defaults.Date);
        selectionAfter = Field("Selection.DateAfter", defaults.DateAfter);
        selectionBefore = Field("Selection.DateBefore", defaults.DateBefore);
        selectionMatch = Field("Selection.Match", defaults.Match);
        selectionBreak = Field("Selection.BreakRule", defaults.BreakMatch);
        selectionAge = Field("Selection.Age", defaults.AgeLimit?.ToString(CultureInfo.InvariantCulture));
        selectionLimit = Field("Selection.Limit", defaults.MaxAccepted?.ToString(CultureInfo.InvariantCulture));
        selectionErrors = Field("Selection.Errors", defaults.StopAfterErrors?.ToString(CultureInfo.InvariantCulture));
        selectionLazy = Choice("Selection.Lazy", defaults.Lazy);
        selectionFailFast = Choice("Selection.FailFast", defaults.AbortOnError);
        selectionBreakPerInput = MediaPicker<bool>("Selection.BreakPerInput", top, defaults.BreakPerInput, [true, false],
            value => text[value ? "Selection.StopThisInput" : "Selection.StopGroup"]);
        top += 62;
        selectionRandom = Check(text["Selection.Random"], top, "SelectionRandom");
        selectionRandom.Checked = defaults.Randomize;
        catalogFields.Add(selectionRandom, ("Selection.Random", selectionRandom));
        content.Controls.Add(selectionRandom);
        top += 42;
        workflowCategories.Add((top, "Archive.Title", false));
        var archiveHeading = AppUi.Heading(text["Archive.Title"], 17);
        archiveHeading.SetBounds(20, top, 590, 30);
        content.Controls.Add(archiveHeading);
        top += 36;
        archiveName = Field("Archive.Name", workflow?.Archive?.Name ?? "default");
        archiveMode = MediaPicker<DownloadArchiveMode>("Archive.Mode", top, workflow?.Archive?.Mode ?? DownloadArchiveMode.Disabled,
            Enum.GetValues<DownloadArchiveMode>(), choice => text["Archive." + choice], optional: false);
        top += 62;
        archiveBreak = Check(text["Archive.Stop"], top, "ArchiveStop");
        archiveBreak.Checked = workflow?.Archive?.StopOnExisting == true;
        catalogFields.Add(archiveBreak, ("Archive.Stop", archiveBreak));
        content.Controls.Add(archiveBreak);
        archiveMode.SelectedIndexChanged += (_, _) => UpdateArchiveStop();
        UpdateArchiveStop();

        void UpdateArchiveStop()
        {
            archiveBreak.Enabled = MediaValue<DownloadArchiveMode>(archiveMode) == DownloadArchiveMode.SkipExisting;
            if (!archiveBreak.Enabled) archiveBreak.Checked = false;
        }
        top += 36;
        if (archiveService is not null)
        {
            var manage = new Button { Text = text["Archive.Manage"] };
            manage.SetBounds(20, top, 260, 34);
            AppUi.Secondary(manage);
            manage.Click += async (_, _) =>
            {
                if (!YtDlpArchivePolicy.IsName(archiveName.Text)) { feedback.Text = text["Archive.Invalid"]; return; }
                using var form = new DownloadArchiveForm(archiveService, text, archiveName.Text);
                await form.ShowDialog(this);
            };
            content.Controls.Add(manage);
            top += 42;
        }
        var transfer = workflow?.Transfer ?? new();
        Heading("Transfer.Download");
        fragments = Field("Transfer.Fragments", Number(transfer.ConcurrentFragments));
        rate = Field("Transfer.Rate", Number(transfer.RateBytes));
        throttledRate = Field("Transfer.Throttled", Number(transfer.ThrottledBytes));
        buffer = Field("Transfer.Buffer", Number(transfer.BufferBytes));
        resize = Choice("Transfer.Resize", transfer.ResizeBuffer);
        chunk = Field("Transfer.Chunk", Number(transfer.HttpChunkBytes));
        hlsMpegTs = Choice("Transfer.HlsMpegTs", transfer.HlsMpegTs);
        Heading("Transfer.RetryResume");
        var source = (localRoute || editTransfer) && !analysisOnly && !reviewedDiscovery &&
            Uri.TryCreate(outputMetadataPreview?.WebpageUrl, UriKind.Absolute, out var address) ? address : null;
        var file = source is not null && VerifiedHttpTransfer.IsFile(source);
        var playlist = source is not null && VerifiedHttpTransfer.IsPlaylist(source);
        var recoveryNotice = AppUi.Muted(text[file ? "Transfer.ControlledFile" :
            playlist ? "Transfer.ControlledHls" : "Transfer.UnverifiedResume"]);
        recoveryNotice.Multiline = true;
        var noticeHeight = file || playlist ? 86 : 40;
        recoveryNotice.SetBounds(20, top, 590, noticeHeight);
        content.Controls.Add(recoveryNotice);
        top += noticeHeight + 6;
        httpRetries = Field("Transfer.HttpRetries", Number(transfer.HttpRetries));
        fileRetries = Field("Transfer.FileRetries", Number(transfer.FileRetries));
        fragmentRetries = Field("Transfer.FragmentRetries", Number(transfer.FragmentRetries));
        retrySleep = Field("Transfer.RetrySleep", transfer.RetrySleep);
        skipFragments = Choice("Transfer.SkipFragments", transfer.SkipMissingFragments);
        keepFragments = Choice("Transfer.KeepFragments", transfer.KeepFragments);
        continueDownload = Choice("Transfer.Continue", transfer.Continue);
        part = Choice("Transfer.Part", transfer.Part);
        void RefreshTransferOptions()
        {
            var resume = MediaValue<bool>(continueDownload);
            // Existing input must remain editable so a conflicting value can be removed.
            httpRetries.Enabled = file && resume == true || httpRetries.Text.Length > 0;
            chunk.Enabled = file && resume == true || chunk.Text.Length > 0;
            fragmentRetries.Enabled = playlist && resume.HasValue || fragmentRetries.Text.Length > 0;
        }
        continueDownload.SelectedIndexChanged += (_, _) => RefreshTransferOptions();
        foreach (var field in new[] { httpRetries, fragmentRetries, chunk })
            field.TextChanged += (_, _) => RefreshTransferOptions();
        RefreshTransferOptions();
        var network = workflow?.Network ?? (analysisOnly ? new(YtDlpProxyMode.Explicit, WithoutCredentials: true) : new YtDlpNetworkIntent());
        Heading("Network.Title");
        proxyMode = Picker("Network.Proxy", network.Proxy);
        proxyMode.Enabled = !analysisOnly;
        proxyEndpoint = Field("Network.Endpoint", network.ProxyEndpoint);
        withoutCredentials = Check(text[localRoute ? "Network.NoImportedCookies" : "Network.NoCredentials"], top, "NetworkNoCredentials");
        withoutCredentials.Checked = network.WithoutCredentials;
        withoutCredentials.AccessibleName = withoutCredentials.Text;
        if (localRoute)
        {
            content.Controls.Add(withoutCredentials);
            top += 42;
            automaticXff = MediaPicker<bool>("Network.AutoXff", top, network.DisableAutomaticXff, [false, true],
                disabled => text[disabled ? "Network.XffNever" : "Network.XffDefault"], optional: false);
            top += 62;
            verificationProxy = Field("Network.Verification", network.VerificationProxy);
            if (analysisOnly) socketTimeout = Field("Network.Timeout", Number(network.SocketTimeout));
            routeNotice = AppUi.Muted();
            routeNotice.AccessibleAutomationId = "NetworkRouteNotice";
            routeNotice.Multiline = true;
            routeNotice.SetBounds(20, top, 590, 160);
            top += 168;
            routeConsent = Check(text[analysisOnly ? "Network.AnalysisConsent" : "Network.RouteConsent"], top, "NetworkRouteConsent");
            routeConsent.AccessibleName = routeConsent.Text;
            content.Controls.AddRange([routeNotice, routeConsent]);
            top += 42;
            proxyMode.SelectedIndexChanged += (_, _) => ReviewRoute();
            proxyEndpoint.TextChanged += (_, _) => ReviewRoute();
            withoutCredentials.CheckedChanged += (_, _) => ReviewRoute();
            automaticXff.SelectedIndexChanged += (_, _) => ReviewRoute();
            verificationProxy.TextChanged += (_, _) => ReviewRoute();
            ReviewRoute();
        }
        ipFamily = Picker("Network.Family", network.IpFamily);
        sourceAddress = Field("Network.Address", network.SourceAddress);
        if (!analysisOnly) socketTimeout = Field("Network.Timeout", Number(network.SocketTimeout));
        if (localRoute) socketTimeout.TextChanged += (_, _) => ReviewRoute();
        acceptLanguage = Field("Network.Language", network.AcceptLanguage);
        sleepRequests = Field("Network.SleepRequests", Decimal(network.SleepRequests));
        sleepDownload = Field("Network.SleepDownload", Decimal(network.SleepDownload));
        maxSleepDownload = Field("Network.MaxSleepDownload", Decimal(network.MaxSleepDownload));
        sleepSubtitles = Field("Network.SleepSubtitles", Decimal(network.SleepSubtitles));
        if (!localRoute)
        {
            Heading("Network.Authentication");
            withoutCredentials.Top = top;
            content.Controls.Add(withoutCredentials);
            top += 42;
        }
        Heading("Network.Extractor");
        extractorProfile = Picker("Network.ExtractorProfile", network.Extractor);
        extractorRetries = Field("Network.ExtractorRetries", Number(network.ExtractorRetries));
        Heading("MediaOptions.Streams");
        streamVideo = Choice("MediaOptions.MultipleVideo", workflow?.Streams?.Video);
        streamAudio = Choice("MediaOptions.MultipleAudio", workflow?.Streams?.Audio);
        formatAvailability = MediaPicker<YtDlpFormatAvailability>("MediaOptions.Availability", top, workflow?.Streams?.Availability,
            Enum.GetValues<YtDlpFormatAvailability>(), value => text["MediaOptions.Availability." + value]);
        top += 62;
        Heading("MediaOptions.Protocol");
        mediaFixup = MediaPicker<YtDlpFixup>("MediaOptions.Fixup", top, workflow?.ScopedMedia?.Fixup,
            Enum.GetValues<YtDlpFixup>(), value => text["MediaOptions.Fixup." + value]);
        top += 62;
        dynamicDash = Choice("MediaOptions.DynamicDash", workflow?.ScopedMedia?.DynamicDash);
        splitHls = Choice("MediaOptions.SplitHls", workflow?.ScopedMedia?.SplitHls);
        WorkflowControlsBottom = top + 12;

        static string? Number(long? value) => value?.ToString(CultureInfo.InvariantCulture);
        static string? Decimal(decimal? value) => value?.ToString(CultureInfo.CurrentCulture);

        ComboBox Picker<T>(string key, T selected) where T : struct, Enum
        {
            var control = MediaPicker<T>(key, top, selected, Enum.GetValues<T>(), value => text[key + "." + value], optional: false);
            top += 62;
            return control;
        }

        void Heading(string key)
        {
            workflowCategories.Add((top, key, false));
            var heading = AppUi.Heading(text[key], 17);
            heading.SetBounds(20, top, 590, 30);
            content.Controls.Add(heading);
            top += 36;
        }

        TextBox Field(string key, string? value)
        {
            var control = MediaInput(key, top, value);
            top += 62;
            return control;
        }

        ComboBox Choice(string key, bool? value)
        {
            var control = MediaPicker<bool>(key, top, value, [true, false], choice => text[choice ? "Preset.Enabled" : "Preset.Disabled"]);
            top += 62;
            return control;
        }
    }

    private void ReviewRoute()
    {
        if (automaticXff is null || verificationProxy is null || routeConsent is null || routeNotice is null) return;
        var disabled = MediaValue<bool>(automaticXff) == true;
        var second = verificationProxy.Text;
        var primary = proxyEndpoint.Text;
        var mode = MediaValue<YtDlpProxyMode>(proxyMode) ?? YtDlpProxyMode.Inherit;
        var validMain = mode == YtDlpProxyMode.Explicit && YtDlpNetworkPolicy.IsHttpRoute(primary);
        var validSecond = second.Length == 0 || YtDlpNetworkPolicy.IsHttpRoute(second) && primary != second;
        routeConsent.Checked = false;
        var review = analysisOnly || reviewedDiscovery || disabled || second.Length != 0;
        routeConsent.Enabled = review && validMain && validSecond && withoutCredentials.Checked;
        var main = validMain ? primary : text["Network.Proxy." + mode];
        var other = second.Length == 0 ? main : validSecond ? second : text["Network.RouteInvalid"];
        routeNotice.Text = text.Get("Network.RouteSummary", main, other, automaticXff.SelectedItem?.ToString() ?? "") +
            (ordinaryAttempt ? "\n" + text["Network.Earlier"] : "") +
            "\n" + text[analysisOnly || reviewedDiscovery ? "Network.Session" : "Network.RouteNotice"] + (!routeConsent.Enabled && review
                ? "\n" + text["Network.RouteScope"] : "");
        routeNotice.AccessibleName = routeNotice.Text;
        if (currentCategory is not null) LayoutControls();
    }

    private YtDlpWorkflowIntent? ReadWorkflow()
    {
        var scope = new YtDlpSelectionIntent(Optional(selectionItems), YtDlpSelectionPolicy.ParseSize(Optional(minimumBytes)),
            YtDlpSelectionPolicy.ParseSize(Optional(maximumBytes)),
            Optional(selectionDate), Optional(selectionAfter), Optional(selectionBefore), Optional(selectionMatch), Optional(selectionBreak),
            Int(selectionAge), Int(selectionLimit), Int(selectionErrors), selectionRandom.Checked, MediaValue<bool>(selectionLazy),
            MediaValue<bool>(selectionFailFast), selectionReference, MediaValue<bool>(selectionBreakPerInput));
        var mode = MediaValue<DownloadArchiveMode>(archiveMode) ?? DownloadArchiveMode.Disabled;
        var archive = mode == DownloadArchiveMode.Disabled && Optional(archiveName) is null or "default" && !archiveBreak.Checked
            ? null : new DownloadArchiveIntent(Optional(archiveName) ?? "default", mode, archiveBreak.Checked);
        var transfer = new YtDlpTransferIntent(Int(fragments), Bytes(rate), Bytes(throttledRate), Int(httpRetries), Int(fileRetries),
            Int(fragmentRetries), Optional(retrySleep), Bytes(buffer), MediaValue<bool>(resize), Bytes(chunk),
            MediaValue<bool>(skipFragments), MediaValue<bool>(keepFragments), MediaValue<bool>(continueDownload),
            MediaValue<bool>(part), MediaValue<bool>(hlsMpegTs));
        var second = verificationProxy?.Text is { Length: > 0 } endpoint ? endpoint : null;
        var never = automaticXff is not null && MediaValue<bool>(automaticXff) == true;
        var network = new YtDlpNetworkIntent(MediaValue<YtDlpProxyMode>(proxyMode) ?? YtDlpProxyMode.Inherit,
            second is not null || never || analysisOnly || reviewedDiscovery ? proxyEndpoint.Text : Optional(proxyEndpoint),
            MediaValue<YtDlpIpFamily>(ipFamily) ?? YtDlpIpFamily.System,
            Optional(sourceAddress), Int(socketTimeout), Optional(acceptLanguage), Delay(sleepRequests), Delay(sleepDownload),
            Delay(maxSleepDownload), Delay(sleepSubtitles), Int(extractorRetries), withoutCredentials.Checked,
            MediaValue<YtDlpExtractorProfile>(extractorProfile) ?? YtDlpExtractorProfile.Automatic)
            { DisableAutomaticXff = never, VerificationProxy = second,
                ReviewMainOnly = (analysisOnly || reviewedDiscovery) && !never && second is null };
        var streams = new YtDlpStreamIntent(MediaValue<bool>(streamVideo), MediaValue<bool>(streamAudio),
            MediaValue<YtDlpFormatAvailability>(formatAvailability));
        var scoped = new YtDlpScopedMediaIntent(MediaValue<YtDlpFixup>(mediaFixup), MediaValue<bool>(dynamicDash), MediaValue<bool>(splitHls));
        return YtDlpWorkflowIntent.Freeze(new(YtDlpSelectionPolicy.Freeze(scope, DateOnly.FromDateTime(DateTime.UtcNow)), archive,
            transfer, network, streams, scoped));
    }

    private static string? Optional(TextBox field) => string.IsNullOrWhiteSpace(field.Text) ? null : field.Text.Trim();
    private static decimal? Delay(TextBox field) => Optional(field) is not { } value ? null :
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var seconds) ||
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds)
            ? seconds : throw new ArgumentException("Network.Invalid");
    private static long? Bytes(TextBox field) => YtDlpTransferPolicy.ParseBytes(Optional(field));
    private static long? Long(TextBox field) => Optional(field) is not { } value ? null :
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw new ArgumentException("Selection.Invalid");
    private static int? Int(TextBox field) => Long(field) is not { } number ? null :
        number <= int.MaxValue ? (int)number : throw new ArgumentException("Selection.Invalid");
}
