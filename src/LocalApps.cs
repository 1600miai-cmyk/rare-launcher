using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

/// <summary>An app found on this PC.</summary>
sealed class InstalledApp {
    public Version Version;
    public string Folder, Executable, Uninstaller;
}

/// <summary>Installs, opens and removes apps. Windows' own list of installed apps is the only record kept.</summary>
static class LocalApps {
    const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
    static readonly TimeSpan RemovalLimit = TimeSpan.FromMinutes(2);
    static readonly TimeSpan PoliteWait = TimeSpan.FromMilliseconds(200);
    const int PoliteTries = 20;

    public static int WindowsBuild { get { return Environment.OSVersion.Version.Build; } }

    /// <summary>The installed app, or null. An entry Windows cannot give us counts as not installed.</summary>
    public static InstalledApp Find(AppEntry app) {
        try { return Read(app); }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (System.Security.SecurityException) { return null; }
    }

    static InstalledApp Read(AppEntry app) {
        using (var key = OpenEntry(app, false)) {
            if (key == null) return null;
            string uninstaller = ExecutableOf(key.GetValue("UninstallString") as string);
            string folder = ((key.GetValue("InstallLocation") as string) ?? "").Trim('"', ' ').TrimEnd('\\');
            if (folder.Length == 0 && uninstaller != null) folder = Path.GetDirectoryName(uninstaller);
            if (folder.Length == 0) return null;
            string executable = Path.Combine(folder, app.exe);
            if (!File.Exists(executable)) return null;   // leftover entry: the app itself is gone
            Version version;
            if (!Versions.TryParse(key.GetValue("DisplayVersion") as string, out version)) version = new Version(0, 0, 0, 0);
            return new InstalledApp { Version = version, Folder = folder, Executable = executable, Uninstaller = uninstaller };
        }
    }

