using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "pl", 1.0)]
    [InlineData(false, "en", 1.5)]
    [InlineData(false, "de-DE", 2.25)]
    [InlineData(true, "en", 1.0)]
    [InlineData(true, "pl", 1.5)]
    [InlineData(true, "de-DE", 2.25)]
    public async Task PaletteViewportKeepsLargeTextAndSelectionVisibleAcrossDpiChanges(bool modern, string language, double scale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            services.Localization.SetLanguage(language);
            AppTypography.SetScale(200);
            using var main = new MainForm(services, classicUi: !modern, backgroundActivation: true);
            TestWindowHost owner = null!;
            TestWindowHost? dialog = null;
            Ui(host, () => owner = host.Show(main, new TestViewport(1280, 760, scale)));
            main.PresentCommandPalette = form => (dialog = host.ShowDialog(form, owner, new TestViewport(560, 390, scale))).DialogCompletion!;
            var input = Find<TextBox>(main.Controls.Owner, "DownloadUrlInput");
            Assert.True(owner.Input.Focus(input));
            owner.Input.PressKey(Keys.Control | Keys.K);
            Pump(host, () => dialog is not null);
            var window = dialog!;
            var palette = Assert.IsType<CommandPaletteForm>(window.FormRoot);
            var root = Root(palette);
            var search = Find<TextBox>(root, "CommandPaletteSearch");
            var list = Find<ListBox>(root, "CommandPaletteResults");
            var close = Find<Button>(root, "CommandPaletteClose");
            Assert.Same(search, window.FocusedControl);
            Assert.False(palette.TitleBar.Visible);
            Assert.False(palette.UseSystemDecorations);
            Assert.True(list.Items.Count > 10);
            CheckLayout(0);
            for (var index = 1; index < list.Items.Count; index++)
            {
                window.Input.PressKey(Keys.Down);
                CheckLayout(index);
            }
            Assert.True(list.FirstVisibleIndex > 0);
            Ui(host, () => window.SetRenderScale(scale == 2.25 ? 1 : 2.25));
            CheckLayout(list.Items.Count - 1);
            Ui(host, () => window.Resize(760, 580));
            CheckLayout(list.Items.Count - 1, 5);
            Ui(host, () => window.Resize(560, 390));
            CheckLayout(list.Items.Count - 1);
            for (var index = list.Items.Count - 2; index >= 0; index--)
            {
                window.Input.PressKey(Keys.Up);
                CheckLayout(index);
            }
            Assert.Equal(0, list.FirstVisibleIndex);
            window.Input.PressKey(Keys.Escape);
            Pump(host, () => window.IsClosed);
            Assert.Same(input, owner.FocusedControl);
            host.Dispatcher.ThrowUnhandledExceptions();

            void CheckLayout(int index, int minimumRows = 3)
            {
                host.ProcessPendingWork();
                Assert.Equal(200, AppTypography.TextScale);
                Assert.Equal(22f, list.Font.SizeInPoints);
                Assert.True(list.Top > search.Bottom);
                Assert.InRange(close.Bottom, list.Bottom + 1, root.Height);
                Assert.True(list.Height >= minimumRows * list.ItemHeight, $"Visible rows {list.Height / list.ItemHeight}");
                Assert.Equal(index, list.SelectedIndex);
                Assert.InRange(index, list.FirstVisibleIndex, list.FirstVisibleIndex + list.VisibleItemCount - 1);
            }
        }
        finally { await services.ShutdownAsync(); }
    }

    [Theory]
    [InlineData("pl", 1.0)]
    [InlineData("en", 1.5)]
    [InlineData("de-DE", 2.25)]
    public async Task PaletteViewportSizesToOwnerAndEnterKeepsFullLongCaption(string language, double scale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Light);
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            services.Localization.SetLanguage(language);
            AppTypography.SetScale(200);
            using var owner = new Form();
            var parent = host.Show(owner, new TestViewport(1060, 700, scale));
            var caption = string.Join(" · ", Enumerable.Repeat(services.Localization["Settings.TemporaryDirectory"], 5));
            var alias = services.Localization["Dashboard.SettingsSearch"];
            using var form = new CommandPaletteForm(services, alias, _ => Enumerable.Range(1, 20)
                .Select(index => new PaletteItem($"{index} {caption}", alias, () => { })).ToArray());
            Ui(host, () => form.CenterOn(owner));
            Assert.InRange(form.ClientSize.Height, 500, 700);
            var dialog = host.ShowDialog(form, parent, new TestViewport(560, 390, scale));
            var root = Root(form);
            var list = Find<ListBox>(root, "CommandPaletteResults");
            for (var index = 1; index < 20; index++) dialog.Input.PressKey(Keys.Down);
            host.ProcessPendingWork();
            var status = Find<Control>(root, "CommandPaletteSelection");
            Assert.Contains("20 " + caption, status.AccessibleName);
            Assert.Contains(alias, status.AccessibleName);
            Assert.True(status.Top >= list.Bottom);
            Assert.True(status.Bottom <= Find<Button>(root, "CommandPaletteOpen").Top);
            dialog.Input.PressKey(Keys.Enter);
            Pump(host, () => dialog.IsClosed);
            Assert.Equal("20 " + caption, form.Chosen?.Name);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await services.ShutdownAsync(); }
    }
}
