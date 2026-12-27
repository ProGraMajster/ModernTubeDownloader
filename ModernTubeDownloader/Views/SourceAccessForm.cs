using ModernFormsNext;
using ModernTubeDownloader.Authentication;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class SourceAccessForm : Form
{
    private readonly AppServices app;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly ComboBox kind = new() { AccessibleAutomationId = "AccessKind" };
    private readonly TextBox url = new AppThemeTextBox { AccessibleAutomationId = "AccessUrl", AccessibleName = "HTTPS URL" };
    private readonly TextBox user = new AppThemeTextBox { AccessibleAutomationId = "AccessUser" };
    private readonly TextBox secret = new AppThemeTextBox { AccessibleAutomationId = "AccessSecret", PasswordCharacter = '●' };
    private readonly Button file = new DashboardButton { AccessibleAutomationId = "AccessFile" };
    private readonly Button key = new DashboardButton { AccessibleAutomationId = "AccessKey" };
    private readonly Button check = new DashboardButton { AccessibleAutomationId = "AccessCheck" };
    private readonly Button clear = new DashboardButton { AccessibleAutomationId = "AccessClear" };
    private readonly Button cancel = new DashboardButton { AccessibleAutomationId = "AccessCancel" };
    private readonly Label scope = AppUi.Muted(), result = AppUi.Muted();
    private string? primaryPath, keyPath;
    private CancellationTokenSource? active;
    private bool closed;
    private int revision;
    internal Func<MessageBoxForm, Task<DialogResult>>? Confirm { get; set; }
    internal Func<SourceAuthorization, string, CancellationToken, Task<SourceAccessResult>>? Execute { get; set; }
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    internal SourceAccessForm(AppServices services)
    {
        app = services;
        Text = T("Access.Title");
        AccessibilityObject.AutomationId = "SourceAccessWindow";
        Size = new(800, 570);
        MinimumSize = new(640, 540);
        StartPosition = FormStartPosition.CenterScreen;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        foreach (var input in new Control[] { kind, url, user, secret }) AppUi.Input(input);
        kind.AccessibleName = Text;
        kind.Items.Add("HTTP Basic  ·  --username  --password");
        kind.Items.Add("HTTP Basic  ·  --netrc  --netrc-location");
        kind.Items.Add("PeerTube  ·  --video-password");
        kind.Items.Add("mTLS  ·  --client-certificate  --client-certificate-key  --client-certificate-password");
        user.AccessibleName = user.Placeholder = T("Access.User");
        secret.AccessibleName = secret.Placeholder = T("Access.Password");
        result.AccessibleAutomationId = "AccessResult";
        scope.Multiline = result.Multiline = true;
        check.Text = T("Access.Check");
        clear.Text = T("Expert.ClientClear");
        cancel.Text = T("Common.Cancel");
        AppUi.Primary(check);
        foreach (var action in new[] { file, key, clear, cancel }) AppUi.Secondary(action);
        file.Click += async (_, _) => await PickAsync(false);
        key.Click += async (_, _) => await PickAsync(true);
        clear.Click += (_, _) => { url.Text = ""; ResetInputs(); };
        cancel.Click += (_, _) => { if (active is null) Close(); else active.Cancel(); };
        check.Click += async (_, _) => await CheckAsync();
        kind.SelectedIndexChanged += (_, _) => ResetInputs();
        url.TextChanged += (_, _) => ResetInputs();
        user.TextChanged += (_, _) => { revision++; secret.Text = ""; };
        secret.TextChanged += (_, _) => revision++;
        surface.Controls.AddRange([kind, url, scope, user, file, key, secret, result, check, clear, cancel]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Closed += (_, _) => Stop();
        kind.SelectedIndex = 0;
        Arrange();
    }

    private SourceAuthorizationKind Kind => (SourceAuthorizationKind)kind.SelectedIndex;
    private string T(string key) => app.Localization[key];

    private void ResetInputs()
    {
        if (closed) return;
        revision++;
        user.Text = secret.Text = result.Text = "";
        primaryPath = keyPath = null;
        url.Placeholder = Kind == SourceAuthorizationKind.PeerTube
            ? "https://example.org/api/v1/videos/<UUID>" : "https://example.org/video.mp4";
        user.Visible = Kind == SourceAuthorizationKind.Basic;
        file.Visible = Kind is SourceAuthorizationKind.Netrc or SourceAuthorizationKind.Certificate;
        key.Visible = Kind == SourceAuthorizationKind.Certificate;
        file.Text = T("Common.OpenFile") + (key.Visible ? " · PEM" : " · netrc");
        key.Text = T("Common.OpenFile") + " · KEY";
        secret.Visible = Kind != SourceAuthorizationKind.Netrc;
        scope.Text = Kind == SourceAuthorizationKind.Certificate ? T("Access.KeyNotice") :
            Kind == SourceAuthorizationKind.PeerTube ? "GET  /api/v1/videos/<UUID>" : "HEAD  ·  HTTP Basic";
        Arrange();
    }

    private async Task PickAsync(bool separateKey)
    {
        if (closed || active is not null) return;
        try
        {
            var before = revision;
            var picker = new OpenFileDialog { Title = T("Common.OpenFile") };
            if (await picker.ShowDialog(this) != DialogResult.OK || closed || before != revision ||
                string.IsNullOrWhiteSpace(picker.FileName)) return;
            revision++;
            secret.Text = result.Text = "";
            if (separateKey) keyPath = picker.FileName;
            else primaryPath = picker.FileName;
            (separateKey ? key : file).Text = ExpertConsoleBox.VisibleText(System.IO.Path.GetFileName(picker.FileName));
        }
        catch (Exception) { if (!closed) result.Text = T("Access.Failed"); }
    }

    private async Task CheckAsync()
    {
        if (closed || active is not null) return;
        using var attempt = new CancellationTokenSource();
        active = attempt;
        foreach (var input in new Control[] { kind, url, user, secret, file, key, check, clear }) input.Enabled = false;
        var message = "Access.Failed";
        try
        {
            var before = revision;
            var address = url.Text;
            if (app.Authentication.Source != AuthenticationSource.None) return;
            using var approval = Kind switch
            {
                SourceAuthorizationKind.Basic => SourceAuthorization.Basic(address, user.Text, secret.Text, Clock),
                SourceAuthorizationKind.Netrc => SourceAuthorization.Machine(address, primaryPath ?? "", Clock),
                SourceAuthorizationKind.PeerTube => SourceAuthorization.VideoPassword(address, secret.Text, Clock),
                SourceAuthorizationKind.Certificate => SourceAuthorization.MutualTls(address, primaryPath ?? "", keyPath, secret.Text, Clock),
                _ => throw new InvalidDataException()
            };
            var notice = T("Access.Confirm") + "\n" + approval.Target.GetLeftPart(UriPartial.Authority);
            if (key.Visible) notice += "\n\n" + T("Access.KeyNotice");
            notice += "\n\n" + T("Access.Lifetime");
            using var prompt = AppMessageBox.Confirmation(Text, notice, T("Access.Check"), T("Common.Cancel"), "AccessConsent");
            prompt.Size = new(Math.Max(prompt.Size.Width, 620), AppTypography.TextHeight(320));
            if (await (Confirm?.Invoke(prompt) ?? prompt.ShowDialog(this)) != DialogResult.Yes ||
                closed || attempt.IsCancellationRequested || before != revision)
            {
                message = "Expert.Cancelled";
                return;
            }
            if (approval.Expired)
            {
                message = "Access.Expired";
                return;
            }
            result.Text = T("Expert.Running");
            var outcome = await (Execute?.Invoke(approval, address, attempt.Token) ??
                app.Authentication.CheckLocalSourceAsync(approval, address, attempt.Token));
            message = attempt.IsCancellationRequested ? "Expert.Cancelled" : outcome switch
            {
                SourceAccessResult.Available => "Access.Available",
                SourceAccessResult.Public => "Access.Public",
                SourceAccessResult.Expired => "Access.Expired",
                SourceAccessResult.TimedOut => "Access.TimedOut",
                SourceAccessResult.Denied => "Access.Denied",
                _ => "Access.Failed"
            };
        }
        catch (OperationCanceledException) { message = "Expert.Cancelled"; }
        catch (Exception) { message = "Access.Failed"; } // No exception data from credential handling enters logs.
        finally
        {
            active = null;
            if (!closed)
            {
                ResetInputs();
                foreach (var input in new Control[] { kind, url, user, secret, file, key, check, clear }) input.Enabled = true;
                result.Text = T(message);
            }
        }
    }

    private void Arrange()
    {
        var width = Math.Max(560, surface.Width - 40);
        kind.SetBounds(20, 16, width, 42);
        url.SetBounds(20, 70, width, 42);
        scope.SetBounds(20, 126, width, 66);
        user.SetBounds(20, 204, width, 44);
        file.SetBounds(20, 204, key.Visible ? width / 2 - 6 : width, 44);
        key.SetBounds(26 + width / 2, 204, width / 2 - 6, 44);
        secret.SetBounds(20, 262, width, 44);
        result.SetBounds(20, 324, width, 82);
        var third = (width - 24) / 3;
        check.SetBounds(20, 420, third, 44);
        clear.SetBounds(32 + third, 420, third, 44);
        cancel.SetBounds(44 + 2 * third, 420, third, 44);
    }

    private void Stop()
    {
        if (closed) return;
        closed = true;
        active?.Cancel();
        user.Text = secret.Text = url.Text = "";
        primaryPath = keyPath = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Stop();
        base.Dispose(disposing);
    }
}
