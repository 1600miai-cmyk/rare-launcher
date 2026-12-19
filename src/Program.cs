using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Markup;

static class Program {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);

    [STAThread]
    static void Main() {
        bool first;
        using (new Mutex(true, "RareLauncher.SingleInstance", out first)) {
            if (!first) {
                ShowRunningLauncher();
                return;
            }
            InstallerFile.CleanOld();
            Run(new GitHub(), Catalog.Local());
        }
    }

    internal static void Run(GitHub github, List<AppEntry> apps) {
        var application = new Application();
        using (var theme = Assets.Open("Theme.xaml")) application.Resources = (ResourceDictionary)XamlReader.Load(theme);
        application.DispatcherUnhandledException += (sender, e) => {
            e.Handled = true;
            MessageBox.Show(e.Exception.Message, "Rare Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        application.Run(new MainWindow(github, apps).View);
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
