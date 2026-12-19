using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class AdvancedDownloadOptionsForm
{
    private readonly HashSet<Control> serverControls = [];
    private ComboBox? serverPicker;
    private CheckBox? consent, reencode, keepFull;
    private TextBox? profileAddress, profileName;

    internal SponsorSelection? LocalSponsor { get; private set; }

    private void InitializeServers(SponsorServers store, SponsorSelection? initial)
    {
        var existing = content.Controls.Cast<Control>().ToHashSet();
        serverPicker = Combo(734, "SponsorServer.Title");
        AddMediaControl("SponsorServer.Title", 714, serverPicker);
        profileName = MediaInput("SponsorServer.Name", 780, null);
        profileAddress = MediaInput("SponsorServer.Address", 844, null);
        var save = new Button { Text = text["SponsorServer.Save"], AccessibleAutomationId = "SponsorServer.Save" };
        var revoke = new Button { Text = text["SponsorServer.Revoke"], AccessibleAutomationId = "SponsorServer.Revoke" };
        AppUi.Secondary(save);
        AppUi.Secondary(revoke);
        save.SetBounds(20, 910, 160, 36);
        revoke.SetBounds(192, 910, 310, 36);
        var notice = AppUi.Muted();
        notice.Multiline = true;
        notice.SetBounds(20, 956, 590, 210);
        consent = Check(text["SponsorServer.ConsentRequired"], 1170, "SponsorServer.Consent");
        reencode = Check(text["SponsorServer.Reencode"], 1206, "SponsorServer.Reencode");
        keepFull = Check(text["SponsorServer.Keep"], 1242, "SponsorServer.Keep");
        content.Controls.AddRange([save, revoke, notice, consent, reencode, keepFull]);
        var title = MediaInput("PostOptions.SponsorChapterName", 1278, postSponsorTitle.Text);
        title.TextChanged += (_, _) => { if (postSponsorTitle.Text != title.Text) postSponsorTitle.Text = title.Text; };
        postSponsorTitle.TextChanged += (_, _) => { if (postSponsorTitle.Text != title.Text) title.Text = postSponsorTitle.Text; };
        foreach (Control control in content.Controls)
            if (!existing.Contains(control)) serverControls.Add(control);

        void RefreshChoice()
        {
            var server = serverPicker.SelectedItem as SponsorServer;
            revoke.Enabled = server is not null;
            profileName.Text = server?.Name ?? "";
            profileAddress.Text = server?.Origin ?? "";
            notice.Text = server is null ? text["Settings.SponsorBlockHint"] :
                server.Origin + Environment.NewLine + text["SponsorServer.Disclosure"] + Environment.NewLine + text["SponsorServer.Scope"];
            consent.Checked = reencode.Checked = keepFull.Checked = false;
            consent.Enabled = reencode.Enabled = keepFull.Enabled = server is not null;
            UpdateSponsorWarning();
        }

        void LoadProfiles(Guid? selected)
        {
            serverPicker.Items.Clear();
            serverPicker.Items.Add(text["Advanced.UseDefaults"] + " · https://sponsor.ajay.app");
            foreach (var row in store.ReadAsync(CancellationToken.None).GetAwaiter().GetResult()) serverPicker.Items.Add(row);
            Select(serverPicker, value => value is SponsorServer server && server.Revision == selected);
            RefreshChoice();
        }

        async Task SaveAsync(bool deleting)
        {
            var old = serverPicker.SelectedItem as SponsorServer;
            if (deleting && old is null) return;
            save.Enabled = revoke.Enabled = accept.Enabled = false;
            try
            {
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
                save.Enabled = accept.Enabled = true;
                revoke.Enabled = serverPicker.SelectedItem is SponsorServer;
            }
        }

        serverPicker.SelectedIndexChanged += (_, _) => RefreshChoice();
        profileAddress.TextChanged += (_, _) => consent.Checked = false;
        profileName.TextChanged += (_, _) => consent.Checked = false;
        save.Click += async (_, _) => await SaveAsync(false);
        revoke.Click += async (_, _) => await SaveAsync(true);
        try { LoadProfiles(initial?.Server.Revision); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or System.Text.Json.JsonException or UnauthorizedAccessException)
        { feedback.Text = text["SponsorServer.Changed"]; }
        if (initial is not null && serverPicker.SelectedItem is not SponsorServer)
        {
            // A stale local choice must never silently become a native request.
            Select(sponsorMode, value => value is LocalizedOption<Models.SponsorBlockMode?> { Value: Models.SponsorBlockMode.Off });
            feedback.Text = text["SponsorServer.Changed"];
        }
    }
}
