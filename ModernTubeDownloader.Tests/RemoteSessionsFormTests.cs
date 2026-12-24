using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, 100)]
    [InlineData(true, 200)]
    public async Task RemoteSessionsFormOpensFromBothSettingsLayoutsWithoutStartingTheListener(bool modern, int scale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(modern ? AppThemeMode.Dark : AppThemeMode.Light);
        using (var host = ModernFormsTestHost.Create())
        using (var owner = new Form())
        {
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Appearance.Initialize();
            AppTypography.SetScale(scale);
            var settings = new SettingsView(services) { Dock = DockStyle.Fill };
            owner.Controls.Add(settings);
            var shell = host.Show(owner, 1280, 920);
            settings.ShowRemoteSessions = (dialog, _) =>
                host.ShowDialog(dialog, shell, new TestViewport(740, 580)).DialogCompletion!;
            Ui(host, () =>
            {
                AppTypography.SetDashboardPresentation(settings, modern);
                settings.SetDashboard(modern);
                settings.ShowCategory("WebRemote");
            });
            var button = Find<Button>(settings, "WebRemoteSessions");
            Assert.True(button.Visible && button.Enabled && button.Width > 0 && button.Height > 0);
            Assert.Equal(services.Localization["Settings.RemoteSessions"], button.Text);
            Assert.True(button.Right <= button.Parent!.Width && button.Bottom <= button.Parent.Height);
            Assert.True(button.Top >= Find<Label>(settings, "WebRemoteCodeExpiry").Bottom);
            Assert.True(button.Bottom <= Find<Button>(settings, "WebRemoteOpen").Top);
            Click(host, settings, "WebRemoteSessions");
            TestWindowHost? Dialog() => host.Windows.SingleOrDefault(window => !window.IsClosed && window.FormRoot is RemoteSessionsForm);
            Pump(host, () => Dialog() is not null);
            var root = Root(Dialog()!.FormRoot!);
            Assert.Equal(services.Localization["RemoteSessions.Empty"], Find<Label>(root, "RemoteSessionsSummary").Text);
            Assert.False(Find<Button>(root, "RemoteSessionsRevoke").Enabled);
            Click(host, root, "RemoteSessionsRefresh");
            Assert.False(services.WebRemote.IsRunning);
            Assert.Equal(PairingCodeState.Inactive, services.WebRemote.Pairing.Snapshot.State);
            Click(host, root, "RemoteSessionsClose");
            Pump(host, () => Dialog() is null);
        }
        await services.ShutdownAsync();
    }

    [Fact]
    public void RemoteSessionsFormKeepsTheSameGrantAcrossRefreshReorderingCancellationAndConfirmation()
    {
        var clock = new SessionDisplayClock();
        var pairing = new WebRemotePairing(clock);
        var text = new LocalizationService("en");
        pairing.Start();
        const string client = "192.0.2.42";
        var first = PairBrowser(pairing, client);
        var original = Assert.Single(pairing.Sessions);
        var shortId = original.Id.ToString("N")[..12];
        using var host = ModernFormsTestHost.Create();
        using var form = new RemoteSessionsForm(pairing, text);
        var window = host.Show(form, 740, 580);
        form.Confirm = prompt => host.ShowDialog(prompt, window, new TestViewport(640, 320)).DialogCompletion!;
        var root = Root(form);
        var table = Find<DataGridView>(root, "RemoteSessionsList");
        var revoke = Find<Button>(root, "RemoteSessionsRevoke");
        var details = Find<Label>(root, "RemoteSessionsDetails");
        Pump(host, () => table.Rows.Count == 1);
        Assert.False(revoke.Enabled);
        Ui(host, () => table.SelectedRowIndex = 0);
        Assert.True(revoke.Enabled);
        Assert.Contains(shortId, table.Rows[0].Cells[0].Value);
        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.True(pairing.Authenticate(first));
        Click(host, root, "RemoteSessionsRefresh");
        string Local(DateTimeOffset stamp) => stamp.ToLocalTime().ToString("G", text.Culture);
        Assert.Equal(text.Get("RemoteSessions.Details", Local(original.CreatedAt), Local(clock.GetUtcNow()),
            Local(original.ExpiresAt)), details.Text);
        var display = string.Join(" ", Descendants(root).Select(control => control.Text + " " + control.AccessibleName))
            + table.Rows[0].Cells[0].Value;
        Assert.False(display.Contains(first, StringComparison.Ordinal));
        Assert.DoesNotContain(client, display);
        Assert.DoesNotContain(original.Id.ToString("N"), display);

        var second = PairBrowser(pairing, "second");
        Pump(host, () => table.Rows.Count == 2);
        Assert.Equal(1, table.SelectedRowIndex);
        Assert.Contains(shortId, table.Rows[1].Cells[0].Value);
        Click(host, root, "RemoteSessionsRevoke");
        AnswerSessionPrompt(host, confirm: false);
        Pump(host, () => revoke.Enabled);
        Assert.True(pairing.Authenticate(first));
        Click(host, root, "RemoteSessionsRevoke");
        Pump(host, () => SessionPromptButton(host, true) is not null);
        clock.Advance(TimeSpan.FromMinutes(1));
        var third = PairBrowser(pairing, "third");
        AnswerSessionPrompt(host, confirm: true);
        Pump(host, () => Find<Label>(root, "RemoteSessionsStatus").Text == text.Get("RemoteSessions.Revoked", shortId));
        Assert.False(pairing.Authenticate(first));
        Assert.True(pairing.Authenticate(second));
        Assert.True(pairing.Authenticate(third));
        Assert.Equal(-1, table.SelectedRowIndex);
        Assert.False(revoke.Enabled);
        Assert.Equal(2, table.Rows.Count);
        Click(host, root, "RemoteSessionsClose");
        Pump(host, () => window.IsClosed);
        pairing.Stop();
        host.ProcessPendingWork();
        host.Dispatcher.ThrowUnhandledExceptions();
    }

    [Fact]
    public void RemoteSessionsFormRejectsStaleConfirmationAndDropsExpiredSessionsAtCapacity()
    {
        using var fixture = new Fixture();
        var clock = new SessionDisplayClock();
        var pairing = new WebRemotePairing(clock);
        var text = new LocalizationService("pl");
        pairing.Start();
        for (var index = 0; index < WebRemotePairing.MaxSessions; index++)
        {
            PairBrowser(pairing, $"fixture-{index}");
            clock.Advance(TimeSpan.FromSeconds(1));
        }
        var target = pairing.Sessions[0];
        using var host = ModernFormsTestHost.Create();
        AppTypography.SetScale(200);
        using var form = new RemoteSessionsForm(pairing, text);
        var window = host.Show(form, 570, 475);
        form.Confirm = prompt => host.ShowDialog(prompt, window, new TestViewport(860, 500)).DialogCompletion!;
        var root = Root(form);
        var table = Find<DataGridView>(root, "RemoteSessionsList");
        Pump(host, () => table.Rows.Count == WebRemotePairing.MaxSessions);
        Ui(host, () => table.SelectedRowIndex = 0);
        AssertGeometry(root, "Session inventory at 200%");
        Click(host, root, "RemoteSessionsRevoke");
        Pump(host, () => SessionPromptButton(host, true) is not null);
        Assert.True(pairing.RevokeSession(target.Id));
        var replacement = PairBrowser(pairing, "replacement");
        AnswerSessionPrompt(host, confirm: true);
        Pump(host, () => Find<Label>(root, "RemoteSessionsStatus").Text ==
            text.Get("RemoteSessions.Gone", target.Id.ToString("N")[..12]));
        Assert.True(pairing.Authenticate(replacement));
        Assert.Equal(WebRemotePairing.MaxSessions, pairing.Sessions.Count);
        Assert.Equal(-1, table.SelectedRowIndex);
        clock.Advance(WebRemotePairing.SessionLifetime);
        Click(host, root, "RemoteSessionsRefresh");
        Assert.Empty(table.Rows);
        Assert.False(Find<Button>(root, "RemoteSessionsRevoke").Enabled);
        Assert.Equal(text["RemoteSessions.Empty"], Find<Label>(root, "RemoteSessionsSummary").Text);
    }

    private static string PairBrowser(WebRemotePairing pairing, string client)
    {
        pairing.EnsureCode();
        var result = pairing.Pair(pairing.Snapshot.Code, client);
        Assert.Null(result.Error);
        return Assert.IsType<string>(result.Session);
    }

    private static Button? SessionPromptButton(ModernFormsTestHost host, bool confirm) =>
        host.Windows.Where(window => !window.IsClosed && window.FormRoot is MessageBoxForm)
            .SelectMany(window => Descendants(Root(window.FormRoot!))).OfType<Button>()
            .SingleOrDefault(button => button.AccessibleAutomationId ==
                (confirm ? "RemoteSessionsConsentConfirm" : "RemoteSessionsConsentCancel"));

    private static void AnswerSessionPrompt(ModernFormsTestHost host, bool confirm)
    {
        Pump(host, () => SessionPromptButton(host, confirm) is not null);
        Ui(host, () => SessionPromptButton(host, confirm)!.PerformClick());
    }

    private sealed class SessionDisplayClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 24, 12, 15, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(TimeSpan amount) => now += amount;
    }
}
