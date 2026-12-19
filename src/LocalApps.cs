using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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

    /// <summary>The installed app, or null. An entry Windows cannot give us counts as not installed.</summary>
    public static InstalledApp Find(AppEntry app) {
        try { return Read(app); }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (System.Security.SecurityException) { return null; }
    }

    static InstalledApp Read(AppEntry app) {
        using (var key = Registry.CurrentUser.OpenSubKey(UninstallRoot + app.uninstallKey)) {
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
        var installed = Find(app);
        if (installed != null && IsRunning(installed))
            throw new InvalidOperationException("Close " + app.name + " first, then try again.");
    }

    public static void Open(InstalledApp installed) {
        using (Process.Start(new ProcessStartInfo(installed.Executable) { WorkingDirectory = installed.Folder, UseShellExecute = false })) { }
    }

    public static void Install(AppEntry app, Release release, InstallerFile setup) {
        RequireClosed(app);
        int code = Run(setup.FilePath, app.type == "inno" ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-" : "/S");
        if (code != 0) throw new IOException("The installer stopped (code " + code + ").");
        var installed = Find(app);
        if (installed == null || installed.Version < release.Version)
            throw new IOException("The installer ended, but " + app.name + " " + Versions.Show(release.Version) + " is not there.");
    }

    public static void Uninstall(AppEntry app) {
        var installed = Find(app);
        if (installed == null) return;
        RequireClosed(app);
        if (installed.Uninstaller == null || !File.Exists(installed.Uninstaller))
            throw new FileNotFoundException("The uninstaller is missing. Install " + app.name + " again, then remove it.");
        Run(installed.Uninstaller, app.type == "inno" ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" : "/S");
        // Uninstallers continue from a temporary copy, so their first process ending proves nothing.
        var clock = Stopwatch.StartNew();
        while (Registered(app) || File.Exists(installed.Executable)) {
            if (clock.Elapsed > RemovalLimit) throw new IOException(app.name + " could not be removed.");
            Thread.Sleep(200);
        }
    }

    static bool Registered(AppEntry app) {
        using (var key = Registry.CurrentUser.OpenSubKey(UninstallRoot + app.uninstallKey)) return key != null;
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
}
