using Android.Content;

namespace ModernTubeDownloader.Android;

internal enum AlphaTab { Home, Downloads, History, Settings }

internal sealed class AlphaState(Context context)
{
    private const int Version = 1;
    private readonly ISharedPreferences preferences = context.GetSharedPreferences("alpha-ui", FileCreationMode.Private)!;
    private bool Recognized => preferences.GetInt("version", 0) == Version;

    internal (bool Light, bool Polish, AlphaTab Tab) Load()
    {
        var tab = Recognized ? preferences.GetInt("tab", 0) : 0;
        return (Recognized && preferences.GetBoolean("light", false),
            Recognized ? preferences.GetBoolean("polish", false) : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pl",
            Enum.IsDefined((AlphaTab)tab) ? (AlphaTab)tab : AlphaTab.Home);
    }

    internal void Save(bool light, bool polish, AlphaTab tab)
    {
        using var edit = preferences.Edit()!;
        edit.PutInt("version", Version);
        edit.PutBoolean("light", light);
        edit.PutBoolean("polish", polish);
        edit.PutInt("tab", (int)tab);
        edit.Apply();
    }
}
