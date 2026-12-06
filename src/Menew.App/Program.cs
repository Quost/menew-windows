using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Velopack;

namespace Menew;

/// <summary>
/// Our own entry point (DISABLE_XAML_GENERATED_MAIN): Menew runs once. Launching Menew.exe again
/// (Start menu, a shortcut, autostart) hands over to the running copy, which opens the palette.
/// </summary>
public static class Program
{
    private const string InstanceKey = "app.menew.Menew";
    // a running copy that does not take the hand-over in this time is hung: give up instead of hanging too
    private const uint RedirectTimeoutMs = 10_000;

    [STAThread]
    public static int Main(string[] args)
    {
        // first thing: Velopack's install/update/uninstall hooks run here and exit. Downloaded updates are
        // applied by Updater.ApplyPendingAtStart in the running copy, not here (a second launch only hands over)
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("crash", e.ExceptionObject.ToString() ?? "unknown");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        var instance = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (!instance.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            return RedirectTo(instance, activation) ? 0 : 1;
        }
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            var app = new App();
            instance.Activated += (_, _) => context.Post(_ => app.OnRedirected(), null);
        });
        return 0;
    }

    /// <summary>
    /// Hands the activation over to the running copy and waits for it before this process exits. Blocking this
    /// STA thread on the task could deadlock (the redirect needs COM calls dispatched here), so, like Microsoft's
    /// WinUI 3 single-instance sample, the redirect runs on a worker thread and this one waits with
    /// CoWaitForMultipleObjects, which keeps dispatching.
    /// </summary>
    private static bool RedirectTo(AppInstance instance, AppActivationArguments activation)
    {
        var redirect = Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask());
        if (!Native.WaitPumping(((IAsyncResult)redirect).AsyncWaitHandle, RedirectTimeoutMs))
        {
            Log.Write("instance", "the running copy did not take the hand-over in time");
            return false;
        }
        if (redirect.Exception is { } e)
        {
            Log.Error("instance", e);
            return false;
        }
        return true;
    }
}
