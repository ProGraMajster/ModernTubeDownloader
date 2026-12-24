using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Theming;
using Topten.RichTextKit;

namespace ModernTubeDownloader.Views;

internal sealed partial class YtDlpExpertForm
{
    private const string WindowTitle = "yt-dlp Expert CLI";
    private const string TitleFlag = "--console-title";
    private const string DirectionFlag = "--bidi-workaround";
    private readonly CheckBox showActivity = new() { AccessibleAutomationId = "ExpertShowActivity" };
    private readonly ComboBox direction = new() { AccessibleAutomationId = "ExpertDirection" };

    private void InitializePresentation()
    {
        AppUi.BindForeground(showActivity);
        AppUi.BindBackground(showActivity);
        AppUi.Input(direction);
        showActivity.CheckedChanged += (_, _) => UpdateTitle();
        direction.SelectedIndexChanged += (_, _) =>
        {
            var value = direction.SelectedIndex switch
            {
                1 => TextDirection.LTR,
                2 => TextDirection.RTL,
                _ => TextDirection.Auto
            };
            stdout.Direction = stderr.Direction = value;
        };
        services.Localization.LanguageChanged += LanguageChanged;
        LocalizePresentation();
    }

    private void LanguageChanged(object? sender, EventArgs e) => Application.RunOnUIThread(() =>
    {
        if (closed) return;
        LocalizePresentation();
        Filter();
        UpdateTitle();
    });

    private void LocalizePresentation()
    {
        showActivity.Text = T("Expert.ShowActivity");
        showActivity.AccessibleName = showActivity.Text;
        direction.AccessibleName = T("Expert.Direction");
        optionHelp.SetToolTip(showActivity, PresentationHelp(TitleFlag)!);
        optionHelp.SetToolTip(direction, PresentationHelp(DirectionFlag)!);
        var selected = Math.Max(0, direction.SelectedIndex);
        direction.Items.Clear();
        direction.Items.Add(T("Expert.DirectionAuto"));
        direction.Items.Add("LTR →");
        direction.Items.Add("RTL ←");
        direction.SelectedIndex = selected;
    }

    private void AddPresentationOptions(string term)
    {
        if (term.Length == 0) return;
        var polish = services.Localization.GetResources("pl");
        foreach (var (flag, key) in new[] { (TitleFlag, "Expert.ShowActivity"), (DirectionFlag, "Expert.Direction") })
            if ((flag.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                T(key).Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                polish[key].Contains(term, StringComparison.OrdinalIgnoreCase)) &&
                YtDlpOptionCatalog.ReviewedLegacy.FindExact(flag) is { } definition)
                catalog.Items.Add(new CatalogItem(definition, T(key)));
    }

    private string? PresentationHelp(string? flag) => flag switch
    {
        TitleFlag => TitleFlag + "\n" + T("Expert.ActivityHelp"),
        DirectionFlag => DirectionFlag + "\n" + T("Expert.DirectionHelp"),
        _ => null
    };

    private void UpdateTitle()
    {
        Text = !closed && showActivity.Checked && active is { IsCancellationRequested: false }
            ? WindowTitle + " · " + T("Expert.Running")
            : WindowTitle;
    }

    private void StopPresentation()
    {
        if (closed) return;
        closed = true;
        services.Localization.LanguageChanged -= LanguageChanged;
        active?.Cancel();
        pages?.InvalidateVersion();
        UpdateTitle();
    }
}
