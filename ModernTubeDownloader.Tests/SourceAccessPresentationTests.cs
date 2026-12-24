using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory, Trait("Fixture", "Stage3X")]
    [InlineData(true, "pl")]
    [InlineData(false, "en")]
    public async Task AccessConsentIsLocalSingleUseAndClearedOnTargetChange(bool modern, string language)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(modern ? AppThemeMode.Dark : AppThemeMode.Light);
        try
        {
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(language);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1250, 900);
            TestWindowHost palette = null!, modal = null!;
            SourceAccessForm dialog = null!;
            owner.PresentCommandPalette = form => (palette = host.ShowDialog(form, shell)).DialogCompletion!;
            owner.PresentAccess = form =>
            {
                dialog = form;
                modal = host.ShowDialog(form, shell);
                return modal.DialogCompletion!;
            };
            Assert.True(shell.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
            shell.Input.PressKey(Keys.Control | Keys.K);
            Pump(host, () => palette is not null);
            Ui(host, () => Find<TextBox>(Root(palette.FormRoot!), "CommandPaletteSearch").Text = "--client-certificate-key");
            palette.Input.PressKey(Keys.Enter);
            Pump(host, () => modal is not null);
            var root = Root(dialog);
            var url = Find<TextBox>(root, "AccessUrl");
            var user = Find<TextBox>(root, "AccessUser");
            var secret = Find<TextBox>(root, "AccessSecret");
            var kind = Find<ComboBox>(root, "AccessKind");
            var status = Find<Label>(root, "AccessResult");
            var calls = 0;
            var consents = 0;
            const string address = "https://check.example.test/video";
            var marker = Guid.NewGuid().ToString("N");
            dialog.Confirm = _ => Task.FromResult(++consents == 1 ? DialogResult.Cancel : DialogResult.Yes);
            dialog.Execute = (approval, target, token) =>
            {
                Assert.Equal(SourceAuthorizationKind.Basic, approval.Kind);
                Assert.Equal(address, target);
                Assert.DoesNotContain(marker, approval.ToString());
                calls++;
                return Task.FromResult(SourceAccessResult.Available);
            };
            Assert.Equal('●', secret.PasswordCharacter);
            Assert.Equal(app.Localization["Access.Title"], dialog.Text);
            foreach (var code in app.Localization.AvailableLanguages)
                foreach (var key in new[] { "Title", "User", "Password", "Check", "Confirm", "KeyNotice", "Available", "Denied", "Failed" })
                    Assert.False(string.IsNullOrWhiteSpace(app.Localization.GetResources(code)["Access." + key]));
            void Fill() => Ui(host, () => { url.Text = address; user.Text = "test"; secret.Text = marker; });
            Fill();
            Ui(host, () => url.Text = address + "2");
            Assert.Empty(secret.Text);
            Assert.Empty(user.Text);
            Fill();
            Ui(host, () => kind.SelectedIndex = 3);
            Assert.Empty(secret.Text);
            Assert.True(Find<Button>(root, "AccessKey").Visible);
            Ui(host, () => kind.SelectedIndex = 0);
            Assert.Equal(0, calls);
            Fill();
            Click(host, root, "AccessCheck");
            Pump(host, () => consents == 1 && secret.Text.Length == 0);
            Assert.Equal(0, calls);
            Fill();
            Click(host, root, "AccessCheck");
            Pump(host, () => calls == 1 && secret.Text.Length == 0);
            Assert.Equal(app.Localization["Access.Available"], status.Text);
            Assert.Empty(user.Text);
            Click(host, root, "AccessCheck");
            Assert.Equal(2, consents);
            Assert.Equal(1, calls);
            Click(host, root, "AccessClear");
            Assert.Empty(url.Text);
            Assert.Empty(status.Text);
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, default));
            Ui(host, dialog.Close);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }
}
