using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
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
            Assert.False(first.FormRoot.TitleBar.Visible);
            Assert.Empty(Descendants(root).OfType<ComboBox>());
            first.Input.PressKey(Keys.Escape);
            Pump(host, () => first.IsClosed);
            Assert.Same(url, window.FocusedControl);
            Click(host, form.Controls.Owner, "NavSettings");
            Pump(host, () => Descendants(form.Controls.Owner).OfType<SettingsView>().Any(view => view.Visible));
            var preferences = Descendants(form.Controls.Owner).OfType<SettingsView>().Single(view => view.Visible);
            Ui(host, () => preferences.ShowCategory("Personalization"));
            var selector = Find<ComboBox>(preferences, "CommandPaletteShortcut");
            Ui(host, () => selector.SelectedIndex = (int)CommandPaletteShortcut.ControlShiftK);
            Pump(host, () => selector.Enabled);
            Assert.Equal(CommandPaletteShortcut.ControlShiftK, services.Settings.Current.PaletteShortcut);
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

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    [InlineData(2.25)]
    [InlineData(2.5)]
    [InlineData(3.0)]
    public async Task CommandPaletteFitsItsFirstViewport(double scale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Diagnostics.StartSupport(DiagnosticModule.Application, TimeSpan.FromMinutes(15));
        using (var host = ModernFormsTestHost.Create())
        using (var owner = new Form())
        using (var form = new CommandPaletteForm(services, "Test commands", _ =>
            [new PaletteItem("Open", "", () => { })]))
        {
            var parent = host.Show(owner, new TestViewport(960, 600, scale));
            Ui(host, () => form.CenterOn(owner));
            var centered = owner.PointToScreen(new((owner.Size.Width - form.Size.Width) / 2,
                (owner.Size.Height - form.Size.Height) / 2));
            Assert.Equal(centered, form.Location);
            var window = host.ShowDialog(form, parent, new TestViewport(560, 390, scale));
            var panel = form.Controls.OfType<Panel>().Single();
            var search = Find<TextBox>(panel, "CommandPaletteSearch");
            var list = Find<ListBox>(panel, "CommandPaletteResults");
            var close = Find<Button>(panel, "CommandPaletteClose");
            Assert.False(form.TitleBar.Visible);
            Assert.False(form.UseSystemDecorations);
            Assert.Equal(FormStartPosition.Manual, form.StartPosition);
            Assert.Same(search, window.FocusedControl);
            Assert.Equal(panel.Width - 32, search.Width);
            Assert.True(list.Top > search.Bottom);
            Assert.True(list.Height >= 4 * list.ItemHeight);
            Assert.InRange(close.Bottom, list.Bottom + 1, panel.Height);
            Ui(host, form.Close);
            Pump(host, () => window.IsClosed);
        }
        await services.ShutdownAsync();
        services.Dispose();
        var records = await services.Diagnostics.Reader.PageAsync(new(Module: DiagnosticModule.Application, EventName: "Application.Layout.Completed"),
            0, 20, default);
        var layout = Assert.IsType<DiagnosticLayout>(Assert.Single(records.Events).Layout);
        Assert.Equal((int)(scale * 96), layout.Dpi);
        Assert.True(layout.Passes > 0);
        Assert.Contains(layout.Controls, part => part.Part == DiagnosticLayoutPart.Results && part.Width > 0 && part.Height > 0);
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
