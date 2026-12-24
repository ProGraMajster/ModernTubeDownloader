using System.ComponentModel;
using System.Diagnostics;
using ModernFormsNext;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader;

public sealed partial class MainForm
{
    private const string SupportUrl = "https://ko-fi.com/programajsterofficial";
    private bool supportActive;
    internal Action<ProcessStartInfo> StartSupportBrowser { get; set; } = static request => Process.Start(request)?.Dispose();
    internal Func<string, Task> CopySupportUrl { get; set; } = Clipboard.SetTextAsync;
    internal Func<MessageBoxForm, Task<DialogResult>>? PresentSupportDialog { get; set; }

    private async Task OpenSupportAsync()
    {
        if (shutdownStarted || supportActive) return;
        supportActive = true;
        try
        {
            try
            {
                StartSupportBrowser(new ProcessStartInfo(SupportUrl) { UseShellExecute = true });
                return;
            }
            catch (OperationCanceledException) { return; }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223) { return; } // ERROR_CANCELLED
            catch (Exception error) { services.Logger.Error("Could not open the default browser.", error); }

            if (shutdownStarted) return;
            using var prompt = AppMessageBox.Confirmation(text["Support.Action"], text["Support.Failed"] + "\n\n" + SupportUrl,
                text["Support.Copy"], text["Common.Close"], "Support");
            prompt.InputBindings.Add(new KeyBinding(new DelegateCommand(prompt.Close), new KeyGesture(Keys.Escape)));
            if (await ShowSupportDialogAsync(prompt) != DialogResult.Yes || shutdownStarted) return;
            try { await CopySupportUrl(SupportUrl); }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                services.Logger.Error("Could not copy the address.", error);
                if (shutdownStarted) return;
                using var notice = new MessageBoxForm(text["Support.Copy"], text["Error.Generic"] + "\n\n" + SupportUrl);
                await ShowSupportDialogAsync(notice);
            }
        }
        catch (Exception error) { services.Logger.Error("Could not display the address.", error); }
        finally { supportActive = false; }
    }

    private Task<DialogResult> ShowSupportDialogAsync(MessageBoxForm dialog) =>
        PresentSupportDialog?.Invoke(dialog) ?? dialog.ShowDialog(this);
}
