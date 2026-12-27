using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class AdvancedDownloadOptionsForm
{
    private readonly HashSet<Control> serverControls = [];
    private ComboBox? serverPicker, processor;
    private Label? sponsorNotice;
    private SponsorServers? sponsorStore;
    private bool IsIsolated => serverPicker?.SelectedItem is SponsorServer || processor?.SelectedIndex == 1;
    private SponsorBlockMode CurrentMode => postDisableSponsor?.Checked == true ? SponsorBlockMode.Off :
        (sponsorMode.SelectedItem as LocalizedOption<SponsorBlockMode?>)?.Value ?? settings.SponsorBlockDefaults.Mode;
    private bool NativeRecode => !IsIsolated && CurrentMode == SponsorBlockMode.Remove && MediaValue<bool>(postKeyframes) == true;
    private CheckBox? consent, reencode, keepFull;
    private TextBox? profileAddress, profileName;

    internal SponsorSelection? LocalSponsor { get; private set; }

    private void InitializeServers(SponsorServers store, SponsorSelection? initial)
    {
        var existing = content.Controls.Cast<Control>().ToHashSet();
        serverPicker = Combo(734, "SponsorServer.Title");
        AddMediaControl("SponsorServer.Title", 714, serverPicker);
        sponsorStore = store;
        processor = Combo(800, "SponsorCut.Method");
        AddMediaControl("SponsorCut.Method", 780, processor);
        profileName = MediaInput("SponsorServer.Name", 1240, null);
        profileAddress = MediaInput("SponsorServer.Address", 1304, null);
        var save = new Button { Text = text["SponsorServer.Save"], AccessibleAutomationId = "SponsorServer.Save" };
        var revoke = new Button { Text = text["SponsorServer.Revoke"], AccessibleAutomationId = "SponsorServer.Revoke" };
        var reload = new Button { Text = text["Expert.ReloadServers"], AccessibleAutomationId = "SponsorServer.Reload" };
        reload.AccessibleName = reload.Text;
        AppUi.Secondary(reload);
        AppUi.Secondary(save);
        AppUi.Secondary(revoke);
        save.SetBounds(20, 1370, 360, 36);
        revoke.SetBounds(20, 1414, 540, 36);
        reload.SetBounds(20, 1458, 540, 36);
        var notice = sponsorNotice = AppUi.Muted();
        notice.AccessibleAutomationId = "SponsorCut.Notice";
        notice.Multiline = true;
        notice.SetBounds(20, 844, 590, 210);
        consent = Check(text["SponsorCut.Allow"], 1062, "SponsorServer.Consent");
        reencode = Check(text["SponsorCut.Encode"], 1098, "SponsorServer.Reencode");
        keepFull = Check(text["SponsorCut.Keep"], 1134, "SponsorServer.Keep");
        content.Controls.AddRange([save, revoke, reload, notice, consent, reencode, keepFull]);
        var title = MediaInput("PostOptions.SponsorChapterName", 1172, postSponsorTitle.Text);
        title.TextChanged += (_, _) => { if (postSponsorTitle.Text != title.Text) postSponsorTitle.Text = title.Text; };
        postSponsorTitle.TextChanged += (_, _) => { if (postSponsorTitle.Text != title.Text) title.Text = postSponsorTitle.Text; };
        foreach (Control control in content.Controls)
            if (!existing.Contains(control)) serverControls.Add(control);

        void UpdateNotice()
        {
            var server = serverPicker.SelectedItem as SponsorServer;
            var mode = CurrentMode;
            var active = mode != SponsorBlockMode.Off;
            var isolated = IsIsolated;
            var needsApproval = active && (isolated || NativeRecode);
            consent.Checked = reencode.Checked = keepFull.Checked = false;
            consent.Enabled = needsApproval;
            reencode.Enabled = needsApproval && mode == SponsorBlockMode.Remove;
            keepFull.Enabled = active && isolated;
            title.Enabled = mode == SponsorBlockMode.Mark;
            var lines = new List<string> { server?.Origin ?? SponsorServer.DefaultOrigin };
            if (needsApproval)
            {
                lines.Add(text[server is null ? "SponsorCut.Privacy" : "SponsorServer.Disclosure"]);
                if (isolated)
                {
                    lines.Add(text["SponsorServer.Scope"]);
                    lines.Add(text["SponsorCut.Input"]);
                    lines.Add(SponsorSelection.Format);
                    var formats = outputMetadataPreview!.Formats;
                    var complete = formats.Where(SponsorSelection.Compatible).Max(f => f.Height);
                    var separate = formats.Where(f => f.HasVideo && !f.HasAudio).Max(f => f.Height);
                    if (complete is > 0 && separate > complete)
                        lines.Add(text.Get("SponsorCut.Heights", complete, separate));
                }
                if (mode == SponsorBlockMode.Remove) lines.Add(text["SponsorCut.Cost"]);
            }
            notice.Text = string.Join(Environment.NewLine, lines);
            UpdateSponsorWarning();
            if (currentCategory is not null) LayoutControls();
        }

        bool refreshing = false;
        void RefreshChoice(bool keepMethod)
        {
            var server = serverPicker.SelectedItem as SponsorServer;
            revoke.Text = text[server is null ? "SponsorCut.Revoke" : "SponsorServer.Revoke"];
            if (!keepMethod)
            {
                profileName.Text = server?.Name ?? "";
                profileAddress.Text = server?.Origin ?? "";
            }
            var useMtd = server is not null || keepMethod && processor.SelectedIndex == 1;
            refreshing = true;
            processor.Items.Clear();
            processor.Items.Add("yt-dlp");
            processor.Items.Add(text[CurrentMode == SponsorBlockMode.Mark ? "SponsorCut.Mark" : "SponsorCut.Exact"]);
            processor.SelectedIndex = useMtd ? 1 : 0;
            processor.Enabled = server is null && CurrentMode != SponsorBlockMode.Off;
            refreshing = false;
            UpdateNotice();
        }

        void LoadProfiles(Guid? selected)
        {
            var available = store.ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
            serverPicker.Items.Clear();
            serverPicker.Items.Add(text["Advanced.UseDefaults"] + " · " + SponsorServer.DefaultOrigin);
            serverPicker.SelectedIndex = 0;
            foreach (var row in available) serverPicker.Items.Add(row);
            Select(serverPicker, value => value is SponsorServer server && server.Revision == selected);
            RefreshChoice(false);
        }

        async Task SaveAsync(bool deleting)
        {
            var old = serverPicker.SelectedItem as SponsorServer;

            save.Enabled = revoke.Enabled = reload.Enabled = accept.Enabled = false;
            try
            {
                if (deleting && old is null)
                {
                    await store.DefaultAsync(false, true, CancellationToken.None);
                    UpdateNotice();
                    feedback.Text = text["SponsorCut.Revoked"];
                    return;
                }
                var name = deleting ? old!.Name : profileName.Text.Trim();
                var result = await store.SaveAsync(name, deleting ? null : profileAddress.Text.Trim(),
                    string.Equals(name, old?.Name, StringComparison.OrdinalIgnoreCase) ? old?.Revision : null, CancellationToken.None);
                LoadProfiles(result?.Revision);
                if (deleting)
                    Select(sponsorMode, value => value is LocalizedOption<Models.SponsorBlockMode?> { Value: Models.SponsorBlockMode.Off });
                feedback.Text = "";
            }
            catch (Exception e) when (e is IOException or ArgumentException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
            { feedback.Text = text[e.Message == "SponsorServer.Address" ? e.Message : "SponsorServer.Changed"]; }
            finally
            {
                save.Enabled = reload.Enabled = accept.Enabled = true;
                revoke.Enabled = true;
            }
        }

        serverPicker.SelectedIndexChanged += (_, _) => RefreshChoice(false);
        processor.SelectedIndexChanged += (_, _) => { if (!refreshing) UpdateNotice(); };
        sponsorMode.SelectedIndexChanged += (_, _) => RefreshChoice(true);
        postDisableSponsor.CheckedChanged += (_, _) => RefreshChoice(true);
        postKeyframes.SelectedIndexChanged += (_, _) => UpdateNotice();
        sponsorCategories.TextChanged += (_, _) => UpdateNotice();
        title.TextChanged += (_, _) => UpdateNotice();
        acceptLanguage.TextChanged += (_, _) => UpdateNotice();
        profileAddress.TextChanged += (_, _) => consent.Checked = reencode.Checked = keepFull.Checked = false;
        profileName.TextChanged += (_, _) => consent.Checked = reencode.Checked = keepFull.Checked = false;
        reload.Click += (_, _) =>
        {
            var previous = serverPicker.SelectedItem as SponsorServer;
            var isolated = IsIsolated;
            LocalSponsor = null;
            consent.Checked = reencode.Checked = keepFull.Checked = false;
            try
            {
                LoadProfiles(previous?.Revision);
                if (previous is null && isolated) processor.SelectedIndex = 1;
                if (previous is not null && !Equals(serverPicker.SelectedItem, previous))
                {
                    Select(sponsorMode, value => value is LocalizedOption<Models.SponsorBlockMode?> { Value: Models.SponsorBlockMode.Off });
                    feedback.Text = text["SponsorServer.Changed"];
                }
                else feedback.Text = "";
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or
                System.Text.Json.JsonException or UnauthorizedAccessException)
            {
                Select(sponsorMode, value => value is LocalizedOption<Models.SponsorBlockMode?> { Value: Models.SponsorBlockMode.Off });
                feedback.Text = text["SponsorServer.Changed"];
            }
        };
        save.Click += async (_, _) => await SaveAsync(false);
        revoke.Click += async (_, _) => await SaveAsync(true);
        try { LoadProfiles(initial?.Server.Revision); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or System.Text.Json.JsonException or UnauthorizedAccessException)
        { feedback.Text = text["SponsorServer.Changed"]; }
        if (initial?.Processor == SponsorProcessor.Isolated)
        {
            serverPicker.SelectedIndex = 0;
            processor.SelectedIndex = 1;
        }
        if (initial is { Processor: null } && serverPicker.SelectedItem is not SponsorServer)
        {
            // A stale local choice must never silently become a native request.
            Select(sponsorMode, value => value is LocalizedOption<Models.SponsorBlockMode?> { Value: Models.SponsorBlockMode.Off });
            feedback.Text = text["SponsorServer.Changed"];
        }
    }
}
