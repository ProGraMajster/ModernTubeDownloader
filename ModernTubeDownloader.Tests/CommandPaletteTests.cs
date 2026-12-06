using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandPaletteShortcutAndKeyboardUseCanonicalNavigationInBothShells(bool modern)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        using (var host = ModernFormsTestHost.Create())
        using (var form = new MainForm(services, classicUi: !modern, backgroundActivation: true))
        {
            TestWindowHost window = null!;
            Ui(host, () => window = host.Show(form, 1440, 900));
            form.PresentCommandPalette = dialog => host.ShowDialog(dialog, window).DialogCompletion!;
            var url = Find<TextBox>(form.Controls.Owner, "DownloadUrlInput");
            Assert.True(window.Input.Focus(url));
            window.Input.PressKey(Keys.Control | Keys.K);
            Pump(host, () => Palette() is not null);
            var first = Palette()!;
            var root = first.FormRoot!.Controls.OfType<Panel>().Single();
            var search = Find<TextBox>(root, "CommandPaletteSearch");
            Assert.Same(search, first.FocusedControl);
            var list = Find<ListBox>(root, "CommandPaletteResults");
            Assert.DoesNotContain(services.Localization["CommandPalette.FindHistory"], list.Items.Cast<object>().Select(item => item.ToString()));
            first.Input.PressKey(Keys.Down);
            Assert.Equal(1, list.SelectedIndex);
            if (Environment.GetEnvironmentVariable("MTD_STAGE6B_EVIDENCE") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                using var capture = first.CaptureRenderedSnapshot();
                File.WriteAllBytes(System.IO.Path.Combine(directory, modern ? "palette-modern.png" : "palette-classic.png"), capture.EncodePng());
            }
            var selector = Find<ComboBox>(root, "CommandPaletteShortcut");
            Ui(host, () => selector.SelectedIndex = (int)CommandPaletteShortcut.ControlShiftK);
            Pump(host, () => selector.Enabled);
            Assert.Equal(CommandPaletteShortcut.ControlShiftK, services.Settings.Current.PaletteShortcut);
            first.Input.PressKey(Keys.Escape);
            Pump(host, () => first.IsClosed);
            Assert.Same(url, window.FocusedControl);
            window.Input.PressKey(Keys.Control | Keys.K);
            Assert.Null(Palette());
            window.Input.PressKey(Keys.Control | Keys.Shift | Keys.K);
            Pump(host, () => Palette() is not null);
            var second = Palette()!;
            root = second.FormRoot!.Controls.OfType<Panel>().Single();
            search = Find<TextBox>(root, "CommandPaletteSearch");
            Ui(host, () => search.Text = services.Localization["Nav.History"]);
            Assert.Equal(services.Localization["Nav.History"], Find<ListBox>(root, "CommandPaletteResults").Items[0].ToString());
            second.Input.PressKey(Keys.Enter);
            Pump(host, () => second.IsClosed && Descendants(form.Controls.Owner).OfType<HistoryView>().Any(view => view.Visible));
            window.Input.PressKey(Keys.Control | Keys.Shift | Keys.K);
            Pump(host, () => Palette() is not null);
            var applicationPalette = Palette()!;
            var settingsCommand = Find<TextBox>(applicationPalette.FormRoot!.Controls.OfType<Panel>().Single(), "CommandPaletteSearch");
            Ui(host, () => settingsCommand.Text = services.Localization["Dashboard.SettingsSearch"]);
            applicationPalette.Input.PressKey(Keys.Enter);
            Pump(host, () => applicationPalette.IsClosed && Palette() is not null);
            var settingsPicker = Palette()!;
            var settingsQuery = Find<TextBox>(settingsPicker.FormRoot!.Controls.OfType<Panel>().Single(), "CommandPaletteSearch");
            Ui(host, () => settingsQuery.Text = services.Localization["Settings.TemporaryDirectory"]);
            settingsPicker.Input.PressKey(Keys.Enter);
            Pump(host, () => settingsPicker.IsClosed && Descendants(form.Controls.Owner).OfType<SettingsView>().Any(view => view.Visible));
            var settings = Descendants(form.Controls.Owner).OfType<SettingsView>().Single(view => view.Visible);
            Assert.NotNull(settings.SettingsSearchHighlightedTarget);
            Assert.Contains(Descendants(settings).OfType<Label>(), label => label.Visible &&
                label.Text == services.Localization["Settings.TemporaryDirectory"]);
            host.Dispatcher.ThrowUnhandledExceptions();

            TestWindowHost? Palette() => host.Windows.FirstOrDefault(value => !value.IsClosed && value.FormRoot is CommandPaletteForm);
        }
        await services.ShutdownAsync();
    }

    [Fact]
    public async Task CommandPaletteRechecksCommandAvailabilityBeforeKeyboardActivation()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        using (var host = ModernFormsTestHost.Create())
        {
            using var owner = new Form();
            var parent = host.Show(owner, 1280, 900);
            var available = true;
            using var form = new CommandPaletteForm(services, "Test commands", _ =>
                [new PaletteItem("Conditional", "", () => Assert.Fail("Disabled action ran"), () => available)]);
            var modal = host.ShowDialog(form, parent, new TestViewport(700, 500));
            available = false;
            modal.Input.PressKey(Keys.Enter);
            host.ProcessPendingWork();
            Assert.False(modal.IsClosed);
            Assert.Null(form.Chosen);
            Assert.Empty(Find<ListBox>(form.Controls.OfType<Panel>().Single(), "CommandPaletteResults").Items);
            Ui(host, form.Close);
            Pump(host, () => modal.IsClosed);
        }
        await services.ShutdownAsync();
    }
}
