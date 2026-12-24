using ModernFormsNext;
using ModernFormsNext.Accessibility;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Shell;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

[Collection("ModernFormsNext TestHost")]
public sealed class DownloadsDashboardPresentationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(AppThemeMode.Dark, AppThemeMode.Light, 100)]
    [InlineData(AppThemeMode.Light, AppThemeMode.Dark, 100)]
    [InlineData(AppThemeMode.Dark, AppThemeMode.Light, 200)]
    [InlineData(AppThemeMode.Light, AppThemeMode.Dark, 200)]
    public async Task RetainedReadonlyInspectorFieldsRenderLikeFreshFieldsAfterThemeChange(AppThemeMode initial, AppThemeMode target, int scale)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-readonly-inspector-theme-" + Guid.NewGuid().ToString("N"));
        AppServices? services = null;
        Task? write = null;
        try
        {
            services = await CreateServicesAsync(directory);
            services.Appearance.Profile.InterfaceMode = AppInterfaceMode.ModernDashboard;
            services.Appearance.Profile.Global.Theme = (AppearanceTheme)(int)initial;
            services.Appearance.Profile.Global.Animations = false;
            services.Appearance.Profile.Typography.AppTextScale = scale;
            services.Settings.Current.ThemeMode = initial;
            var item = new ModernTubeDownloader.Models.DownloadQueueItem
            {
                Title = "Theme test — Łódź", SourceUrl = "https://example.test/watch/readonly-fields",
                SelectedFormats = new ModernTubeDownloader.Models.FormatSelection("18", null, "mp4", null, false, false),
                RawMetadataJson = """{"id":"readonly","duration":120,"formats":[{"format_id":"18","ext":"mp4","height":720,"vcodec":"h264","acodec":"mp4a.40.2","url":"https://example.test/file"}]}"""
            };
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                var root = new Panel(); AppUi.Surface(root);
                AppTypography.SetDashboardPresentation(root, true);
                var window = host.Show(root, 1400, 960);
                // Exercise the production inspector/editor constructors after the
                // window exists, matching late-created dashboard theme bindings.
                var inspector = CreateInspector();
                var audio = Find<TextBox>(inspector, "InspectorAudio");
                var folder = Find<TextBox>(inspector, "InspectorFolder");
                var audioText = audio.Text; var folderText = folder.Text;
                Assert.Equal("mp4a.40.2", audioText);
                Assert.False(string.IsNullOrWhiteSpace(folderText));
                Assert.True(audio.ReadOnly && folder.ReadOnly && audio.Enabled && folder.Enabled);
                var textChanges = 0;
                audio.TextChanged += (_, _) => textChanges++;
                folder.TextChanged += (_, _) => textChanges++;
                using var before = window.CaptureRenderedSnapshot();
                write = services.Appearance.SetModeAsync(target);
                host.ProcessPendingWork();
                using var retained = window.CaptureRenderedSnapshot();
                Assert.Equal(audioText, audio.Text); Assert.Equal(folderText, folder.Text);
                Assert.Equal(0, textChanges);
                Assert.True(audio.ReadOnly && folder.ReadOnly && audio.Enabled && folder.Enabled);
                Assert.False(before.CopyPixels().SequenceEqual(retained.CopyPixels()), "The target palette must change the rendered inspector.");
                root.Controls.Remove(inspector); inspector.Dispose();
                var freshInspector = CreateInspector();
                Assert.Equal(audioText, Find<TextBox>(freshInspector, "InspectorAudio").Text);
                Assert.Equal(folderText, Find<TextBox>(freshInspector, "InspectorFolder").Text);
                using var fresh = window.CaptureRenderedSnapshot();
                Assert.True(retained.CopyPixels().SequenceEqual(fresh.CopyPixels()),
                    "The retained inspector, including read-only glyphs, must render exactly like a fresh inspector in the target theme.");
                host.Dispatcher.ThrowUnhandledExceptions();

                DashboardInspector CreateInspector()
                {
                    var value = new DashboardInspector(services);
                    root.Controls.Add(value); AppTypography.SetDashboardPresentation(value, true);
                    value.SetBounds(10, 10, 1380, 940); value.ShowQueue(item);
                    host.ProcessPendingWork(); return value;
                }
            }
            if (write is not null) await write;
        }
        finally
        {
            if (write is not null) await write;
            if (services is not null) { await services.ShutdownAsync(); services.Dispose(); }
            AppTypography.SetScale(100); AppearancePresentation.Current = new();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(100, 1100)]
    [InlineData(200, 1536)]
    public async Task ThemeTransactionRetainsOpenDrawerDraftAndWidgetsWithoutResize(int scale, int width)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-downloads-theme-drawer-" + Guid.NewGuid().ToString("N"));
        AppServices? services = null;
        try
        {
            services = await CreateServicesAsync(directory);
            services.Appearance.Profile.InterfaceMode = AppInterfaceMode.ModernDashboard;
            services.Appearance.Profile.Global.Animations = false;
            services.Appearance.Profile.Global.Theme = AppearanceTheme.Dark;
            services.Settings.Current.ThemeMode = AppThemeMode.Dark;
            services.Appearance.Profile.Typography.AppTextScale = scale;
            services.Appearance.Profile.ModernDashboardShell.Inspector = DashboardInspectorMode.Auto;
            services.Appearance.Profile.ModernDashboardShell.Widgets = DashboardWidgetsMode.All;
            var item = new ModernTubeDownloader.Models.DownloadQueueItem
            {
                Title = "Retained drawer draft", SourceUrl = "https://example.test/watch/theme-drawer",
                RawMetadataJson = """{"id":"drawer","duration":120,"formats":[{"format_id":"18","ext":"mp4","height":720,"vcodec":"h264","acodec":"aac","url":"https://example.test/file"}]}"""
            };
            services.Queue.Add(item);
            using (var host = ModernFormsTestHost.Create())
            using (var form = new MainForm(services, backgroundActivation: true))
            {
                Ui(() => host.Show(form, width, 1024));
                var view = Assert.Single(form.Controls.SelectMany(control => new[] { control }.Concat(Descendants(control))).OfType<DownloadsView>());
                Ui(() =>
                {
                    form.Navigate(AppPageId.Downloads);
                    view.RevealQueueItem(item.Id);
                    var toggle = Find<Button>(view, "DashboardToggleInspector");
                    Assert.True(toggle.Visible && toggle.Width > 0,
                        $"Drawer fixture must expose its toggle: page={view.ClientSize}, viewport={view.DisplayRectangle}, scale={scale}.");
                    toggle.PerformClick();
                });
                var inspector = Find<DashboardInspector>(view, "DashboardInspector");
                var widgets = Find<Control>(view, "DashboardWidgets");
                var quality = Find<ComboBox>(inspector, "InspectorQuality");
                var container = Find<ComboBox>(inspector, "InspectorContainer");
                Ui(() =>
                {
                    quality.SelectedIndex = 4; container.SelectedIndex = 2;
                    Find<Button>(inspector, "InspectorOptions").PerformClick();
                    Find<ComboBox>(inspector, "InspectorRangeMode").SelectedIndex = 1;
                    Find<TextBox>(inspector, "InspectorRangeStart").Text = "00:00:02";
                    Find<TextBox>(inspector, "InspectorRangeEnd").Text = "00:00:10";
                });
                var pageSize = view.ClientSize;
                var processor = services.Processor;
                var darkInput = quality.Style.GetBackgroundColor();
                var darkCanvas = AppUi.GetColor(DownloadsVisual.Background);
                AssertRetainedPresentation();

                foreach (var target in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                {
                    Task? change = null;
                    Ui(() => change = services.Appearance.SetModeAsync(target));
                    // Match the existing shell lifecycle tests: pump the owning UI
                    // while persistence completes; the poll is not a layout delay.
                    var deadline = DateTime.UtcNow.AddSeconds(5);
                    while (!change!.IsCompleted && DateTime.UtcNow < deadline)
                    { host.ProcessPendingWork(); Thread.Sleep(5); }
                    Assert.True(change!.IsCompleted, "The isolated theme transaction did not complete.");
                    await change; host.ProcessPendingWork();
                    // No resize, inspector toggle, selection refresh or synthetic layout:
                    // the real presentation transaction must restore the retained page.
                    AssertRetainedPresentation();
                    if (target == AppThemeMode.Light)
                    {
                        Assert.NotEqual(darkInput, quality.Style.GetBackgroundColor());
                        Assert.NotEqual(darkCanvas, AppUi.GetColor(DownloadsVisual.Background));
                    }
                    else
                    {
                        Assert.Equal(darkInput, quality.Style.GetBackgroundColor());
                        Assert.Equal(darkCanvas, AppUi.GetColor(DownloadsVisual.Background));
                    }
                }

                Ui(() => form.Navigate(AppPageId.Other));
                Ui(() => form.Navigate(AppPageId.Downloads));
                AssertRetainedPresentation();
                host.Dispatcher.ThrowUnhandledExceptions();

                void AssertRetainedPresentation()
                {
                    Assert.Equal(pageSize, view.ClientSize);
                    Assert.Same(processor, services.Processor);
                    Assert.Equal(item.Id, view.SelectedItemId);
                    Assert.Same(inspector, Find<DashboardInspector>(view, "DashboardInspector"));
                    Assert.Same(quality, Find<ComboBox>(inspector, "InspectorQuality"));
                    Assert.True(inspector.Visible && inspector.Width > 0 && inspector.Height > 0,
                        $"The open drawer lost its bounds: {inspector.Bounds}.");
                    Assert.True(inspector.Top >= Find<Control>(view, "DashboardQueuePanel").Bottom,
                        "This case must exercise the narrow drawer rather than the inline inspector.");
                    Assert.True(widgets.Visible && widgets.Width > 0 && widgets.Height > 0);
                    Assert.True(widgets.Top >= inspector.Bottom);
                    Assert.Contains(widgets.Controls, control => control.Visible);
                    Assert.All(widgets.Controls.Where(control => control.Visible), control =>
                        Assert.True(control.Width > 0 && control.Height > 0, $"Widget lost its bounds: {control.Bounds}."));
                    foreach (var field in new Control[] { quality, container })
                    {
                        Assert.True(field.Visible && field.Width > 0 && field.Height > 0);
                        var fieldPosition = field.PointToScreen(System.Drawing.Point.Empty);
                        var inspectorPosition = inspector.PointToScreen(System.Drawing.Point.Empty);
                        Assert.InRange(fieldPosition.X - inspectorPosition.X, 0, inspector.ClientSize.Width - field.Width);
                    }
                    Assert.False(Assert.IsType<AccessibleScrollInfo>(inspector.AccessibilityObject.ScrollInfo).Horizontal.IsScrollable);
                    Assert.Equal(4, quality.SelectedIndex); Assert.Equal(2, container.SelectedIndex);
                    Assert.Equal(1, Find<ComboBox>(inspector, "InspectorRangeMode").SelectedIndex);
                    Assert.Equal("00:00:02", Find<TextBox>(inspector, "InspectorRangeStart").Text);
                    Assert.Equal("00:00:10", Find<TextBox>(inspector, "InspectorRangeEnd").Text);
                    Assert.Equal("best", item.QualityPresetId); // Appearance must not commit a draft.
                    Assert.Same(item, services.Queue.Find(item.Id));
                }
                void Ui(Action action)
                { host.Dispatcher.Post(action); host.ProcessPendingWork(); host.Dispatcher.ThrowUnhandledExceptions(); }
            }
        }
        finally
        {
            if (services is not null) { await services.ShutdownAsync(); services.Dispose(); }
            AppTypography.SetScale(100); AppearancePresentation.Current = new();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static IEnumerable<Control> Descendants(Control parent)
    { foreach (var child in parent.Controls) { yield return child; foreach (var nested in Descendants(child)) yield return nested; } }

    [Theory]
    [InlineData(100)] [InlineData(150)] [InlineData(200)]
    public async Task EmptyInspectorReflowsWhenItsHiddenPageIsFirstShown(int scale)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-empty-inspector-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(scale);
                var root = new Panel(); var page = new Panel { Visible = false, Width = 1200, Height = 700 }; root.Controls.Add(page);
                var inspector = new DashboardInspector(services); page.Controls.Add(inspector);
                AppTypography.SetDashboardPresentation(root, true); host.Show(root, 1280, 720);
                inspector.SetBounds(800, 60, 560, 580); inspector.SetBounds(900, 60, 300, 580);
                page.Visible = true; host.ProcessPendingWork();
                Assert.False(Assert.IsType<AccessibleScrollInfo>(inspector.AccessibilityObject.ScrollInfo).Horizontal.IsScrollable);
                Assert.All(inspector.Controls.Where(c => !c.Visible), c => Assert.Equal(System.Drawing.Rectangle.Empty, c.Bounds));
            }
            await services.ShutdownAsync();
        }
        finally { AppTypography.SetScale(100); AppearancePresentation.Current = new(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    [InlineData(200)]
    public async Task StartingDirectlyInModernKeepsTheAnalysisRangeVisible(int scale)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-modern-start-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(scale);
                var view = new DownloadsView(services, useDashboard: true);
                AppTypography.SetDashboardPresentation(view, true); host.Show(view, 1280, 900); view.SetDashboard(true);
#pragma warning disable xUnit1031 // Keep the TestHost on its owning thread.
                view.AcceptExternalUrlAsync("https://example.test/watch/sample123", true).GetAwaiter().GetResult();
#pragma warning restore xUnit1031
                foreach (var custom in new[] { false, true, false })
                {
                    var mode = Find<ComboBox>(view, "VideoRangeMode"); mode.SelectedIndex = custom ? 1 : 0; host.ProcessPendingWork();
                    var range = Assert.IsType<MediaRangeEditor>(mode.Parent);
                    Assert.True(range.ResponsiveLayout); Assert.True(range.Visible); Assert.True(range.Height >= mode.Height);
                    Assert.All(range.Controls.Where(c => c.Visible), c => { Assert.True(c.Height > 0); Assert.True(c.Bottom <= range.Height); Assert.True(c.Right <= range.ClientSize.Width); });
                    Assert.All(range.Controls.OfType<Label>().Where(c => c.Visible), c => Assert.True(c.Width >= DashboardVisual.TextWidth(c, c.Text), c.Text));
                    var add = Find<Button>(view, "AddToQueueButton");
                    Assert.True(add.Width >= DashboardVisual.ActionWidth(add), "Analysis action text must fit its current rendered style and padding.");
                    Assert.True(Find<Button>(view, "AddToQueueButton").Top >= range.Bottom);
                }
            }
            await services.ShutdownAsync();
        }
        finally { AppTypography.SetScale(100); AppearancePresentation.Current = new(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(100, 1280)]
    [InlineData(150, 1469)]
    [InlineData(200, 1800)]
    public async Task AnalysisCardTracksVisibleRangeContentAndRestoresClassic(int scale, int width)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-analysis-geometry-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(scale);
                var view = new DownloadsView(services); host.Show(view, width, 900); host.ProcessPendingWork();
#pragma warning disable xUnit1031 // Native test host lifetime stays on its UI thread.
                view.AcceptExternalUrlAsync("https://example.test/watch/sample123", true).GetAwaiter().GetResult();
#pragma warning restore xUnit1031
                host.ProcessPendingWork();
                var preview = Find<Panel>(view, "PreviewCard");
                var classic = preview.Controls.ToDictionary(c => c, c => c.Bounds);
                var classicHeight = preview.Height;
                AppTypography.SetDashboardPresentation(view, true); view.SetDashboard(true); host.ProcessPendingWork();
                var fullHeight = preview.Height;
                foreach (var custom in new[] { true, false, true, false })
                {
                    Find<ComboBox>(view, "VideoRangeMode").SelectedIndex = custom ? 1 : 0; host.ProcessPendingWork();
                    var range = (MediaRangeEditor)Find<ComboBox>(view, "VideoRangeMode").Parent!;
                    Assert.True(range.Height >= Find<ComboBox>(view, "VideoRangeMode").Height);
                    Assert.InRange(range.Height - range.Controls.Where(c => c.Visible).Max(c => c.Bottom), 0, 4);
                    Assert.All(preview.Controls.Where(c => !c.Visible), c => Assert.Equal(System.Drawing.Rectangle.Empty, c.Bounds));
                    Assert.All(preview.Controls.Where(c => c.Visible), c => { Assert.InRange(c.Left, 8, preview.Width); Assert.True(c.Right <= preview.Width - 8); Assert.True(c.Bottom <= preview.Height - 8); });
                    Assert.Equal(custom, Find<Label>(view, "VideoRangeKeyframeHint").Visible);
                    var last = preview.Controls.Where(c => c.Visible).Max(c => c.Bottom);
                    Assert.InRange(preview.Height - last, 8, 18);
                    Assert.False(Assert.IsType<AccessibleScrollInfo>(view.AccessibilityObject.ScrollInfo).Horizontal.IsScrollable);
                    if (!custom) Assert.Equal(fullHeight, preview.Height);
                }
                DashboardVisual.RestoreTree(view); AppTypography.SetDashboardPresentation(view, false); view.SetDashboard(false); host.ProcessPendingWork();
                Assert.Equal(classicHeight, preview.Height);
                Assert.All(classic, pair => Assert.Equal(pair.Value, pair.Key.Bounds));
            }
            await services.ShutdownAsync();
        }
        finally { AppTypography.SetScale(100); AppearancePresentation.Current = new(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(100, 300)]
    [InlineData(150, 380)]
    [InlineData(200, 440)]
    public async Task InspectorReflowsAfterItsVerticalRailAppearsAndRangeUsesVisibleContent(int scale, int width)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-inspector-geometry-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(scale);
                var inspector = new DashboardInspector(services);
                AppTypography.SetDashboardPresentation(inspector, true);
                inspector.ShowQueue(new ModernTubeDownloader.Models.DownloadQueueItem
                {
                    Title = "Długi tytuł Łódź 日本語", Channel = "Test channel", SourceUrl = "https://example.test/video",
                    Status = ModernTubeDownloader.Models.DownloadStatus.Queued,
                    RawMetadataJson = "{\"id\":\"test\",\"title\":\"Długi tytuł Łódź 日本語\",\"duration\":120}"
                });
                host.Show(inspector, width, 450); host.ProcessPendingWork();
                foreach (var custom in new[] { false, true, false })
                {
                    Find<Button>(inspector, "InspectorOptions").PerformClick();
                    Find<ComboBox>(inspector, "InspectorRangeMode").SelectedIndex = custom ? 1 : 0;
                    host.ProcessPendingWork();
                    var scroll = Assert.IsType<AccessibleScrollInfo>(inspector.AccessibilityObject.ScrollInfo);
                    Assert.False(scroll.Horizontal.IsScrollable, "Inspector Options acquired horizontal scrolling after the vertical rail appeared.");
                    foreach (var id in new[] { "InspectorQuality", "InspectorContainer", "InspectorRangeMode", "InspectorRangeStart", "InspectorRangeEnd", "InspectorApplyOptions" })
                    {
                        var control = Find<Control>(inspector, id);
                        if (control.Visible) Assert.InRange(control.Right, 1, control.Parent!.ClientSize.Width);
                    }
                    var range = (MediaRangeEditor)Find<ComboBox>(inspector, "InspectorRangeMode").Parent!;
                    var last = range.Controls.Where(c => c.Visible).Max(c => c.Bottom);
                    Assert.InRange(range.Height - last, 0, 4);
                    Assert.All(range.Controls.Where(c => !c.Visible), c => Assert.Equal(System.Drawing.Rectangle.Empty, c.Bounds));
                    Find<Button>(inspector, "InspectorDetails").PerformClick(); host.ProcessPendingWork();
                    Assert.False(Assert.IsType<AccessibleScrollInfo>(inspector.AccessibilityObject.ScrollInfo).Horizontal.IsScrollable);
                    host.Resize(width + 200, 700); host.ProcessPendingWork(); host.Resize(width, 450); host.ProcessPendingWork();
                }
                inspector.Clear(); host.ProcessPendingWork();
                Assert.All(inspector.Controls.Where(c => !c.Visible), c => Assert.Equal(System.Drawing.Rectangle.Empty, c.Bounds));
                Assert.False(Assert.IsType<AccessibleScrollInfo>(inspector.AccessibilityObject.ScrollInfo).Horizontal.IsScrollable);
            }
            await services.ShutdownAsync();
        }
        finally { AppTypography.SetScale(100); AppearancePresentation.Current = new(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(100, 288)] [InlineData(150, 380)] [InlineData(200, 440)]
    public async Task InlineOptionsShareDraftValidateAndPersistWithoutEditingStartedItems(int scale, int width)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-inline-options-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            var item = new ModernTubeDownloader.Models.DownloadQueueItem
            {
                Title = "Queued inline test", SourceUrl = "https://www.youtube.com/watch?v=isolatedQA",
                RawMetadataJson = """{"id":"inline","duration":120,"formats":[{"format_id":"18","ext":"mp4","height":720,"vcodec":"h264","acodec":"aac","url":"https://example.test/file"}]}"""
            };
            services.Queue.Add(item);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(scale);
                var inspector = new DashboardInspector(services); AppTypography.SetDashboardPresentation(inspector, true);
                inspector.ShowQueue(item); host.Show(inspector, width, 620); host.ProcessPendingWork();
                var quality = Find<ComboBox>(inspector, "InspectorQuality");
                var container = Find<ComboBox>(inspector, "InspectorContainer");
                Assert.True(quality.Visible && quality.Enabled && container.Visible && container.Enabled);
                Find<Control>(inspector, "InspectorSource").Select(); host.Input.PressKey(Keys.Tab);
                Assert.True(Find<Button>(inspector, "InspectorCopyUrl").Selected);
                container.Select(); host.Input.PressKey(Keys.Tab); Assert.True(quality.Selected);
                host.Input.PressKey(Keys.Shift | Keys.Tab); Assert.True(container.Selected);
                quality.Enabled = false; host.Input.PressKey(Keys.Tab);
                Assert.True(Find<Button>(inspector, "InspectorSubtitles").Selected);
                quality.Enabled = true;
                quality.SelectedIndex = 4; container.SelectedIndex = 2;
                Find<Button>(inspector, "InspectorOptions").PerformClick();
                var mode = Find<ComboBox>(inspector, "InspectorRangeMode"); mode.SelectedIndex = 1;
                var start = Find<TextBox>(inspector, "InspectorRangeStart"); var end = Find<TextBox>(inspector, "InspectorRangeEnd");
                start.Text = "00:00:02"; end.Text = "00:00:10";
                Find<Button>(inspector, "InspectorDetails").PerformClick();
                inspector.ShowQueue(item); // Progress/selection refresh must not erase the draft.
                Assert.Same(quality, Find<ComboBox>(inspector, "InspectorQuality"));
                Assert.Equal(4, quality.SelectedIndex); Assert.Equal(2, container.SelectedIndex);
                Assert.Equal(1, mode.SelectedIndex); Assert.Equal("00:00:02", start.Text);
                Assert.Equal("best", item.QualityPresetId); // No writes before Apply.
                Find<Button>(inspector, "InspectorApplyOptions").PerformClick();
                Assert.Equal("720", item.QualityPresetId);
                Assert.Equal(ModernTubeDownloader.Models.PreferredVideoContainer.Mkv, item.PreferredVideoContainer);
                Assert.Equal(TimeSpan.FromSeconds(2), item.RequestedRange.Start);
                Assert.Equal(TimeSpan.FromSeconds(10), item.RequestedRange.End);
                Find<Button>(inspector, "InspectorOptions").PerformClick();
                end.Text = "00:00:01"; Find<Button>(inspector, "InspectorApplyOptions").PerformClick();
                Assert.Equal(TimeSpan.FromSeconds(10), item.RequestedRange.End); // Rejected range is not persisted.
                end.Text = "00:00:10";
                services.Queue.Update(item.Id, value => value.Status = ModernTubeDownloader.Models.DownloadStatus.DownloadingVideo);
                quality.SelectedIndex = 1;
                Find<Button>(inspector, "InspectorApplyOptions").PerformClick(); // Status changed before UI notification.
                Assert.Equal("720", item.QualityPresetId);
                foreach (var state in new[] { ModernTubeDownloader.Models.DownloadStatus.DownloadingVideo, ModernTubeDownloader.Models.DownloadStatus.Completed })
                {
                    services.Queue.Update(item.Id, value => value.Status = state); inspector.ShowQueue(item);
                    Assert.False(quality.Enabled); Assert.False(container.Enabled);
                    Assert.False(Find<Button>(inspector, "InspectorSubtitles").Enabled);
                    Assert.True(Find<TextBox>(inspector, "InspectorFolder").ReadOnly);
                    Assert.True(Find<TextBox>(inspector, "InspectorAudio").ReadOnly);
                    host.ProcessPendingWork();
                    Assert.False(Assert.IsType<AccessibleScrollInfo>(inspector.AccessibilityObject.ScrollInfo).Horizontal.IsScrollable);
                }
            }
            await services.Queue.SaveAsync();
            using var document = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(AppPaths.Create(directory).QueueFile));
            Assert.Equal("720", document.RootElement[0].GetProperty("qualityPresetId").GetString());
            await services.ShutdownAsync();
        }
        finally { AppTypography.SetScale(100); AppearancePresentation.Current = new(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3F5")]
    public async Task InspectorReadsLargeSavedFormatsOnlyAfterOpeningOptions()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-deferred-inspector-" + Guid.NewGuid().ToString("N"));
        try
        {
            var profile = AppPaths.Create(directory);
            profile.EnsureCreated();
            var item = new Models.DownloadQueueItem
            {
                Title = "Deferred format fixture", SourceUrl = "https://example.test/format",
                RawMetadataJson = """{"id":"fixture","formats":[{"format_id":"18","height":720}],"description":""" +
                    "\"" + new string('a', 74_000) + "\"}"
            };
            await new QueuePersistenceService(profile, new NullAppLogger()).SaveAsync([item]);
            using var services = await CreateServicesAsync(directory);
            var observed = new System.Collections.Concurrent.ConcurrentQueue<QueueStoreTrace.Sample>();
            QueueStoreTrace.Observer = observed.Enqueue;
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                var inspector = new DashboardInspector(services);
                AppTypography.SetDashboardPresentation(inspector, true);
                inspector.ShowQueue(Assert.Single(services.Queue.Snapshot()));
                host.Show(inspector, 380, 620);
                host.ProcessPendingWork();
                var quality = Find<ComboBox>(inspector, "InspectorQuality");
                Assert.False(quality.Enabled);
                Assert.Empty(observed);
                Find<Button>(inspector, "InspectorOptions").PerformClick();
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    host.ProcessPendingWork();
                    return quality.Enabled;
                }, TimeSpan.FromSeconds(4)), "Deferred format choices did not reach the inspector dispatcher.");
                Assert.Single(observed, sample => sample.Operation == "MetadataOpened");
                Find<Button>(inspector, "InspectorOptions").PerformClick();
                host.ProcessPendingWork();
                Assert.Single(observed, sample => sample.Operation == "MetadataOpened");
            }
            await services.ShutdownAsync();
        }
        finally
        {
            QueueStoreTrace.Observer = null;
            AppearancePresentation.Current = new();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3G")]
    public async Task MetadataOnlyAnalysisKeepsDetailsAndRetryButCannotAdd(bool dashboard)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-3g-metadata-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                var view = new DownloadsView(services, useDashboard: dashboard);
                host.Show(view, 1240, 900);
                view.SetDashboard(dashboard);
                const string url = "https://example.test/3g/no-formats";
#pragma warning disable xUnit1031 // Keep the TestHost on its owner thread during each analysis.
                view.AcceptDesktopUrlAsync(url).GetAwaiter().GetResult();
                Assert.False(Find<Button>(view, "DetailsButton").Visible);
                services.Settings.Current.AllowMetadataOnlyAnalysis = true;
                view.AcceptDesktopUrlAsync(url).GetAwaiter().GetResult();
                host.ProcessPendingWork();
                Assert.True(Find<Button>(view, "DetailsButton").Enabled);
                Assert.True(Find<Button>(view, "AnalyzeButton").Enabled);
                var add = Find<Button>(view, "AddToQueueButton");
                Assert.False(add.Visible);
                add.PerformClick();
                Assert.Empty(services.Queue.Snapshot());
                Assert.Empty(services.History.Snapshot());
                view.AcceptDesktopUrlAsync("https://example.test/watch/sample-ready").GetAwaiter().GetResult();
                host.ProcessPendingWork();
                Assert.True(add.Enabled && add.Visible);
#pragma warning restore xUnit1031
            }
            await services.ShutdownAsync();
        }
        finally
        {
            AppearancePresentation.Current = new();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static T Find<T>(Control root, string id) where T : Control
    {
        if (root.AccessibleAutomationId == id) return (T)root;
        foreach (var child in root.Controls) { var result = FindOrNull<T>(child, id); if (result is not null) return result; }
        throw new InvalidOperationException(id);
    }
    private static T? FindOrNull<T>(Control root, string id) where T : Control
    {
        if (root.AccessibleAutomationId == id) return (T)root;
        foreach (var child in root.Controls) { var result = FindOrNull<T>(child, id); if (result is not null) return result; }
        return null;
    }

    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    [InlineData(200)]
    public async Task HiddenClassicPanelsDoNotKeepWideScrollCanvasAfterModernResize(int scale)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-downloads-canvas-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize(); AppTypography.SetScale(scale);
                var view = new DownloadsView(services); host.Show(view, 2880, 1200); host.ProcessPendingWork();
                var sharedControls = view.Controls.ToArray();
                AppTypography.SetDashboardPresentation(view, true); view.SetDashboard(true);
                host.Resize(1469, 900); host.ProcessPendingWork();
                Assert.Equal(1469, view.Width);
                var scroll = Assert.IsType<AccessibleScrollInfo>(view.AccessibilityObject.ScrollInfo);
                var geometry = string.Join("; ", view.Controls.Select(control => $"{control.GetType().Name}/{control.AccessibleAutomationId}: visible={control.Visible} bounds={control.Bounds}"));
                Assert.False(scroll.Horizontal.IsScrollable, geometry);
                Assert.All(sharedControls.Where(control => !control.Visible), control => Assert.Equal(System.Drawing.Rectangle.Empty, control.Bounds));
                var mode = Find<ComboBox>(view, "DownloadInputMode");
                var address = Find<Button>(view, "AddressNetwork");
                Assert.True(address.Visible && address.Width > 0);
                host.Dispatcher.Post(() => mode.SelectedIndex = 1);
                host.ProcessPendingWork();
                host.Dispatcher.ThrowUnhandledExceptions();
                Assert.All(new Control[] { address, Find<Button>(view, "OrdinaryNetwork"), Find<Label>(view, "AnalysisRoutes") },
                    control =>
                    {
                        Assert.False(control.Visible);
                        Assert.Equal(System.Drawing.Rectangle.Empty, control.Bounds);
                    });
                host.Dispatcher.Post(() => mode.SelectedIndex = 0);
                host.ProcessPendingWork();
                host.Dispatcher.ThrowUnhandledExceptions();
                Assert.True(address.Visible && address.Width > 0 && address.Height > 0);
            }
            await services.ShutdownAsync();
        }
        finally
        {
            AppTypography.SetScale(100); AppearancePresentation.Current = new();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(19, false, 19, false)]
    [InlineData(20, false, 20, false)]
    [InlineData(21, false, 21, false)]
    [InlineData(53, false, 53, false)]
    [InlineData(19, true, 19, false)]
    [InlineData(20, true, 20, false)]
    [InlineData(21, true, 21, false)]
    [InlineData(53, true, 53, false)]
    [Trait("Fixture", "Stage3H")]
    public async Task OpeningPlaylistKeepsTheFullFlatPreviewInBothModes(int count, bool metadataOnly, int visible, bool partial)
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3h-baseline-").FullName;
        try
        {
            using var services = await CreateServicesAsync(directory);
            services.Settings.Current.AllowMetadataOnlyAnalysis = metadataOnly;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var source = $"https://example.test/playlist/stage-3h/{count}";
            var arguments = YtDlpMetadataService.BuildPlaylistArguments(source, null, metadataOnly: metadataOnly);
            Assert.Contains("--flat-playlist", arguments);
            Assert.DoesNotContain("--no-flat-playlist", arguments);
            Assert.DoesNotContain("--playlist-items", arguments);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var playlist = await services.Metadata.AnalyzeLocalPlaylistAsync(source, deadline.Token);
            output.WriteLine($"{count} entries / metadata-only {metadataOnly}: flat preview {clock.ElapsedMilliseconds} ms; full analyses at opening 0");
            Assert.Equal(visible, playlist.EntryCount);
            Assert.Equal(partial, playlist.IsPartial);
            Assert.Equal(visible, playlist.Entries[^1].PlaylistIndex);
            await services.ShutdownAsync();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3H")]
    public async Task SelectedLatePositionsCheckThroughTheProcessAndSurviveQueueReopen()
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3h-playlist-").FullName;
        try
        {
            using (var services = await CreateServicesAsync(directory))
            {
                services.Settings.Current.AllowMetadataOnlyAnalysis = true;
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var playlist = await services.Metadata.AnalyzeLocalPlaylistAsync("https://example.test/playlist/stage-3h/53", deadline.Token);
                var selection = new PlaylistSelection(playlist, requireChecks: true, isSearch: false);
                selection.Clear();
                foreach (var ordinal in new[] { 52, 20, 46 }) selection.Set(ordinal, true);
                Assert.Empty(selection.CreateQueueItems(QualityPreset.Find("best")));
                var calls = new System.Collections.Concurrent.ConcurrentQueue<int>();
                Task<PlaylistFormatCheck> Inspect(PlaylistEntry row, CancellationToken token)
                {
                    calls.Enqueue(row.PlaylistIndex);
                    return services.Metadata.CheckPlaylistEntryAsync(row, token);
                }
                Assert.Empty(calls);
                await selection.CheckEntriesAsync(selection.SelectedOrdinals, Inspect, null, deadline.Token);
                Assert.Equal(new[] { 21, 47, 53 }, calls.Order());
                Assert.Equal(PlaylistCheckState.Ready, selection.CheckAt(20).State);
                var details = Assert.IsType<PlaylistMetadataDetails>(selection.CheckAt(46).Details);
                Assert.Equal("p047", details.Id);
                Assert.Equal(PlaylistCheckState.MetadataOnly, selection.CheckAt(46).State);
                Assert.Equal(PlaylistCheckState.Ready, selection.CheckAt(52).State);
                await selection.CheckEntriesAsync([46], Inspect, null, deadline.Token);
                Assert.Equal(47, calls.Last());
                Assert.Equal(PlaylistCheckState.MetadataOnly, selection.CheckAt(46).State);
                var ordinary = new PlaylistSelection(playlist, requireChecks: false, isSearch: false);
                ordinary.Clear(); ordinary.Set(46, true);
                services.Settings.Current.AllowMetadataOnlyAnalysis = false;
                Assert.Single(ordinary.CreateQueueItems(QualityPreset.Find("best")));
                await ordinary.CheckEntriesAsync([46], Inspect, null, deadline.Token);
                Assert.Equal(PlaylistCheckState.Failed, ordinary.CheckAt(46).State);
                Assert.True(ordinary.CheckAt(46).KnownNoFormats);
                Assert.Empty(ordinary.CreateQueueItems(QualityPreset.Find("best")));
                Assert.Equal(5, calls.Count);
                Assert.Equal(2, services.Queue.AddRangeSkippingDuplicates(selection.CreateQueueItems(QualityPreset.Find("best"))).Added);
                await services.Queue.SaveAsync(deadline.Token);
                await services.ShutdownAsync();
            }
            var logger = new NullAppLogger();
            var reopened = new DownloadQueueService(new QueuePersistenceService(AppPaths.Create(directory), logger), logger);
            await reopened.LoadAsync();
            Assert.Equal(new[] { "p021", "p053" }, reopened.Snapshot().Select(row => row.VideoId));
            Assert.Equal(new int?[] { 21, 53 }, reopened.Snapshot().Select(row => row.PlaylistIndex));
            Assert.DoesNotContain("unknown_future_field", File.ReadAllText(AppPaths.Create(directory).QueueFile));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3H")]
    public async Task DownloadShellsOnlyQueueAnExplicitSearchSelection(bool dashboard)
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3h-search-ui-").FullName;
        try
        {
            using var services = await CreateServicesAsync(directory);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                var view = new DownloadsView(services);
                Ui(() =>
                {
                    host.Show(view, 1450, 960);
                    if (dashboard) { AppTypography.SetDashboardPresentation(view, true); view.SetDashboard(true); }
                });
                var mode = Find<ComboBox>(view, "DownloadInputMode");
                var input = Find<TextBox>(view, "DownloadUrlInput");
                var search = Find<Button>(view, dashboard ? "DashboardQuickQueue" : "AnalyzeButton");
                Ui(() => input.Text = "Stage 3H new");
                Assert.False(dashboard ? Find<Button>(view, "AnalyzeButton").Enabled : search.Enabled);
                Assert.Empty(services.Queue.Snapshot());
                Ui(() =>
                {
                    mode.SelectedIndex = 1;
                    input.Text = "Stage 3H slow";
                    search.PerformClick();
                    input.Text = "Stage 3H new";
                    search.PerformClick();
                });
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    host.ProcessPendingWork();
                    host.Dispatcher.ThrowUnhandledExceptions();
                    return FindOrNull<Label>(view, "PlaylistEntryTitle1") is { Visible: true, Text: "Search result 4" };
                }, TimeSpan.FromSeconds(10)));
                Assert.Empty(services.Queue.Snapshot());
                Assert.Empty(services.History.Snapshot());
                var add = Find<Button>(view, "PlaylistAddSelectedButton");
                Assert.False(add.Enabled);
                Ui(() =>
                {
                    Find<CheckBox>(view, "PlaylistEntryToggle2").Checked = true;
                    Find<CheckBox>(view, "PlaylistEntryToggle1").Checked = true;
                    add.PerformClick(); add.PerformClick();
                });
                Assert.Equal(new[] { "mtd3h000004", "mtd3h000005" }, services.Queue.Snapshot().Select(job => job.ExpectedYoutubeMediaId));
                Assert.Empty(services.History.Snapshot());

                void Ui(Action action)
                { host.Dispatcher.Post(action); host.ProcessPendingWork(); host.Dispatcher.ThrowUnhandledExceptions(); }
            }
            await services.Queue.SaveAsync();
            await services.ShutdownAsync();
            var logger = new NullAppLogger();
            var reopened = new DownloadQueueService(new QueuePersistenceService(AppPaths.Create(directory), logger), logger);
            await reopened.LoadAsync();
            Assert.Equal(new[] { "mtd3h000004", "mtd3h000005" }, reopened.Snapshot().Select(job => job.ExpectedYoutubeMediaId));
            Assert.DoesNotContain("Stage 3H", File.ReadAllText(AppPaths.Create(directory).QueueFile));
        }
        finally
        {
            AppearancePresentation.Current = new();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    [Trait("Fixture", "Stage3H")]
    public async Task PlaylistPreviewChecksSelectionAcrossPagesWithoutRebuildingTheVisibleRows()
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3h-playlist-ui-").FullName;
        try
        {
            using var services = await CreateServicesAsync(directory);
            services.Settings.Current.AllowMetadataOnlyAnalysis = true;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var playlist = await services.Metadata.AnalyzeLocalPlaylistAsync("https://example.test/playlist/stage-3h/53", deadline.Token);
            var inspected = new System.Collections.Concurrent.ConcurrentQueue<int>();
            using (var host = ModernFormsTestHost.Create())
            {
                var preview = new PlaylistPreviewControl(services.Localization, inspect: (row, token) =>
                {
                    inspected.Enqueue(row.PlaylistIndex);
                    return services.Metadata.CheckPlaylistEntryAsync(row, token);
                });
                Assert.Empty(inspected);
                Ui(() =>
                {
                    host.Show(preview, 1100, 620);
                    preview.ShowPlaylist(playlist, "best", requireChecks: true);
                    Find<Button>(preview, "PlaylistClearSelectionButton").PerformClick();
                    Find<CheckBox>(preview, "PlaylistEntryToggle21").Checked = true;
                    Find<Button>(preview, "PlaylistNextPageButton").PerformClick();
                    Find<CheckBox>(preview, "PlaylistEntryToggle47").Checked = true;
                    Find<CheckBox>(preview, "PlaylistEntryToggle53").Checked = true;
                });
                Assert.Empty(inspected);
                var entryList = Find<FlowLayoutPanel>(preview, "PlaylistEntriesList");
                var viewRow = Find<CheckBox>(preview, "PlaylistEntryToggle47");
                Ui(() =>
                {
                    entryList.VerticalScrollProperties.Value = 100;
                    Find<Button>(preview, "PlaylistCheckSelected").PerformClick();
                });
                var scroll = entryList.VerticalScrollProperties.Value;
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    host.ProcessPendingWork();
                    host.Dispatcher.ThrowUnhandledExceptions();
                    return Find<Button>(preview, "PlaylistEntryInfo47").Visible &&
                        Find<Button>(preview, "PlaylistAddSelectedButton").Enabled;
                }, TimeSpan.FromSeconds(10)));
                Assert.Same(viewRow, Find<CheckBox>(preview, "PlaylistEntryToggle47"));
                Assert.Equal(scroll, entryList.VerticalScrollProperties.Value);
                Assert.Equal(new[] { 21, 47, 53 }, inspected.Order());
                Ui(() =>
                {
                    Find<Button>(preview, "PlaylistPreviousPageButton").PerformClick();
                    Assert.True(Find<CheckBox>(preview, "PlaylistEntryToggle21").Checked);
                    Find<Button>(preview, "PlaylistNextPageButton").PerformClick();
                });
                Assert.Equal(scroll, entryList.VerticalScrollProperties.Value);
                Assert.True(Find<CheckBox>(preview, "PlaylistEntryToggle47").Checked);
                Assert.Equal(PlaylistCheckState.MetadataOnly, preview.Selection!.CheckAt(46).State);
                Assert.Equal(3, inspected.Count);

                void Ui(Action action)
                { host.Dispatcher.Post(action); host.ProcessPendingWork(); host.Dispatcher.ThrowUnhandledExceptions(); }
            }
            await services.ShutdownAsync();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3H")]
    public async Task BatchApprovalPersistsOnlySelectedYoutubeIdentities()
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3h-batch-").FullName;
        try
        {
            using var services = await CreateServicesAsync(directory);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var results = await services.LocalSearch.SearchBatchAsync("? -żółć \"gęś\"\n? Stage 3H new", deadline.Token);
            Assert.Equal(5, results.EntryCount);
            Assert.Empty(await services.Batch.RecentAsync(deadline.Token));
            var selection = new PlaylistSelection(results, requireChecks: false, isSearch: true);
            selection.Set(4, true); selection.Set(1, true);
            var session = await services.Batch.ImportApprovedSearchAsync(selection, QualityPreset.Find("best"), PreferredVideoContainer.Auto, 1, deadline.Token);
            Assert.Equal(new[] { "mtd3h000002", "mtd3h000005" }, session.Entries.Select(row => row.ExpectedYoutubeMediaId));
            Assert.Empty(services.Queue.Snapshot());
            Assert.Empty(services.History.Snapshot());
            await services.Batch.StartAsync(session).WaitAsync(deadline.Token);
            Assert.All(session.Entries, row => Assert.Equal(BatchEntryStatus.Ready, row.Status));
            Assert.Equal(2, await services.Batch.AddReadyAsync(session, token: deadline.Token));
            Assert.Equal(new[] { "mtd3h000002", "mtd3h000005" }, services.Queue.Snapshot().Select(job => job.ExpectedYoutubeMediaId));
            Assert.Empty(services.History.Snapshot());
            await services.ShutdownAsync();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3HOnline")]
    public async Task PublicYoutubeSearchThroughTheApplicationRuntime()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3H_ONLINE_YTDLP") is not { Length: > 0 } executable)
        {
            output.WriteLine("Online qualification requires MTD_STAGE3H_ONLINE_YTDLP.");
            return;
        }
        var directory = Directory.CreateTempSubdirectory("mtd-3h-online-").FullName;
        try
        {
            using var services = await CreateServicesAsync(directory, executable);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var results = await services.LocalSearch.SearchAsync("public domain nature footage", deadline.Token);
            var eligible = results.Entries.Where(row => row.IsAvailable).ToArray();
            output.WriteLine($"YouTube returned {results.EntryCount} rows, {eligible.Length} verified eligible, in {clock.ElapsedMilliseconds} ms.");
            Assert.InRange(results.EntryCount, 1, LocalVodSearch.ResultLimit);
            Assert.NotEmpty(eligible);
            Assert.All(eligible, row => Assert.True(LocalVodSearch.IsYoutubeUrl(row.SourceUrl, row.Id)));
            Assert.Empty(services.Queue.Snapshot());
            Assert.Empty(services.History.Snapshot());
            Assert.Empty(await services.Batch.RecentAsync(deadline.Token));
            await services.ShutdownAsync();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3I")]
    public async Task MeasureFiftyThousandRowsToFirstVisiblePlaylistPage()
    {
        const string source = "https://example.test/playlist/stage-3i";
        var fixture = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = "large", title = "Synthetic playlist", _type = "playlist",
            entries = Enumerable.Range(1, 50_000).Select(i => new { id = "p" + i, title = "Video " + i,
                webpage_url = "https://example.test/video/" + i, playlist_index = i })
        });
        var parseTimes = new double[3];
        var visibleTimes = new double[3];
        for (var trial = 0; trial < 3; trial++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var playlist = PlaylistMetadata.Parse(fixture, source, 50_000);
            parseTimes[trial] = clock.Elapsed.TotalMilliseconds;
            var checkedPositions = new System.Collections.Concurrent.ConcurrentQueue<int>();
            PlaylistSelection selection;
            using (var host = ModernFormsTestHost.Create())
            {
                var preview = new PlaylistPreviewControl(new ModernTubeDownloader.Localization.LocalizationService("en"),
                    inspect: Inspect);
                host.Show(preview, 1100, 650);
                host.ProcessPendingWork();
                clock.Restart();
                host.Dispatcher.Post(() => preview.ShowPlaylist(playlist, "best", requireChecks: true));
                host.ProcessPendingWork();
                host.Dispatcher.ThrowUnhandledExceptions();
                Assert.True(Find<CheckBox>(preview, "PlaylistEntryToggle1").Visible);
                visibleTimes[trial] = clock.Elapsed.TotalMilliseconds;
                Assert.Empty(checkedPositions);
                host.Dispatcher.Post(() => Find<Button>(preview, "PlaylistNextPageButton").PerformClick());
                host.ProcessPendingWork();
                Assert.True(Find<CheckBox>(preview, "PlaylistEntryToggle41").Visible);
                Assert.Empty(checkedPositions);
                selection = preview.Selection!;
            }
            await selection.CheckEntriesAsync([20, 24_999, 49_999], Inspect, null, default).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new[] { 21, 25_000, 50_000 }, checkedPositions.Order());

            Task<PlaylistFormatCheck> Inspect(PlaylistEntry row, CancellationToken _)
            {
                checkedPositions.Enqueue(row.PlaylistIndex);
                return Task.FromResult(new PlaylistFormatCheck(PlaylistCheckState.Ready));
            }
        }
        output.WriteLine($"50,000 rows, 3 trials. JSON parse and model materialization median/range: {Stats(parseTimes)} ms. " +
            $"First visible control page median/range: {Stats(visibleTimes)} ms. Simulated full checks 0 open / 0 page / 3 explicit, per trial.");
        static string Stats(double[] times) => FormattableString.Invariant(
            $"{times.Order().ElementAt(1):F1} [{times.Min():F1}–{times.Max():F1}]");
    }

    private static async Task<AppServices> CreateServicesAsync(string directory, string? ytDlp = null)
    {
        var paths = AppPaths.Create(directory); paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger()); await settings.LoadAsync();
        settings.Current.QueuePaused = true; settings.Current.EnableWebRemote = false; settings.Current.Startup.ShowTrayIcon = false;
        settings.Current.Updates.AutomaticChecks = false; settings.Current.FinalOutputDirectory = Path.Combine(directory, "output"); settings.Current.TemporaryDirectory = Path.Combine(directory, "temp");
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = settings.Current.CustomFfmpegPath = settings.Current.CustomFfprobePath = CoreTests.FakeToolPath();
        if (ytDlp is not null) settings.Current.CustomYtDlpPath = ytDlp;
        var tools = Path.Combine(directory, "fake"); Directory.CreateDirectory(tools);
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "ModernTubeDownloader.FakeTool.*")) File.Copy(file, Path.Combine(tools, Path.GetFileName(file)));
        settings.Current.CustomDenoPath = Path.Combine(tools, "deno.exe"); File.Copy(CoreTests.FakeToolPath(), settings.Current.CustomDenoPath);
        await settings.SaveAsync(); var services = AppServices.Create(paths); await services.Tools.Initialization; return services;
    }
}
