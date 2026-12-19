using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;

static class Program {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);

    [STAThread]
    static void Main(string[] args) {
        bool first;
        using (var instance = new Mutex(true, "RareLauncher.SingleInstance", out first)) {
            if (args.Contains("--uninstall")) {
                bool mine = first;
                Run(() => new UninstallWindow(Catalog.Local(), () => !(mine = mine || Take(instance)), LocalApps.RemoveLauncher).View);
                return;
            }
            if (!first) {
                ShowRunningLauncher();
                return;
            }
            InstallerFile.CleanOld();
            Run(new GitHub(), Catalog.Local());
        }
    }

    // Once the open launcher is gone, its place is kept: it cannot be opened again while it is being removed.
    static bool Take(Mutex instance) {
        try { return instance.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    internal static void Run(GitHub github, List<AppEntry> apps) { Run(() => new MainWindow(github, apps).View); }

    internal static void Run(Func<Window> open) {
        var application = new Application();
        using (var theme = Assets.Open("Theme.xaml")) application.Resources = (ResourceDictionary)XamlReader.Load(theme);
        application.DispatcherUnhandledException += (sender, e) => {
            e.Handled = true;
            MessageBox.Show(e.Exception.Message, "Rare Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        // The window is built before Run: without this, what it awaits would come back on another thread.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
        application.Run(open());
    }

    static void ShowRunningLauncher() {
        const int restore = 9;
        using (var me = Process.GetCurrentProcess())
            foreach (var other in Process.GetProcessesByName(me.ProcessName))
                using (other) {
                    if (other.Id == me.Id || other.MainWindowHandle == IntPtr.Zero) continue;
                    if (IsIconic(other.MainWindowHandle)) ShowWindow(other.MainWindowHandle, restore);
                    SetForegroundWindow(other.MainWindowHandle);
                }
    }
}
