using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Views;

internal sealed partial class YtDlpExpertForm
{
    private readonly Button readClients = new() { AccessibleAutomationId = "ExpertReadClients" };
    private readonly ComboBox clientRows = new() { AccessibleAutomationId = "ExpertClients" };
    private readonly Button useClient = new() { AccessibleAutomationId = "ExpertUseClient" };
    private readonly Button clearClient = new() { AccessibleAutomationId = "ExpertClearClient" };
    private YtDlpClientCatalog? clients;
    private int runtimeRevision;
    private bool listing;
    private bool reviewedListing;

    private void InitializeClients()
    {
        AppUi.Input(clientRows);
        clientRows.AccessibleName = T("Expert.ClientHint");
        LabelButton(readClients, "Expert.ClientRead");
        LabelButton(useClient, "Expert.ClientUse");
        LabelButton(clearClient, "Expert.ClientClear");
        foreach (var button in new[] { readClients, useClient, clearClient })
            button.AccessibleName = button.Text + " · " + T("Expert.ClientHint");
        optionHelp.SetToolTip(readClients, YtDlpClientCatalog.Listing);
        readClients.Click += async (_, _) => await RunAsync(listOnly: true);
        clientRows.SelectedIndexChanged += (_, _) =>
        {
            var selected = clientRows.SelectedItem as YtDlpClientProfile;
            clientRows.AccessibleName = T("Expert.ClientHint") + (selected is null ? "" : " · " + selected);
            optionHelp.SetToolTip(clientRows, selected?.ToString() ?? T("Expert.ClientHint"));
            Review();
        };
        useClient.Click += (_, _) =>
        {
            if (clientRows.SelectedItem is YtDlpClientProfile selected) UpdateClient(selected.Value);
        };
        clearClient.Click += (_, _) => UpdateClient(null);
    }

    private void SetClients(YtDlpClientCatalog? catalog)
    {
        clients = catalog;
        clientRows.Items.Clear();
        if (catalog is not null)
            foreach (var row in catalog.Rows) clientRows.Items.Add(row);
        clientRows.SelectedIndex = -1;
    }

    private void UpdateClient(string? value)
    {
        if (active is not null || reviewing) return;
        try
        {
            command.Text = EditClient(command.Text, value);
            clientRows.SelectedIndex = -1;
            command.Select();
        }
        catch (ArgumentException) { facts.Text = T("Expert.Invalid"); }
    }

    // Only touch the option and its argument. Preserve URL quoting, whitespace and other editor text.
    internal static string EditClient(string text, string? value)
    {
        const string option = YtDlpClientCatalog.Option;
        var replacement = value is null ? "" : $"{option} {value}";
        if (text == "--help" && value is not null) return replacement;
        var spans = new List<Range>();
        var tokens = CommandLineArgumentTokenizer.Tokenize(text, spans);
        for (var index = 0; index < tokens.Count && tokens[index] != "--"; index++)
        {
            var token = tokens[index];
            if (token != option && !token.StartsWith(option + "=", StringComparison.Ordinal)) continue;
            var start = spans[index].Start.Value;
            if (token == option && index + 1 < tokens.Count && !tokens[index + 1].StartsWith('-') &&
                !Models.MediaSourceAddress.IsHttpMediaAddress(tokens[index + 1])) index++;
            var end = spans[index].End.Value;
            if (replacement.Length == 0 && end < text.Length && text[end] == ' ') end++;
            return text[..start] + replacement + text[end..];
        }
        return value is null ? text : replacement + (text.Length == 0 ? "" : " " + text);
    }
}
