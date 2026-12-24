using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Topten.RichTextKit;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory, Trait("Fixture", "Stage3W")]
    [InlineData(new byte[] { 1, 1, 0, 1, 1 }, new int[] { 1, 0, 2, 4, 3 })]
    [InlineData(new byte[] { 0, 0, 1, 0, 0 }, new int[] { 0, 1, 2, 3, 4 })]
    [InlineData(new byte[] { 2, 1, 2, 0, 2, 1, 2 }, new int[] { 2, 1, 0, 3, 6, 5, 4 })]
    [InlineData(new byte[] { 0, 1, 2, 2, 1, 0 }, new int[] { 0, 4, 2, 3, 1, 5 })]
    public void WholeRunPlacement(byte[] levels, int[] expected) =>
        Assert.Equal(expected, ExpertConsoleLayout.VisualOrder(levels));

    // One unwrapped paragraph. Left-to-right visual positions give the logical indices
    // observed independently with ICU 76 and FriBidi, including the extractor's suffix.
    [Theory, Trait("Fixture", "Stage3W")]
    [InlineData("MTD 12 | שלום 34 | OK (1)", "0,1,2,3,4,5,6,7,8,14,15,13,12,11,10,9,16,17,18,19,20,21,22,23,24",
        "19,20,21,22,23,24,18,17,16,14,15,13,12,11,10,9,8,7,6,0,1,2,3,4,5")]
    [InlineData("مرحبا MTD 42 test (1)", "4,3,2,1,0,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20",
        "6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,5,4,3,2,1,0")]
    [InlineData("אבג (MTD-15) 2026 (1)", "2,1,0,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20",
        "13,14,15,16,17,18,19,20,12,11,5,6,7,8,9,10,4,3,2,1,0")]
    [InlineData("Zażółć 123 | שלום | ٤٥٦ | عالم (1)", "0,1,2,3,4,5,6,7,8,9,10,11,12,33,32,31,30,29,28,27,26,25,24,23,20,21,22,19,18,17,16,15,14,13",
        "33,32,31,30,29,28,27,26,25,24,23,20,21,22,19,18,17,16,15,14,13,12,11,10,0,1,2,3,4,5,6,7,8,9")]
    public async Task RenderedConsoleOrder(string line, string ltr, string rtl)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app);
            var modal = host.Show(form, 1240, 850);
            var root = Root(form);
            var direction = Find<ComboBox>(root, "ExpertDirection");
            var output = Find<ExpertConsoleBox>(root, "ExpertStdout");
            var error = Find<ExpertConsoleBox>(root, "ExpertStderr");
            Ui(host, () => output.Text = error.Text = line);
            foreach (var (index, expected) in new[] { (1, ltr), (2, rtl), (0, char.IsLetter(line[0]) && line[0] > 127 ? rtl : ltr) })
            {
                Ui(host, () => direction.SelectedIndex = index);
                using var capture = modal.CaptureRenderedSnapshot();
                foreach (var pane in new[] { output, error })
                {
                    Assert.Equal(line, pane.Text);
                    var block = ExpertConsoleBox.ConsoleRenderer.Block(pane);
                    Assert.Single(block.Lines);
                    var order = block.FontRuns.SelectMany(run => Enumerable.Range(run.Start, run.Length)
                        .Select(i => (Index: i, X: (run.GetXCoordOfCodePointIndex(i) + run.GetXCoordOfCodePointIndex(i + 1)) / 2)))
                        .OrderBy(item => item.X).Select(item => item.Index);
                    Assert.Equal(expected, string.Join(',', order));
                    var clusters = block.FontRuns.SelectMany(run => run.Clusters.ToArray()
                        .Select((cluster, i) => (cluster, run.GlyphPositions[i].X)))
                        .OrderBy(item => item.X).Select(item => item.cluster).Distinct();
                    Assert.Equal(expected, string.Join(',', clusters));
                    foreach (var run in block.FontRuns)
                        for (int i = run.Start; i < run.End; i++)
                        {
                            var x = (run.GetXCoordOfCodePointIndex(i) + run.GetXCoordOfCodePointIndex(i + 1)) / 2;
                            Assert.Equal(i, block.HitTestLine(0, x).OverCodePointIndex);
                        }
                    Assert.All(block.FontRuns, run => Assert.DoesNotContain((ushort)0, run.Glyphs.ToArray()));
                }
            }
        }
        finally { await app.ShutdownAsync(); }
    }

    [Fact, Trait("Fixture", "Stage3W")]
    public void ShapedMarksAndSupplementaryScalarsRemainInTheLogicalDocument()
    {
        const string prefix = "A 👩‍💻 מֶלֶךְ مَرْحَبًا";
        const string second = "MTD 12 | שלום 34 | OK (1)";
        var text = prefix + "\n" + second;
        using var host = ModernFormsTestHost.Create();
        using var form = new Form();
        using var pane = new ExpertConsoleBox { MultiLine = true, ReadOnly = true, Dock = DockStyle.Fill, Text = text };
        form.Controls.Add(pane);
        var modal = host.Show(form, 920, 420);
        foreach (var direction in new[] { TextDirection.LTR, TextDirection.RTL, TextDirection.Auto })
        {
            Ui(host, () => pane.Direction = direction);
            using var capture = modal.CaptureRenderedSnapshot();
            var block = ExpertConsoleBox.ConsoleRenderer.Block(pane);
            Assert.Equal(2, block.Lines.Count);
            Assert.Equal(text, pane.Text);
            var first = block.Lines[0];
            var indices = first.Runs.SelectMany(run => run.Clusters.ToArray()).ToArray();
            Assert.Equal(prefix.EnumerateRunes().Count() + 1, block.Lines[1].Start);
            Assert.Contains(first.Runs, run => run.Direction == TextDirection.RTL);
            Assert.Contains(2, indices);
            // A line-feed has a layout position and no printable glyph.
            Assert.Equal(10, Assert.Single(first.Runs[^1].CodePoints.ToArray()));
            Assert.All(first.Runs.Take(first.Runs.Count - 1), run => Assert.DoesNotContain((ushort)0, run.Glyphs.ToArray()));
            var glyphs = first.Runs.SelectMany(r => r.Glyphs.ToArray()).ToArray();
            Assert.True(glyphs.Length > indices.Distinct().Count(), "Combining glyphs should share clusters.");
            var hebrew = block.Lines[1].Runs.First(r => r.Direction == TextDirection.RTL && r.Start <= first.End + 9 && r.End > first.End + 9);
            var digits = block.Lines[1].Runs.Single(r => r.Start <= first.End + 14 && r.End > first.End + 14);
            Assert.True(digits.XCoord < hebrew.XCoord);
        }
    }

    [Fact, Trait("Fixture", "Stage3W")]
    public void ConsoleShowsControlCharactersWithoutChangingNaturalText()
    {
        const string natural = "مَرْحَبًا שלום 12 👩‍💻\r\n";
        Assert.Equal(natural, ExpertConsoleBox.VisibleText(natural));
        Assert.Equal(@"a\u202Eb\u001B]0;title\u0007\u2067c\u2069",
            ExpertConsoleBox.VisibleText("a\u202eb\u001b]0;title\u0007\u2067c\u2069"));
    }

    [Theory, Trait("Fixture", "Stage3W")]
    [InlineData(false, 100)]
    [InlineData(false, 150)]
    [InlineData(true, 100)]
    [InlineData(true, 150)]
    public async Task PresentationOptionsAndSearch(bool modern, int scale)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(modern ? AppThemeMode.Dark : AppThemeMode.Light);
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        var previous = AppTypography.TextScale;
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            AppTypography.SetScale(scale);
            using var form = new YtDlpExpertForm(app);
            var modal = host.ShowDialog(form, shell, new TestViewport(980, 820));
            var root = Root(form);
            var title = Find<CheckBox>(root, "ExpertShowActivity");
            var direction = Find<ComboBox>(root, "ExpertDirection");
            var output = Find<ExpertConsoleBox>(root, "ExpertStdout");
            var error = Find<ExpertConsoleBox>(root, "ExpertStderr");
            var search = Find<TextBox>(root, "ExpertOptionSearch");
            var input = Find<TextBox>(root, "ExpertArguments");
            var preview = Find<TextBox>(root, "ExpertPreview");
            var find = Find<TextBox>(root, "ExpertConsoleSearch");
            const string line = "مَرْحَبًا MTD 42 שלום 👩‍💻";
            Ui(host, () => { output.Text = line; error.Text = "אבג 2026"; });
            var initial = preview.Text;
            foreach (var language in app.Localization.AvailableLanguages)
            {
                Ui(host, () => app.Localization.SetLanguage(language));
                var resources = app.Localization.GetResources(language);
                foreach (var key in new[] { "Expert.Direction", "Expert.ShowActivity", "Expert.ActivityHelp", "Expert.DirectionHelp", "Expert.DirectionAuto" })
                    Assert.False(string.IsNullOrWhiteSpace(resources[key]));
                foreach (var (flag, label, target) in new (string, string, Control)[]
                    { ("--console-title", resources["Expert.ShowActivity"], title), ("--bidi-workaround", resources["Expert.Direction"], direction) })
                {
                    Assert.Equal(label, target.AccessibleName);
                    var polish = app.Localization.GetResources("pl")[flag == "--console-title" ? "Expert.ShowActivity" : "Expert.Direction"];
                    foreach (var term in new[] { flag, label, polish }.Distinct())
                    {
                        Ui(host, () => search.Text = term);
                        Assert.Contains(flag, Assert.Single(Find<ComboBox>(root, "ExpertCatalog").Items.Cast<object>()).ToString());
                        Assert.True(modal.Input.Focus(search));
                        modal.Input.PressKey(Keys.Enter);
                        Assert.Same(target, modal.FocusedControl);
                        Assert.Equal("--help", input.Text);
                        Assert.Equal(initial, preview.Text);
                    }
                }
                if (language is not ("en" or "pl" or "de-DE" or "ja-JP")) continue;
                foreach (var width in new[] { 980, 690 })
                {
                    modal.Resize(width, 740);
                    host.ProcessPendingWork();
                    Assert.True(title.Right < direction.Left && direction.Right < Find<Button>(root, "ExpertConsoleLayout").Left);
                    Assert.True(output.Height > 0 && error.Height > 0);
                    Assert.True(modal.Input.Focus(title));
                    modal.Input.PressKey(Keys.Space);
                    Assert.True(title.Checked);
                    modal.Input.PressKey(Keys.Tab);
                    Assert.Same(direction, modal.FocusedControl);
                    Ui(host, () => direction.SelectedIndex = 2);
                    foreach (var term in new[] { "مَرْحَبًا", "שלום", "2026", "👩‍💻" })
                    {
                        Ui(host, () => find.Text = term);
                        Click(host, root, "ExpertFind");
                        var pane = term == "2026" ? error : output;
                        Assert.Equal(term, pane.Text[pane.SelectionStart..pane.SelectionEnd]);
                    }
                    Ui(host, () => direction.SelectedIndex = 0);
                    Assert.Equal(line, output.Text);
                    Assert.Equal("אבג 2026", error.Text);
                    Assert.Equal(initial, preview.Text);
                    Assert.Equal("yt-dlp Expert CLI", form.Text);
                    Ui(host, () => title.Checked = false);
                }
            }
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
        }
        finally
        {
            AppTypography.SetScale(previous);
            await app.ShutdownAsync();
        }
    }
}
