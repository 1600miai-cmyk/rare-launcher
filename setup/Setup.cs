using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Markup;

/// <summary>
/// The window people see when they install or remove a Rare app. The real work is done by the app's own
/// NSIS or Inno Setup installer, carried inside as engine.exe. Built without it, this program removes the app.
/// With a silent option nothing is shown: every option goes to the engine, and its exit code comes back.
/// </summary>
static class Setup {
    const int Unexpected = 1;

    [STAThread]
    static int Main(string[] args) {
        var product = Product.Load();
        bool removes = Assets.Open("engine.exe") == null;
        if (removes && !Remover.IsAside) {
            try { return Remover.RunAside(Options()); }
            catch (Exception) { return Unexpected; }
        }
        if (args.Any(a => Regex.IsMatch(a, @"\A/(S|SILENT|VERYSILENT)\z", RegexOptions.IgnoreCase))) {
            try {
                if (!removes) return Engine.Run(product, Options());
                Remover.Run(product);
                return 0;
            } catch (Exception) { return Unexpected; }   // nobody is looking: the caller reads the code
        }
        var application = new Application();
        using (var theme = Assets.Open("Theme.xaml")) application.Resources = (ResourceDictionary)XamlReader.Load(theme);
        application.Run(removes ? new RemoveWindow(product).View : new SetupWindow(product).View);
        return 0;
    }

    // Exactly as received: putting the options together again could change their quotes.
    static string Options() { return Regex.Replace(Environment.CommandLine, "\\A\\s*(\"[^\"]*\"|\\S+)\\s*", ""); }
}

/// <summary>What is being installed. Written in setup.json by tools\installer.ps1.</summary>
sealed class Product {
    public string version { get; set; }
    public AppEntry app { get; set; }

    public static Product Load() { return new JavaScriptSerializer().Deserialize<Product>(Assets.Text("setup.json")); }

    public string Name { get { return app.name; } }

    public Version Offered() {
        Version number;
        return Versions.TryParse(version, out number) ? number : new Version(0, 0, 0, 0);
    }

    /// <summary>The version on this PC, or null.</summary>
    public Version Installed() {
        var installed = LocalApps.Find(app);
        return installed == null ? null : installed.Version;
    }

    /// <summary>Open for the person: an app left near the clock is closed on the way.</summary>
    public bool IsOpen() {
        LocalApps.StopBackground(app);
        return LocalApps.IsOpen(app);
    }

    public void Start() { LocalApps.Open(LocalApps.Find(app)); }
}

static class Engine {
    /// <summary>The engine reads the path of the file people started here: its own is temporary.</summary>
    const string SourceVariable = "RARE_SETUP";

    /// <summary>Two installers never work on the same files: the second one waits for its turn.</summary>
    public static int Run(Product product, string options) {
        using (var turn = new Mutex(false, "RareSetup." + product.app.id)) {
            try { turn.WaitOne(); }
            catch (AbandonedMutexException) { }   // the other one was stopped: it is our turn all the same
            try {
                int code = Unpack(options);
                if (code == 0) Remover.Register(product);
                return code;
            } finally { turn.ReleaseMutex(); }
        }
    }

    // Unpacks the engine in a new private folder, runs it to the end and cleans up.
    static int Unpack(string options) {
        string folder = Path.Combine(Path.GetTempPath(), "RareSetup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            string file = Path.Combine(folder, "engine.exe");
            using (var source = Assets.Open("engine.exe"))
            using (var target = new FileStream(file, FileMode.CreateNew)) source.CopyTo(target);
            var start = new ProcessStartInfo(file, options) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            start.EnvironmentVariables[SourceVariable] = typeof(Engine).Assembly.Location;
            using (var process = Process.Start(start)) {
                process.WaitForExit();
                return process.ExitCode;
            }
        } finally { Delete(folder); }
    }

    static void Delete(string folder) {
        try { Directory.Delete(folder, true); }
        catch (IOException) { }                    // an antivirus may still be reading it: Windows cleans its temporary folder later
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Puts this design in front of the app's own uninstaller, which still does the work.</summary>
static class Remover {
    const string FileName = "RareUninstall.exe", AsideName = "RareUninstall-", Original = "RareOriginalUninstaller";

    /// <summary>Windows' settings and the launcher then start our window. If it fails, the original one stays.</summary>
    public static void Register(Product product) {
        var installed = LocalApps.Find(product.app);
        using (var program = Assets.Open("remove.exe")) {
            if (program == null || installed == null || installed.Uninstaller == null) return;
            string file = Path.Combine(installed.Folder, FileName);
            try {
                using (var target = new FileStream(file, FileMode.Create)) program.CopyTo(target);
                using (var key = LocalApps.OpenEntry(product.app, true)) {
                    if (!SameName(installed.Uninstaller, FileName)) key.SetValue(Original, installed.Uninstaller);
                    key.SetValue("UninstallString", "\"" + file + "\"");
                    key.SetValue("QuietUninstallString", "\"" + file + "\" /S");
                }
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static bool SameName(string path, string name) {
        return String.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase);
    }

    public static void Run(Product product) {
        var installed = LocalApps.Find(product.app);
        if (installed == null) throw new FileNotFoundException(product.Name + " is not installed.");
        string original;
        using (var key = LocalApps.OpenEntry(product.app, false)) original = key.GetValue(Original) as string;
        if (original == null || !File.Exists(original))
            throw new FileNotFoundException("The uninstaller is missing. Install " + product.Name + " again, then remove it.");
        string program = Path.Combine(installed.Folder, FileName), moved = MoveOut(program);
        try { LocalApps.Remove(product.app, installed, original); }
        catch (Exception) {
            if (moved != null && Directory.Exists(installed.Folder)) File.Move(moved, program);
            throw;
        }
    }

    static string Self { get { return typeof(Remover).Assembly.Location; } }

    public static bool IsAside { get { return Path.GetFileName(Self).StartsWith(AsideName, StringComparison.OrdinalIgnoreCase); } }

    static string NewAside() { return Path.Combine(Path.GetTempPath(), AsideName + Guid.NewGuid().ToString("N") + ".exe"); }

    /// <summary>
    /// Works from a temporary copy. Started in the app's folder, the window would load that folder's own
    /// graphics libraries (Electron ships some), and Windows could not delete them.
    /// </summary>
    public static int RunAside(string options) {
        foreach (string old in Directory.GetFiles(Path.GetTempPath(), AsideName + "*.exe"))
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        string copy = NewAside();
        File.Copy(Self, copy);
        Directory.SetCurrentDirectory(Path.GetTempPath());
        using (var process = Process.Start(new ProcessStartInfo(copy, options) { UseShellExecute = false })) {
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    // A running program cannot be deleted but it can be moved out of the folder that is about to go.
    static string MoveOut(string program) {
        string moved = NewAside();
        try { File.Move(program, moved); return moved; }
        catch (IOException) { return null; }       // another drive: only this small file would stay behind
        catch (UnauthorizedAccessException) { return null; }
    }
}