    public static string ExecutableOf(string command) {
        if (String.IsNullOrWhiteSpace(command)) return null;
        var match = Regex.Match(command, "\\A\\s*(?:\"([^\"]+\\.exe)\"|(.+?\\.exe))(?=\\s|\\z)", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        return match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
    }

    public static bool IsRunning(InstalledApp installed) {
        bool running = false;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(installed.Executable)))
            using (process) running |= SameFile(process, installed.Executable);
        return running;
    }

    public static bool IsOpen(AppEntry app) {
        var installed = Find(app);
        return installed != null && IsRunning(installed);
    }

    /// <summary>Closes the app's window like its own close button does: it can still refuse, or ask to save.</summary>
    public static void AskToClose(AppEntry app) {
        OnEach(app, process => {
            if (process.MainWindowHandle != IntPtr.Zero) process.CloseMainWindow();
            else if (app.background != null) CloseHidden(process.Id);
        });
        for (int i = 0; i < PoliteTries && IsOpen(app); i++) Thread.Sleep(PoliteWait);
    }

    /// <summary>
    /// An app that works near the clock has no window to close and nothing to save: the launcher closes it itself.
    /// True when it did. With a window open, the person closes it first, as for any app.
    /// </summary>
    public static bool StopBackground(AppEntry app) {
        if (app.background == null || !IsOpen(app)) return false;
        bool window = false;
        OnEach(app, process => window |= process.MainWindowHandle != IntPtr.Zero);
        if (window) return false;
        AskToClose(app);
        return !IsOpen(app);
    }

    static void StartBackground(AppEntry app) {
        var installed = Find(app);
        if (installed == null || !File.Exists(installed.Executable)) return;
        using (Process.Start(new ProcessStartInfo(installed.Executable, app.background) { WorkingDirectory = installed.Folder, UseShellExecute = false })) { }
    }

    const uint CloseMessage = 0x0010;   // WM_CLOSE
    delegate bool EachWindow(IntPtr window, IntPtr value);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, IntPtr value);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr first, IntPtr second);

    static void CloseHidden(int id) {
        EnumWindows((window, value) => {
            int owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner == id) PostMessage(window, CloseMessage, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }

    /// <summary>Only when the person asks for it.</summary>
    public static void ForceClose(AppEntry app) { OnEach(app, process => process.Kill()); }

    static void OnEach(AppEntry app, Action<Process> act) {
        var installed = Find(app);
        if (installed == null) return;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(installed.Executable)))
            using (process) {
                try { if (SameFile(process, installed.Executable)) act(process); }
                catch (Win32Exception) { }              // Windows refuses: the app stays open, and the window says so
                catch (InvalidOperationException) { }   // it has just closed
            }
    }

    static bool SameFile(Process process, string path) {
        try { return String.Equals(process.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase); }
        catch (Win32Exception) { return !Ended(process); }  // cannot tell which one: assume it is the app
        catch (InvalidOperationException) { return false; } // it has just closed
    }

    static bool Ended(Process process) {
        try { return process.HasExited; }
        catch (Win32Exception) { return false; }
    }

    // Closing the app for the user could lose their work, so the launcher asks instead.
    static void RequireClosed(AppEntry app) {
        if (IsOpen(app))
            throw new InvalidOperationException("Close " + app.name + " first, then try again.");
    }

    public static void Open(InstalledApp installed) {
        using (Process.Start(new ProcessStartInfo(installed.Executable) { WorkingDirectory = installed.Folder, UseShellExecute = false })) { }
    }

    public static void Install(AppEntry app, Release release, InstallerFile setup) {
        string refusal = app.Refusal(WindowsBuild);
        if (refusal != null) throw new NotSupportedException(refusal);
        bool worked = StopBackground(app);
        RequireClosed(app);
        try { RunSetup(app, release, setup); }
        finally { if (worked) StartBackground(app); }   // it goes on as before, updated or not
    }

    static void RunSetup(AppEntry app, Release release, InstallerFile setup) {
        int code = Run(setup.FilePath, Silent(app) + (app.type == "inno" ? " /SP-" : ""));
        if (code != 0) throw new IOException("The installation did not finish (code " + code + "). Close " + app.name + " if it is open, then try again.");
        var installed = Find(app);
        if (installed == null || installed.Version != release.Version)
            throw new IOException("The installer ended, but " + app.name + " " + Versions.Show(release.Version) + " is not there.");
    }

    public static void Uninstall(AppEntry app) {
        var installed = Find(app);
        if (installed == null) return;
        StopBackground(app);
        RequireClosed(app);
        if (installed.Uninstaller == null || !File.Exists(installed.Uninstaller))
            throw new FileNotFoundException("The uninstaller is missing. Install " + app.name + " again, then remove it.");
        Remove(app, installed, installed.Uninstaller);
    }

    /// <summary>The options that make the app's installer and uninstaller work without a window.</summary>
    public static string Silent(AppEntry app) { return app.type == "inno" ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" : "/S"; }

    /// <summary>Runs an uninstaller and waits until the app is really gone.</summary>
    public static void Remove(AppEntry app, InstalledApp installed, string uninstaller) {
        Run(uninstaller, Silent(app));
        // Uninstallers continue from a temporary copy, so their first process ending proves nothing.
        var clock = Stopwatch.StartNew();
        while (Registered(app) || File.Exists(installed.Executable)) {
            if (clock.Elapsed > RemovalLimit) throw new IOException(app.name + " could not be removed.");
            Thread.Sleep(200);
        }
    }

    static bool Registered(AppEntry app) {
        using (var key = OpenEntry(app, false)) return key != null;
    }

    public static RegistryKey OpenEntry(AppEntry app, bool writable) {
        return Registry.CurrentUser.OpenSubKey(UninstallRoot + app.uninstallKey, writable);
    }

    // No time limit: giving up on a running installer would let a second one start on the same files.
    static int Run(string file, string arguments) {
        var start = new ProcessStartInfo(file, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
        using (var process = Process.Start(start)) {
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    /// <summary>Starts the launcher's own installer, which waits for this process to end and opens the new version.</summary>
    public static void UpdateLauncher(InstallerFile setup) {
        var start = new ProcessStartInfo(setup.FilePath, "/S /RELAUNCH") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
        using (Process.Start(start)) { }
        setup.Keep();
    }

    /// <summary>Starts the launcher's own uninstaller, which waits for this process to end.</summary>
    public static void RemoveLauncher() {
        string folder = Path.GetDirectoryName(typeof(LocalApps).Assembly.Location);
        var start = new ProcessStartInfo(Path.Combine(folder, "Uninstall.exe"), "/S") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
        using (Process.Start(start)) { }
    }
}
