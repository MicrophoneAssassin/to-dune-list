using System;
using System.Threading;
using Velopack;

namespace ToDuneList;

public static class Program
{
    private const string InstanceName = "ToDuneList.SingleInstance";
    private const string ShowSignalName = "ToDuneList.ShowSignal";

    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: lets the installer/updater hook install, update and uninstall events.
        VelopackApp.Build().Run();

        using var mutex = new Mutex(true, InstanceName, out bool isFirst);
        if (!isFirst)
        {
            // Already running: ask that copy to come forward, then quit.
            try { EventWaitHandle.OpenExisting(ShowSignalName).Set(); } catch { }
            return;
        }

        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow(showSignal);
        app.Run(window);
    }
}
