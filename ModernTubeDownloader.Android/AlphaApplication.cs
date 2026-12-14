using Android.App;
using Android.OS;
using ModernTubeDownloader.Android.Runtime;
using ModernFormsNext.WindowKit.Backend.Android;
using ModernFormsNext.WindowKit.Backend.Android.Windowing;

namespace ModernTubeDownloader.Android;

[Application]
public sealed class AlphaApplication(nint handle, global::Android.Runtime.JniHandleOwnership ownership)
    : global::Android.App.Application(handle, ownership)
{
    internal AlphaState State { get; private set; } = null!;
    internal RuntimeSession Runtime { get; private set; } = null!;
    internal event Action? HostChanged;

    public override void OnCreate()
    {
        base.OnCreate();
        AndroidWindowKit.Initialize(new AndroidWindowKitOptions(this));
        State = new AlphaState(this);
        Runtime = new RuntimeSession(this);
    }

    internal void HostUpdated() => HostChanged?.Invoke();
}

[Activity(Name = "com.programajster.moderntubedownloader.android.alpha.MainActivity", MainLauncher = true,
    Exported = true, WindowSoftInputMode = global::Android.Views.SoftInput.AdjustResize)]
public sealed class MainActivity : AndroidWindowActivity
{
    private AlphaApplication Owner => (AlphaApplication)Application!;

    protected override void OnStartApplication()
    {
        ModernFormsNext.Application.Run(new AlphaForm(Owner));
        _ = Owner.Runtime.InitializeAsync();
        global::Android.Util.Log.Info("MTDAlpha", "Application.Run returned on the Android main thread");
    }

    protected override void OnResume()
    {
        base.OnResume();
        AndroidWindowKit.Current.Dispatcher.Post(Owner.HostUpdated);
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        Owner.HostUpdated();
    }
}
