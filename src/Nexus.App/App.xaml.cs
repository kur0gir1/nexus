using Microsoft.UI.Xaml;

namespace Nexus.App;

public partial class App : Application
{
    private const string RestoreEventName = @"Local\NEXUS_SINGLE_INSTANCE_RESTORE_V1";
    private EventWaitHandle? instanceEvent;
    private MainWindow? window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool smoke = Environment.GetCommandLineArgs().Contains("--smoke-test");
        if (!smoke)
        {
            try
            {
                instanceEvent = new EventWaitHandle(false, EventResetMode.AutoReset, RestoreEventName, out bool createdNew);
                if (!createdNew)
                {
                    // Another NEXUS instance is already running (possibly minimized or in tray): wake it up.
                    instanceEvent.Set();
                    instanceEvent.Dispose();
                    Environment.Exit(0);
                    return;
                }
            }
            catch { /* Proceed normally if OS event creation is restricted */ }
        }

        window = new MainWindow(instanceEvent);
        window.Activate();
    }
}
