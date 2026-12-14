using ModernFormsNext;
using ModernFormsNext.WindowKit.Backend.Android;
using ModernTubeDownloader.Android.Runtime;
using Size = System.Drawing.Size;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm
{
    private TextBox? diagnosticText;

    private Control Home()
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("Local mode", "Tryb lokalny"), 11, bold: true, muted: true), 24);
        page.Add(Caption(L("Start a download", "Rozpocznij pobieranie"), 23, bold: true, wrap: true), 48);
        var name = L("Media URL", "Adres materiału");
        var input = new TextBox
        {
            Text = draft, Placeholder = "https://", MaxLength = 4096,
            AccessibleName = name, AccessibleAutomationId = "MediaUrl"
        };
        WithFont(input, 13);
        StyleEntry(input);
        input.TextChanged += (_, _) => draft = input.Text;
        var paste = ActionButton(L("Paste", "Wklej"), "PasteUrl");
        var next = ActionButton(L("Continue", "Dalej"), "ConfigureDownload", primary: true);
        var message = Caption("", 11, muted: true, wrap: true);
        message.AccessibleAutomationId = "UrlValidation";
        void Open()
        {
            var candidate = draft.Trim();
            if (!RuntimeSession.IsSupportedSource(candidate))
            {
                SetLabel(message, L("Enter an HTTPS address without credentials.", "Wpisz adres HTTPS bez danych logowania."));
                return;
            }
            if (setupAddress != candidate)
            {
                selectedFormat = "";
                embedCaptions = false;
            }
            setupAddress = candidate;
            setupFixture = null;
            HideKeyboard();
            ShowSetup();
        }
        paste.Click += (_, _) =>
        {
            if (AndroidWindowKit.Current.ActivityTracker.CurrentActivity?.GetSystemService(global::Android.Content.Context.ClipboardService)
                is global::Android.Content.ClipboardManager clipboard &&
                clipboard.PrimaryClip?.GetItemAt(0)?.Text is { Length: > 0 } text)
            {
                if (text.Length <= input.MaxLength) { input.Text = text.Trim(); SetLabel(message, ""); }
                else SetLabel(message, L("The copied address is too long.", "Skopiowany adres jest za długi."));
            }
            else SetLabel(message, L("Copy a link before pasting.", "Skopiuj adres przed wklejeniem."));
        };
        input.KeyDown += (_, args) => { if (args.KeyCode == Keys.Enter) { args.Handled = true; Open(); } };
        next.Click += (_, _) => Open();
        page.Add(Caption(name, 12, bold: true), 28);
        page.Add(input, 52);
        page.AddPair(paste, next, 50);
        page.Add(message, 36);
        page.Add(Caption(L("Local runtime", "Runtime lokalny"), 14, bold: true), 28);
        AddRuntimeStatus(page);
        return page;
    }

    private Control History()
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("History", "Historia"), 22, bold: true), 44);
        page.Add(Caption(L("Saved download history will arrive with the local queue.",
            "Zapisana historia pojawi się wraz z kolejką lokalną."), muted: true, wrap: true), 60);
        return page;
    }

    private void ShowDiagnostics()
    {
        collectionDiagnostic = false;
        diagnostics = true;
        Replace(Diagnostics);
        RefreshDiagnostics();
    }

    private Control Settings()
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("Settings", "Ustawienia"), 22, bold: true), 52);
        page.Add(Caption(L("Appearance", "Wygląd"), 14, bold: true), 30);
        var theme = ActionButton(light ? L("Use dark theme", "Włącz ciemny motyw") : L("Use light theme", "Włącz jasny motyw"),
            "ToggleTheme");
        theme.Click += (_, _) => { light = !light; ApplyTheme(); Navigate(AlphaTab.Settings); };
        page.Add(theme, 50);
        var language = ActionButton(L("Language · English", "Język · polski"), "LanguageMenu");
        language.Click += (_, _) => ShowLanguages(language);
        page.Add(language, 50);
        page.Add(Caption(L("Application", "Aplikacja"), 14, bold: true), 37);
        var about = ActionButton(L("About Android Alpha", "O wersji Android Alpha"), "AboutAlpha");
        about.Click += async (_, _) => await ShowAboutAsync();
        page.Add(about, 50);
        var showDiagnostics = ActionButton(L("Diagnostics", "Diagnostyka"), "OpenDiagnostics", primary: true);
        showDiagnostics.Click += (_, _) => ShowDiagnostics();
        page.Add(showDiagnostics, 50);
        return page;
    }

    private PopupWindow? languageMenu;

    private void ShowLanguages(Control anchor)
    {
        languageMenu?.Dispose();
        var popup = new PopupWindow(this) { Size = new Size(200, 120) };
        popup.Style.BackgroundColor = Card;
        languageMenu = popup;
        var english = ActionButton("English", "LanguageEnglish");
        var translated = ActionButton("Polski", "LanguagePolish");
        english.SetBounds(8, 8, 184, 48);
        translated.SetBounds(8, 62, 184, 48);
        popup.Controls.AddRange([english, translated]);
        english.Click += (_, _) => Choose(false);
        translated.Click += (_, _) => Choose(true);
        popup.Show(anchor, 0, anchor.Height);
        void Choose(bool usePolish)
        {
            popup.Hide();
            polish = usePolish;
            Navigate(AlphaTab.Settings);
        }
    }

    private async Task ShowAboutAsync()
    {
        using var dialog = new Form { Text = L("About", "O aplikacji"), Size = new Size(330, 290) };
        var page = new MobileFlow(Card) { Dock = DockStyle.Fill };
        page.SetScale(ReadFontScale());
        page.Add(Caption("ModernTubeDownloader", 16, bold: true), 41);
        page.Add(Caption("0.1.0-alpha.3", muted: true), 33);
        page.Add(Caption(L("Local mode · ModernFormsNext 1.12.1", "Tryb lokalny · ModernFormsNext 1.12.1"), wrap: true), 54);
        var close = ActionButton(L("Close", "Zamknij"), "CloseAbout", primary: true);
        close.Click += (_, _) => dialog.Close();
        page.Add(close, 48);
        dialog.Controls.Add(page);
        await dialog.ShowDialog(this);
    }
}
