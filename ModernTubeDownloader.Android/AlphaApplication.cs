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
    internal LocalDownloadQueue Queue { get; private set; } = null!;
    internal event Action? HostChanged;

    public override void OnCreate()
    {
        base.OnCreate();
        AndroidWindowKit.Initialize(new AndroidWindowKitOptions(this));
        State = new AlphaState(this);
        Runtime = new RuntimeSession(this);
#if QUEUE_QUALIFICATION
        Queue = new LocalDownloadQueue(this, Runtime, QueueQualification.Checkpoint, qualification: true);
#else
        Queue = new LocalDownloadQueue(this, Runtime);
#endif
        _ = Queue.OpenAsync();
    }

    internal void HostUpdated() => HostChanged?.Invoke();
}

[Activity(Name = "com.programajster.moderntubedownloader.android.alpha.MainActivity", MainLauncher = true,
    Exported = true, WindowSoftInputMode = global::Android.Views.SoftInput.AdjustResize)]
public sealed class MainActivity : AndroidWindowActivity
{
    private AlphaApplication Owner => (AlphaApplication)Application!;
#if QUEUE_QUALIFICATION
    private static AlphaForm? qualificationForm;
#endif

    protected override void OnStartApplication()
    {
        var form = new AlphaForm(Owner);
        ModernFormsNext.Application.Run(form);
        _ = Owner.Queue.WarmRuntimeAsync();
#if QUEUE_QUALIFICATION
        qualificationForm = form;
        QueueCommand(Intent);
#endif
        global::Android.Util.Log.Info("MTDAlpha", "Application.Run returned on the Android main thread");
    }

    protected override void OnResume()
    {
        base.OnResume();
        Owner.Queue.SetForeground(true);
        AndroidWindowKit.Current.Dispatcher.Post(Owner.HostUpdated);
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        Owner.HostUpdated();
    }
    protected override void OnPause()
    {
        Owner.Queue.SetForeground(false);
        base.OnPause();
    }

#if QUEUE_QUALIFICATION
    protected override void OnNewIntent(global::Android.Content.Intent? intent)
    {
        base.OnNewIntent(intent);
        QueueCommand(intent);
    }

    private static void QueueCommand(global::Android.Content.Intent? intent)
    {
        var command = intent?.GetStringExtra("mtd_queue_qualification");
        if (command is not null)
            AndroidWindowKit.Current.Dispatcher.Post(() => qualificationForm?.RunQualificationCommand(command));
    }
#endif
}
