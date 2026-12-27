using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Drawing.Size;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1040, 1.0)]
    [InlineData(-1440, -180, 1440, 915, 1.5)]
    [InlineData(1920, 45, 1366, 710, 2.25)]
    public void PaletteWorkAreaClampsBothCornersInPhysicalPixels(int x, int y, int width, int height, double scale)
    {
        var area = new CommandPaletteForm.WorkArea(new Rectangle(x, y, width, height), scale);
        var frame = new Size(2, 4);
        var limit = area.ClientLimit(frame);
        var window = new Size(Math.Min(740, limit.Width) + frame.Width, Math.Min(610, limit.Height) + frame.Height);
        Assert.Equal(new Point(x, y), area.Constrain(new Point(-5000, -5000), window));
        var edge = area.Constrain(new Point(5000, 5000), window);
        Assert.Equal(x + width - (int)Math.Ceiling(window.Width * scale), edge.X);
        Assert.Equal(y + height - (int)Math.Ceiling(window.Height * scale), edge.Y);
        Assert.True(area.Pixels.Contains(edge));
        Assert.Equal(edge, area.Constrain(edge, window));
    }

    [Fact]
    public async Task PaletteWorkAreaVeryShortViewportCanScrollToBottomWithoutLosingSelection()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            AppTypography.SetScale(200);
            using var owner = new Form();
            var parent = host.Show(owner, new TestViewport(510, 325, 1.5));
            var title = services.Localization["CommandPalette.Title"];
            using var form = new CommandPaletteForm(services, title, _ => Enumerable.Range(1, 20)
                .Select(index => new PaletteItem($"{title} {index}", title, () => { })).ToArray());
            Ui(host, () => form.CenterOn(owner));
            Assert.InRange(form.ClientSize.Height, 1, owner.ClientSize.Height);
            Assert.InRange(form.ClientSize.Width, 1, owner.ClientSize.Width);
            var dialog = host.ShowDialog(form, parent, new TestViewport(480, 240, 1.5));
            var panel = Root(form);
            var results = Find<ListBox>(panel, "CommandPaletteResults");
            for (var i = 0; i < 10; i++) dialog.Input.PressKey(Keys.Down);
            host.ProcessPendingWork();
            Assert.True(panel.AutoScroll);
            Assert.True(panel.VerticalScrollProperties.Maximum > 0);
            Ui(host, () => panel.VerticalScrollProperties.Value = panel.VerticalScrollProperties.Maximum);
            Assert.True(panel.VerticalScrollProperties.Value > 0);
            Assert.Equal(10, results.SelectedIndex);
            Ui(host, () => dialog.Resize(560, 390));
            Assert.False(panel.AutoScroll);
            Assert.InRange(10, results.FirstVisibleIndex, results.FirstVisibleIndex + results.VisibleItemCount - 1);
            Assert.InRange(Find<Button>(panel, "CommandPaletteClose").Bottom, results.Bottom + 1, panel.Height);
            dialog.Input.PressKey(Keys.Escape);
            Pump(host, () => dialog.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await services.ShutdownAsync(); }
    }
}
