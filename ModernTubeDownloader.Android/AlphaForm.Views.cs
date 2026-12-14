using ModernFormsNext;
using ModernFormsNext.WindowKit.Backend.Android;
using ModernTubeDownloader.Models;
using Size = System.Drawing.Size;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm
{
    private TextBox? diagnosticText;

    private Control Home()
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("●  Local mode", "●  Tryb lokalny"), 11, bold: true, muted: true), 33);
        page.Add(Caption(L("Start a download", "Rozpocznij pobieranie"), 23, bold: true, wrap: true), 48);
        page.Add(Caption(L("Enter a media link to review its download setup.",
            "Wpisz adres materiału, aby otworzyć konfigurację pobierania."), muted: true, wrap: true), 55);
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
            if (!MediaSourceAddress.IsHttpMediaAddress(candidate) || candidate.Any(char.IsControl))
            {
                SetLabel(message, L("Enter an HTTP or HTTPS address without credentials.", "Wpisz adres HTTP lub HTTPS bez danych logowania."));
                return;
            }
            details = true;
            Replace(() => DownloadSetup(new Uri(candidate).Host));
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
        page.Add(Caption(L("Downloads become available in Alpha B, when the on-device runtime is integrated.",
            "Pobieranie będzie dostępne w Alpha B po integracji lokalnego runtime’u."), muted: true, wrap: true), 70);
        return page;
    }

    private Control DownloadSetup(string displayHost)
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("Download setup", "Konfiguracja pobierania"), 22, bold: true, wrap: true), 55);
        page.Add(Caption(L("Source", "Źródło"), bold: true), 30);
        page.Add(Caption(displayHost, 14, muted: true, wrap: true), 58);
        page.Add(Caption(L("On-device analysis and format selection will be available after the Alpha B runtime integration.",
            "Analiza i wybór formatu na telefonie będą dostępne po integracji runtime’u w Alpha B."), wrap: true), 83);
        var back = ActionButton(L("Edit address", "Edytuj adres"), "EditAddress", primary: true);
        back.Click += (_, _) => Navigate(AlphaTab.Home);
        page.Add(back, 50);
        return page;
    }

    private Control DownloadList()
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("Downloads", "Pobrane"), 22, bold: true), 50);
        page.Add(Caption(L("No downloads yet", "Brak pobrań"), 15, bold: true), 42);
        page.Add(Caption(L("The local queue will appear here after the runtime is connected.",
            "Po podłączeniu runtime’u pojawi się tutaj kolejka lokalna."), muted: true, wrap: true), 65);
        page.Add(new CollectionView { ItemsSource = Array.Empty<string>(), AccessibleAutomationId = "LocalDownloadQueue",
            AccessibleName = L("Local download queue", "Lokalna kolejka pobierania") }, 130);
        return page;
    }

    private Control History() => new AlphaHistory(this);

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
        showDiagnostics.Click += (_, _) =>
        {
            diagnostics = true;
            Replace(Diagnostics);
            RefreshDiagnostics();
        };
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
        page.Add(Caption("0.1.0-alpha.1", muted: true), 33);
        page.Add(Caption(L("Local mode · ModernFormsNext 1.12.1", "Tryb lokalny · ModernFormsNext 1.12.1"), wrap: true), 54);
        var close = ActionButton(L("Close", "Zamknij"), "CloseAbout", primary: true);
        close.Click += (_, _) => dialog.Close();
        page.Add(close, 48);
        dialog.Controls.Add(page);
        await dialog.ShowDialog(this);
    }
}
