using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

/// <summary>
/// Tests.exe            runs everything, including a real install, update and removal of the stand-in app "Rare Test".
/// Tests.exe --only X   runs the tests whose name contains X.
/// Tests.exe --demo     opens the launcher on the stand-in app, without GitHub. --news adds an app to the list later, --newer a new launcher, --renumbered an app whose published number is lower.
/// Tests.exe --from X   opens the launcher on the real apps, with the installers of folder X instead of GitHub's.
/// Tests.exe --online   checks every app of catalog.json against its real release, without installing anything.
/// </summary>
static class Tests {
    static readonly string Work = Path.Combine(Path.GetDirectoryName(typeof(Tests).Assembly.Location));
    static readonly AppEntry Demo = new AppEntry {
        id = "rare-test", name = "Rare Test", repo = "rare-test",
        installer = "RareTest-Setup-{version}.exe", type = "nsis", uninstallKey = "RareTest", exe = "RareTest.exe"
    };
    const string BackgroundVariable = "RARE_TEST_BACKGROUND";
    static readonly string Goodbye = Path.Combine(Work, "launcher-removed.txt");
    static int failures;
    static string only = "";

    [STAThread]
    static int Main(string[] args) {
        Catalog.CacheFile = Path.Combine(Work, "test-catalog.json");
        Demo.background = Environment.GetEnvironmentVariable(BackgroundVariable);   // for the windows this program opens itself
        if (args.Contains("--demo")) {
            Program.Run(new FakeGitHub { News = args.Contains("--news"), Newer = args.Contains("--newer"), Renumbered = args.Contains("--renumbered") }, new List<AppEntry> { Demo });
            return 0;
        }
        if (args.Contains("--from")) { Program.Run(new FolderGitHub(args[1]), Catalog.Parse(Assets.Text("catalog.json"))); return 0; }
        if (args.Contains("--demo-section")) { Demo.section = "Miscellaneous"; Program.Run(new FakeGitHub(), new List<AppEntry> { Demo }); return 0; }
        if (args.Contains("--demo-uninstall")) {
            var gone = new AppEntry { id = "gone", name = "Rare Gone", type = "nsis", uninstallKey = "RareTestGone", exe = "RareTest.exe" };
            Program.Run(() => new UninstallWindow(new List<AppEntry> { gone, Demo }, () => false, () => File.WriteAllText(Goodbye, "")).View);
            return 0;
        }
        if (args.Contains("--online")) { Online(); return failures; }
        if (args.Contains("--only")) only = args[1];
        if (LocalApps.Find(Demo) != null) LocalApps.Uninstall(Demo);
        Check("versions compare across formats", VersionsCompare);
        Check("the bundled catalog is valid", BundledCatalog);
        Check("unsafe catalog values are refused", UnsafeCatalog);
        Check("a damaged local catalog falls back to the bundled one", DamagedCache);
        Check("releases are read and unverifiable ones refused", Releases);
        Check("GitHub's limited API is asked once per version", QuotaIsSaved);
        Check("only GitHub addresses are accepted", Addresses);
        Check("altered, short, long and cancelled downloads are refused", Downloads);
        Check("uninstall commands are read with and without quotes", Commands);
        Check("install, update and uninstall for real", InstallCycle);
        Check("an app near the clock is closed, updated and started again", BackgroundApp);
        Check("a self-update waits for the app to close, then reopens it", SelfUpdate);
        Check("a failed self-update restores and reopens the old version", FailedUpdate);
        Check("the installer window installs, waits for the app to close and updates", SetupCycle);
        Check("the window opened from Windows' settings removes the app", RemoveCycle);
        Check("the uninstall window removes the launcher alone or with its apps", UninstallChoice);
        Check("removing everything closes an open app and never goes back to the start", UninstallOpenApp);
        Check("an app that cannot be removed does not keep the launcher", UninstallBrokenApp);
        Check("an app too recent for this Windows says so", OldWindows);
        Check("the Update button finds a new app and says when all is up to date", UpdateButton);
        Check("an app added after this launcher shows its icon", DownloadedIcon);
        Check("a published version with a lower number is still an update", RenumberedApp);
        Check("a newer launcher is offered at opening, later or now", NewLauncher);
        Check("the panel about the launcher checks and updates the launcher", LauncherPanel);
        Check("springs start at 0, end at 1 and only bounce when asked", Springs);
        Check("scrambled text always settles on the real one", ScrambledText);
        Check("the whole cycle works from the window", WindowCycle);
        Check("a section stays folded until it is clicked", FoldedSection);
        Console.WriteLine(failures == 0 ? "All tests passed." : failures + " test(s) failed.");
        return failures;
    }

    static void Check(string name, Action test) {
        if (!name.Contains(only)) return;
        try { test(); Console.WriteLine("ok    " + name); }
        catch (Exception e) { failures++; Console.WriteLine("FAIL  " + name + "\n" + e); }
    }
    static void True(bool value, string what) { if (!value) throw new Exception("Expected: " + what); }
    static void Throws<T>(Action action, string what) where T : Exception {
        try { action(); } catch (T) { return; }
        throw new Exception("Expected a refusal: " + what);
    }
    static Version V(string text) { Version v; True(Versions.TryParse(text, out v), text + " is a version"); return v; }

    static void VersionsCompare() {
        True(V("21.17") == V("21.17.0.0"), "21.17 equals 21.17.0.0");
        True(V("2.12.0") > V("2.9.0"), "2.12.0 is newer than 2.9.0");
        True(V("21.16") < V("21.17.0.0"), "21.16 is older than 21.17.0.0");
        True(Versions.Show(V("21.17.0.0")) == "21.17", "short display");
        Version ignored;
        foreach (string bad in new[] { null, "", "1", "1.2-beta", "1.2.3.4.5", " 1.2", "1.2\n" })
            True(!Versions.TryParse(bad, out ignored), "\"" + bad + "\" refused");
    }

    static void BundledCatalog() {
        var apps = Catalog.Parse(Assets.Text("catalog.json"));
        foreach (var app in apps) using (var icon = Assets.Open("icons/" + app.id + ".png")) True(icon != null, "an icon for " + app.id);
    }

    static void UnsafeCatalog() {
        string good = Assets.Text("catalog.json");
        Catalog.Parse(good);
        foreach (string[] change in new[] {
            new[] { "\"repo\": \"rare-sniffer\"", "\"repo\": \"../someone/else\"" },
            new[] { "\"exe\": \"RareCut.exe\"", "\"exe\": \"..\\\\other.exe\"" },
            new[] { "RareCut-Setup-v{version}.exe", "x/../y.exe" },
            new[] { "\"RareCut.Desktop_is1\"", "\"..\\\\Run\"" },
            new[] { "\"inno\"", "\"msi\"" },
            new[] { "\"--background\"", "\"--background & other.exe\"" },
            new[] { "\"id\": \"rare-cutter\"", "\"id\": \"rare-sniffer\"" } }) {
            True(good.Contains(change[0]), "test data matches the catalog");
            Throws<InvalidDataException>(() => Catalog.Parse(good.Replace(change[0], change[1])), change[1]);
        }
        Throws<InvalidDataException>(() => Catalog.Parse("{\"apps\":[]}"), "empty list");
    }

    static void DamagedCache() {
        File.WriteAllText(Catalog.CacheFile, "not json");
        True(Catalog.Local().Count > 0, "a usable list");
        string bundled = Assets.Text("catalog.json");
        string older = System.Text.RegularExpressions.Regex.Replace(bundled, "\"revision\": [0-9]+,", "").Replace("Rare Cutter", "Old name");
        True(Catalog.IsOutdated(older) && !Catalog.IsOutdated(bundled), "an older list is recognised");
        File.WriteAllText(Catalog.CacheFile, older);
        True(Catalog.Local().All(a => a.name != "Old name"), "an older saved list is ignored");
        File.Delete(Catalog.CacheFile);
    }

    static void Releases() {
        string digest = "sha256:" + new string('a', 64);
        Func<string, string, string, string> json = (tag, file, hash) =>
            "{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"" + file + "\",\"size\":5,\"digest\":" + (hash == null ? "null" : "\"" + hash + "\"") + "}]}";
        Func<string, Release> read = text => GitHub.ParseRelease(text, "rare-cutter", "RareCut-Setup-v{version}.exe");
        var release = read(json("v21.16", "RareCut-Setup-v21.16.exe", digest));
        True(release.Version == V("21.16") && release.FileName == "RareCut-Setup-v21.16.exe", "the release is read");
        Throws<InvalidDataException>(() => read(json("latest", "RareCut-Setup-v21.16.exe", digest)), "unknown tag");
        Throws<InvalidDataException>(() => read(json("v21.16", "other.exe", digest)), "missing installer");
        Throws<InvalidDataException>(() => read(json("v21.16", "RareCut-Setup-v21.16.exe", null)), "missing SHA-256");
    }

    static void Addresses() {
        True(GitHub.IsGitHub(new Uri("https://github.com/x")), "github.com");
        True(GitHub.IsGitHub(new Uri("https://release-assets.githubusercontent.com/x")), "GitHub storage");
        True(!GitHub.IsGitHub(new Uri("http://github.com/x")), "no plain http");
        True(!GitHub.IsGitHub(new Uri("https://evilgithubusercontent.com/x")), "no lookalike");
        True(!GitHub.IsGitHub(new Uri("https://github.com.evil.com/x")), "no lookalike");
    }

    sealed class CountedGitHub : GitHub {
        public string Tag = "v1.0.0";
        public int Asked;
        protected override bool LatestTag(string repo, out string tag) { tag = Tag; return true; }
        protected override string ReleaseText(string repo) {
            Asked++;
            return "{\"tag_name\":\"" + Tag + "\",\"assets\":[{\"name\":\"x.exe\",\"size\":5,\"digest\":\"sha256:" + new string('a', 64) + "\"}]}";
        }
    }

    static void QuotaIsSaved() {
        string tag;
        const string releases = "https://github.com/1600miai-cmyk/rare-test/releases";
        True(GitHub.ReadTag(releases + "/tag/v2.1.0", "rare-test", out tag) && tag == "v2.1.0", "the tag is read");
        True(!GitHub.ReadTag(releases, "rare-test", out tag) && tag == null, "nothing published");
        True(GitHub.ReadTag("https://evil.com/releases/tag/v9.0", "rare-test", out tag) && tag == null, "another address is ignored");
        string saved = Path.Combine(Work, "release-rare-test.json");
        File.Delete(saved);
        for (int i = 0; i < 30; i++) True(new CountedGitHub().Latest("rare-test", "x.exe").Version == V("1.0.0"), "1.0.0 is found");
        var github = new CountedGitHub();
        True(github.Latest("rare-test", "x.exe") != null && github.Asked == 0, "the saved answer is used");
        github.Tag = "v1.1.0";
        True(github.Latest("rare-test", "x.exe").Version == V("1.1.0") && github.Asked == 1, "a new version is asked once");
        File.WriteAllText(saved, "damaged");
        True(github.Latest("rare-test", "x.exe").Version == V("1.1.0") && github.Asked == 2, "a damaged answer is asked again");
        File.Delete(saved);
    }

    static void Downloads() {
        var data = new byte[200000];
        new Random(1).NextBytes(data);
        var release = new Release { FileName = "x.exe", Size = data.Length, Sha256 = Hash(data) };
        var silent = new Progress<int>();
        Func<byte[], CancellationToken, InstallerFile> receive = (bytes, token) => InstallerFile.Receive(new MemoryStream(bytes), release, silent, token);
        int before = Leftovers();
        using (var file = receive(data, CancellationToken.None)) {
            True(File.ReadAllBytes(file.FilePath).SequenceEqual(data), "the same bytes");
            Throws<IOException>(() => File.WriteAllText(file.FilePath, "changed"), "a verified file cannot be changed");
        }
        var altered = (byte[])data.Clone();
        altered[1000] ^= 1;
        Throws<InvalidDataException>(() => receive(altered, CancellationToken.None), "altered");
        Throws<InvalidDataException>(() => receive(data.Take(1000).ToArray(), CancellationToken.None), "short");
        Throws<InvalidDataException>(() => receive(data.Concat(data).ToArray(), CancellationToken.None), "long");
        Throws<OperationCanceledException>(() => receive(data, new CancellationToken(true)), "cancelled");
        True(Leftovers() == before, "no file left behind");
    }
    static int Leftovers() { return Directory.GetDirectories(Path.GetTempPath(), "RareLauncher-*").Length; }

    static void Commands() {
        True(LocalApps.ExecutableOf("\"C:\\A b\\un.exe\" /SILENT") == "C:\\A b\\un.exe", "quoted");
        True(LocalApps.ExecutableOf("C:\\A b\\un.exe /S") == "C:\\A b\\un.exe", "not quoted");
        True(LocalApps.ExecutableOf("MsiExec /X{1}") == null && LocalApps.ExecutableOf(null) == null, "nothing to run");
    }

    static void InstallCycle() {
        var github = new FakeGitHub();
        Action install = () => {
            var release = github.Latest(Demo.repo, Demo.installer);
            using (var setup = github.Download(release, new Progress<int>(), CancellationToken.None)) LocalApps.Install(Demo, release, setup);
        };
        install();
        var first = LocalApps.Find(Demo);
        True(first != null && first.Version == V("1.0.0"), "version 1.0.0 installed");
        LocalApps.Open(first);
        var opened = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the app opens");
        Throws<InvalidOperationException>(install, "updating an open app");
        Throws<InvalidOperationException>(() => LocalApps.Uninstall(Demo), "removing an open app");
        opened.Kill();
        opened.WaitForExit();
        install();
        True(LocalApps.Find(Demo).Version == V("1.1.0"), "updated to 1.1.0");
        LocalApps.Uninstall(Demo);
        True(LocalApps.Find(Demo) == null, "removed");
        WaitFor(() => Directory.Exists(first.Folder) ? null : "gone", "its folder is removed");
    }

    static void StartHidden() {
        using (Process.Start(new ProcessStartInfo(LocalApps.Find(Demo).Executable, "--background") { UseShellExecute = false })) { }
        WaitFor(() => LocalApps.IsOpen(Demo) ? "open" : null, "the app works near the clock");
        Thread.Sleep(500);   // its hidden window comes just after
    }

    static void BackgroundApp() {
        InstallDemo();
        StartHidden();
        Throws<InvalidOperationException>(() => LocalApps.Uninstall(Demo), "an app that did not say it has no window");
        Demo.background = "--background";
        Environment.SetEnvironmentVariable(BackgroundVariable, Demo.background);
        try {
            InstallDemo();
            True(LocalApps.Find(Demo).Version == V("1.1.0"), "updated without asking anything");
            var again = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "it works again after the update");
            Thread.Sleep(500);
            again.Refresh();
            True(again.MainWindowHandle == IntPtr.Zero, "still without a window");
            UseUninstaller(RemoveEverything);
            True(LocalApps.Find(Demo) == null, "closed and removed with everything");
            InstallDemo();
            LocalApps.Open(LocalApps.Find(Demo));
            WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero), "the app opens");
            Throws<InvalidOperationException>(() => LocalApps.Uninstall(Demo), "with a window open, the person closes it");
            LocalApps.AskToClose(Demo);
            LocalApps.Uninstall(Demo);
        } finally {
            Demo.background = null;
            Environment.SetEnvironmentVariable(BackgroundVariable, null);
        }
    }

    // The launcher updates itself this way: its installer waits for it to close, then opens the new version.
    static void SelfUpdate() {
        var github = new FakeGitHub();
        var release = github.Latest(Demo.repo, Demo.installer);
        using (var setup = github.Download(release, new Progress<int>(), CancellationToken.None)) LocalApps.Install(Demo, release, setup);
        LocalApps.Open(LocalApps.Find(Demo));
        var old = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the app opens");
        release = github.Latest(Demo.repo, Demo.installer);
        var update = github.Download(release, new Progress<int>(), CancellationToken.None);
        string folder = Path.GetDirectoryName(update.FilePath);
        using (update) LocalApps.UpdateLauncher(update);
        Thread.Sleep(1500);
        True(!old.HasExited && LocalApps.Find(Demo).Version == V("1.0.0"), "nothing changes while the app is open");
        old.Kill();
        old.WaitForExit();
        var reopened = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the new version opens by itself");
        True(LocalApps.Find(Demo).Version == V("1.1.0"), "updated to 1.1.0");
        reopened.Kill();
        reopened.WaitForExit();
        WaitFor(() => { InstallerFile.CleanOld(); return Directory.Exists(folder) ? null : "gone"; }, "the next start removes the installer");
        LocalApps.Uninstall(Demo);
    }

    static void FailedUpdate() {
        var github = new FakeGitHub();
        var release = github.Latest(Demo.repo, Demo.installer);
        using (var setup = github.Download(release, new Progress<int>(), CancellationToken.None)) LocalApps.Install(Demo, release, setup);
        var before = LocalApps.Find(Demo);
        string hash = Hash(File.ReadAllBytes(before.Executable));
        release = github.Latest(Demo.repo, Demo.installer);
        using (var setup = github.Download(release, new Progress<int>(), CancellationToken.None))
        using (File.Open(Path.Combine(before.Folder, "README.md"), FileMode.Open, FileAccess.Read, FileShare.None))   // one file cannot be replaced
        using (var process = Process.Start(new ProcessStartInfo(setup.FilePath, "/S /RELAUNCH") { UseShellExecute = false })) {
            True(process.WaitForExit(60000) && process.ExitCode != 0, "the installer reports the failure");
        }
        var reopened = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the old version reopens");
        True(LocalApps.Find(Demo).Version == V("1.0.0"), "still 1.0.0");
        True(Hash(File.ReadAllBytes(before.Executable)) == hash && !File.Exists(before.Executable + ".old"), "the old program is back");
        reopened.Kill();
        reopened.WaitForExit();
        LocalApps.Uninstall(Demo);
    }

    // Clicks the real buttons of the real window through Windows' accessibility interface.
    static void WindowCycle() {
        var start = new ProcessStartInfo(typeof(Tests).Assembly.Location, "--demo") { UseShellExecute = false };
        using (var demo = Process.Start(start)) {
            try {
                var window = WindowOf(demo);
                Click(window, "Install Rare Test");
                Click(window, "Cancel Rare Test");
                WaitText(window, "Version 1.0 · 0.2 MB", "Download cancelled.");
                Click(window, "Install Rare Test");
                WaitText(window, "Version 1.0 · Up to date");
                Click(window, "Update");
                WaitText(window, "1 update available.");
                Click(window, "Update Rare Test");
                WaitText(window, "Version 1.1 · Up to date");
                Click(window, "Uninstall Rare Test");
                WaitText(window, "Remove Rare Test from this PC?");
                True(LocalApps.Find(Demo) != null, "still installed before the confirmation");
                Click(window, "Uninstall Rare Test");
                WaitFor(() => LocalApps.Find(Demo) == null ? "gone" : null, "removed from the window");
                demo.CloseMainWindow();
                True(demo.WaitForExit(10000) && demo.ExitCode == 0, "the window closes cleanly");
            } finally { if (!demo.HasExited) demo.Kill(); }
        }
    }

    // The same installer, used by hand.
    static void SetupCycle() {
        UseSetup("1.0.0", (setup, window) => {
            True(LocalApps.Find(Demo) == null, "nothing is installed before the click");
            Click(window, "Install");
            Click(window, "Open Rare Test");
            True(LocalApps.Find(Demo).Version == V("1.0.0"), "1.0.0 is installed");
            True(setup.WaitForExit(10000) && setup.ExitCode == 0, "the installer closes after opening the app");
        });
        var app = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the app opens");
        UseSetup("1.1.0", (setup, window) => {
            Click(window, "Update");
            WaitText(window, "Rare Test is open. Close it to continue.");
            True(!app.HasExited && LocalApps.Find(Demo).Version == V("1.0.0"), "the open app is left alone");
            app.Kill();
            app.WaitForExit();
            WaitText(window, "Open Rare Test");
            True(LocalApps.Find(Demo).Version == V("1.1.0"), "1.1.0 is installed");
            Click(window, "Close");
            True(setup.WaitForExit(10000), "the installer closes");
        });
        UseSetup("1.0.0", (setup, window) => {
            WaitText(window, "Version 1.1 is installed. This one is 1.0.");
            Click(window, "Install 1.0");
            Click(window, "Open Rare Test");
            True(LocalApps.Find(Demo).Version == V("1.0.0"), "1.0.0 is installed over 1.1.0");
            True(setup.WaitForExit(10000), "the installer closes after opening the app again");
        });
        app = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the app opens again");
        app.Kill();
        app.WaitForExit();
        UseSetup("1.0.0", (setup, window) => {
            WaitText(window, "Version 1.0 is already installed.");
            Click(window, "Close");
        });
        True(!Directory.EnumerateDirectories(Path.GetTempPath(), "RareSetup-*").Any(), "no temporary file is left");
        LocalApps.Uninstall(Demo);
    }

    static void RemoveCycle() {
        var github = new FakeGitHub();
        var release = github.Latest(Demo.repo, Demo.installer);
        using (var setup = github.Download(release, new Progress<int>(), CancellationToken.None)) LocalApps.Install(Demo, release, setup);
        var installed = LocalApps.Find(Demo);
        True(Path.GetFileName(installed.Uninstaller) == "RareUninstall.exe", "Windows opens our window");
        LocalApps.Open(installed);
        var app = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the app opens");
        using (var process = Process.Start(new ProcessStartInfo(installed.Uninstaller) { UseShellExecute = false })) {
            try {
                var window = WaitFor(() => Process.GetProcesses().Where(p => p.ProcessName.StartsWith("RareUninstall-") && p.MainWindowHandle != IntPtr.Zero)
                    .Select(p => AutomationElement.FromHandle(p.MainWindowHandle)).FirstOrDefault(), "the window opens from a temporary copy");
                Click(window, "Uninstall");
                WaitText(window, "Rare Test is open. Close it to continue.");
                True(LocalApps.Find(Demo) != null, "nothing is removed while the app is open");
                app.Kill();
                app.WaitForExit();
                True(process.WaitForExit(30000) && process.ExitCode == 0, "the window says goodbye and closes");
            } finally { if (!process.HasExited) process.Kill(); }
        }
        True(LocalApps.Find(Demo) == null && !Directory.Exists(installed.Folder), "the app and its folder are gone");
    }

    static void UninstallChoice() {
        var github = new FakeGitHub();
        var release = github.Latest(Demo.repo, Demo.installer);
        using (var setup = github.Download(release, new Progress<int>(), CancellationToken.None)) LocalApps.Install(Demo, release, setup);
        UseUninstaller(window => Click(window, "Only the launcher"));
        True(LocalApps.Find(Demo) != null, "the app stays");
        UseUninstaller(window => {
            WaitText(window, "Also installed: Rare Test.");
            Click(window, "Launcher and all apps");
            WaitText(window, "This also removes Rare Test.");
            True(LocalApps.Find(Demo) != null, "nothing is removed before the confirmation");
            Click(window, "Confirm");
        });
        True(LocalApps.Find(Demo) == null, "the app is gone too");
    }

    static void InstallDemo() {
        var github = new FakeGitHub();
        var release = github.Latest(Demo.repo, Demo.installer);
        using (var setup = github.Download(release, new Progress<int>(), CancellationToken.None)) LocalApps.Install(Demo, release, setup);
    }

    static void RemoveEverything(AutomationElement window) {
        Click(window, "Launcher and all apps");
        Click(window, "Confirm");
    }

    static void UninstallOpenApp() {
        InstallDemo();
        LocalApps.Open(LocalApps.Find(Demo));
        WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero), "the app opens");
        UseUninstaller(RemoveEverything);
        True(LocalApps.Find(Demo) == null, "the open app is closed and removed");
        InstallDemo();
        using (Process.Start(new ProcessStartInfo(LocalApps.Find(Demo).Executable, "--stubborn") { UseShellExecute = false })) { }
        WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero), "the app opens");
        UseUninstaller(window => {
            RemoveEverything(window);
            WaitText(window, "Rare Test is open. Close it to continue.");
            True(LocalApps.IsOpen(Demo), "never closed by force without a click");
            Click(window, "Close it now");
        });
        True(LocalApps.Find(Demo) == null, "the stubborn app is removed");
    }

    static void UninstallBrokenApp() {
        InstallDemo();
        string broken = Path.Combine(Work, "broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "RareTest.exe"), "");
        const string entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\RareTestGone";
        using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(entry)) {
            key.SetValue("InstallLocation", broken);
            key.SetValue("UninstallString", Path.Combine(broken, "missing.exe"));
            key.SetValue("DisplayVersion", "1.0.0");
        }
        try {
            UseUninstaller(window => {
                RemoveEverything(window);
                WaitText(window, "The uninstaller is missing. Install Rare Gone again, then remove it.");
                True(LocalApps.Find(Demo) == null, "the other app is removed all the same");
                Click(window, "Finish without it");
            });
        } finally {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(entry, false);
            Directory.Delete(broken, true);
        }
    }

    static void OldWindows() {
        var app = new AppEntry { name = "Rare Test", windows = 22000 };
        True(app.Refusal(19045) == "Rare Test needs Windows 11.", "refused on Windows 10");
        True(app.Refusal(22000) == null && app.Refusal(26100) == null, "accepted on Windows 11");
        app.windows = 17763;
        True(app.Refusal(17134).Contains("newer version of Windows 10") && app.Refusal(19045) == null, "old builds of Windows 10");
        True(new AppEntry().Refusal(0) == null, "nothing is asked by default");
        True(LocalApps.WindowsBuild > 17000, "the real build is read");
        var future = new AppEntry { id = "rare-test", name = "Rare Test", uninstallKey = "RareTest", exe = "RareTest.exe", windows = 22000 + LocalApps.WindowsBuild };
        Throws<NotSupportedException>(() => LocalApps.Install(future, null, null), "nothing is started");
    }

    static void UseDemo(string options, Action<Process, AutomationElement> use) {
        File.Delete(Catalog.CacheFile);
        using (var demo = Process.Start(new ProcessStartInfo(typeof(Tests).Assembly.Location, "--demo " + options) { UseShellExecute = false })) {
            try {
                use(demo, WindowOf(demo));
            } finally { if (!demo.HasExited) demo.Kill(); File.Delete(Catalog.CacheFile); }
        }
    }

    static AutomationElement Named(AutomationElement window, string name) {
        return window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
    }

    static void UpdateButton() {
        UseDemo("--news", (demo, window) => {
            WaitText(window, "Pick an app. It installs in one click.");
            True(Named(window, "Install Rare Second") == null && Named(window, "Later") == null, "only one app, and no pop-up");
            Click(window, "Update");
            WaitText(window, "New app: Rare Second. ");
            WaitFor(() => Named(window, "Install Rare Second"), "the new app is on screen");
            Click(window, "Update");
            WaitText(window, "Everything is up to date.");
        });
    }

    static void RenumberedApp() {
        True(Process.Start(Path.Combine(Work, "RareTest-Setup-1.1.0.exe"), "/S").WaitForExit(30000), "1.1.0 is installed");
        UseDemo("--renumbered", (demo, window) => {
            WaitText(window, "Version 1.1 · Update to 1.0 · 0.2 MB");
            Click(window, "Update Rare Test");
            WaitText(window, "Version 1.0 · Up to date");
            True(LocalApps.Find(Demo).Version == V("1.0.0"), "1.0.0 replaced it");
        });
        LocalApps.Uninstall(Demo);
    }

    static void DownloadedIcon() {
        var picture = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Image);
        UseDemo("", (demo, window) => WaitFor(() => window.FindAll(TreeScope.Descendants, picture).Cast<AutomationElement>()
            .FirstOrDefault(image => image.Current.BoundingRectangle.Width > 0), "the downloaded icon is on screen"));
    }

    // The panel is a window of its own for Windows.
    static void ClickInPanel(Process demo, TogglePattern info, string name) {
        var mine = new PropertyCondition(AutomationElement.ProcessIdProperty, demo.Id);
        var button = WaitFor(() => {
            if (info.Current.ToggleState == ToggleState.Off) throw new PanelClosed();
            return AutomationElement.RootElement.FindAll(TreeScope.Children, mine).Cast<AutomationElement>()
                .Select(w => Named(w, name)).FirstOrDefault(b => b != null && b.Current.IsEnabled);
        }, name);
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }

    sealed class PanelClosed : Exception { public PanelClosed() : base("The panel closed: another window came in front.") { } }

    // The panel closes when another window comes in front, for example when someone uses the PC during the tests: open it again.
    static void UsePanel(Process demo, AutomationElement window, params string[] clicks) {
        const int tries = 5;
        var info = (TogglePattern)WaitFor(() => Named(window, "About Rare Launcher"), "the i button").GetCurrentPattern(TogglePattern.Pattern);
        for (int left = tries; ; left--) {
            info.Toggle();
            try {
                foreach (string name in clicks) ClickInPanel(demo, info, name);
                return;
            } catch (PanelClosed) { if (left == 1) throw; }
        }
    }

    static void LauncherPanel() {
        UseDemo("", (demo, window) => {
            WaitText(window, "Pick an app. It installs in one click.");
            // A second click on the answer checks again.
            UsePanel(demo, window, "Check for launcher updates", "The launcher is up to date", "The launcher is up to date");
        });
        UseDemo("--newer", (demo, window) => {
            Click(window, "Later");
            UsePanel(demo, window, "Update to version 99.0");
            True(demo.WaitForExit(20000), "the old launcher closes");
        });
        CloseNewLauncher();
    }

    static void NewLauncher() {
        UseDemo("--newer", (demo, window) => {
            WaitText(window, "Rare Launcher 99.0 is ready.");
            Click(window, "Later");
            WaitFor(() => Named(window, "Later") == null ? "closed" : null, "the pop-up closes");
            WaitText(window, "Rare Launcher 99.0 is ready. Click Update.");
        });
        // The stand-in plays the new launcher: its installer waits for this window to close, then opens it.
        UseDemo("--newer", (demo, window) => {
            Click(window, "Update Rare Launcher");
            True(demo.WaitForExit(20000), "the old launcher closes");
        });
        CloseNewLauncher();
    }

    static void CloseNewLauncher() {
        var reopened = WaitFor(() => Process.GetProcessesByName("RareTest").FirstOrDefault(), "the new launcher opens by itself");
        reopened.Kill();
        reopened.WaitForExit();
        LocalApps.Uninstall(Demo);
    }

    static void UseUninstaller(Action<AutomationElement> use) {
        File.Delete(Goodbye);
        using (var process = Process.Start(new ProcessStartInfo(typeof(Tests).Assembly.Location, "--demo-uninstall") { UseShellExecute = false })) {
            try {
                use(WindowOf(process));
                True(process.WaitForExit(30000) && File.Exists(Goodbye), "the launcher is removed last");
            } finally { if (!process.HasExited) process.Kill(); }
        }
        File.Delete(Goodbye);
    }

    static void UseSetup(string version, Action<Process, AutomationElement> use) {
        using (var setup = Process.Start(new ProcessStartInfo(Path.Combine(Work, "RareTest-Setup-" + version + ".exe")) { UseShellExecute = false })) {
            try {
                use(setup, WindowOf(setup));
            } finally { if (!setup.HasExited) setup.Kill(); }
        }
    }

    static void Springs() {
        foreach (double bounce in new[] { 0, .12, .4 }) {
            var spring = new Spring(400, bounce);
            var path = Enumerable.Range(0, 1001).Select(i => spring.Ease(i / 1000.0)).ToArray();
            True(path[0] == 0 && path[1000] == 1, "the ends are exact");
            True(Math.Abs(path[999] - 1) < .002, "it arrives without a jump");
            True(path.Max() > 1.0005 == bounce > 0, "it goes past its target only with a bounce");
        }
    }

    static void ScrambledText() {
        const string text = "See what fills your disk.";
        var line = new Scramble(0, text);
        int finished = 0;
        line.Finished += delegate { finished++; };
        line.Advance(.1);
        True(line.Shown.Length == text.Length && line.Shown != text, "it starts scrambled");
        True(text.Select((c, i) => c != ' ' || line.Shown[i] == ' ').All(ok => ok), "spaces stay spaces");
        for (int i = 0; i < 80 && finished == 0; i++) line.Advance(.02);
        True(line.Shown == text && finished == 1, "the text settles, and says so once");
    }

    static void FoldedSection() {
        var start = new ProcessStartInfo(typeof(Tests).Assembly.Location, "--demo-section") { UseShellExecute = false };
        using (var demo = Process.Start(start)) {
            try {
                var window = WindowOf(demo);
                Func<string, AutomationElement> find = name => window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
                var foldable = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, "Miscellaneous"), new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true));   // its label has the same name
                var bar = (TogglePattern)WaitFor(() => window.FindFirst(TreeScope.Descendants, foldable), "the bar").GetCurrentPattern(TogglePattern.Pattern);
                True(find("Rare Test") == null, "the app is hidden at first");
                bar.Toggle();
                WaitFor(() => find("Install Rare Test"), "the app appears");
                bar.Toggle();
                WaitFor(() => find("Install Rare Test") == null ? "hidden" : null, "the app hides again");
                demo.CloseMainWindow();
                True(demo.WaitForExit(10000), "the window closes");
            } finally { if (!demo.HasExited) demo.Kill(); }
        }
    }

    // A window seen before WPF has filled it stays empty for whoever is looking: wait for the real one.
    static AutomationElement WindowOf(Process process) {
        return WaitFor(() => {
            process.Refresh();
            if (process.MainWindowHandle == IntPtr.Zero) return null;
            var window = AutomationElement.FromHandle(process.MainWindowHandle);
            return window.Current.FrameworkId == "WPF" ? window : null;
        }, "the window opens");
    }

    static T WaitFor<T>(Func<T> find, string what) where T : class {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(30)) {
            T found = find();
            if (found != null) return found;
            Thread.Sleep(50);
        }
        throw new TimeoutException("Timed out: " + what);
    }
    static void Click(AutomationElement window, string name) {
        var ready = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.IsEnabledProperty, true),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        var button = WaitFor(() => window.FindFirst(TreeScope.Descendants, ready), "button \"" + name + "\"");
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }
    static void WaitText(AutomationElement window, params string[] accepted) {
        try { WaitFor(() => accepted.Select(t => Named(window, t)).FirstOrDefault(e => e != null), "text \"" + accepted[0] + "\""); }
        catch (TimeoutException e) {
            var texts = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>();
            throw new TimeoutException(e.Message + ". On screen: " + String.Join(" | ", texts.Select(t => t.Current.Name)));
        }
    }

    static void Online() {
        var github = new GitHub();
        foreach (var app in Catalog.Parse(Assets.Text("catalog.json")))
            Check(app.name + " downloads and matches its SHA-256", () => {
                var release = github.Latest(app.repo, app.installer);
                using (var file = github.Download(release, new Progress<int>(), CancellationToken.None))
                    Console.WriteLine("      " + release.FileName + " · " + new FileInfo(file.FilePath).Length + " bytes");
            });
    }

    internal static string Hash(byte[] data) {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
    }

    /// <summary>Serves the stand-in installers from disk. 1.1.0 is "published" once 1.0.0 is installed.</summary>
    sealed class FakeGitHub : GitHub {
        public bool News, Newer, Renumbered;
        int lists;

        public override string CatalogText() {
            if (!News) throw new WebException("No catalog in the tests.");
            string entry = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(Demo).Replace("\"section\":null,", "");
            string second = entry.Replace("Rare Test", "Rare Second").Replace("\"id\":\"rare-test\"", "\"id\":\"rare-second\"").Replace("\"uninstallKey\":\"RareTest\"", "\"uninstallKey\":\"RareSecond\"");
            return "{\"revision\":1000,\"apps\":[" + entry + (++lists > 1 ? "," + second : "") + "]}";
        }
        public override byte[] Icon(AppEntry app) {
            using (var icon = Assets.Open("icons/rare-sniffer.png"))
            using (var copy = new MemoryStream()) { icon.CopyTo(copy); return copy.ToArray(); }
        }
        public override Release Latest(string repo, string installer) {
            if (repo == LauncherRepo) {
                if (!Newer) return null;
                var launcher = Latest(Demo.repo, Demo.installer);
                launcher.Version = V("99.0");
                return launcher;
            }
            string version = Renumbered || LocalApps.Find(Demo) == null ? "1.0.0" : "1.1.0";
            var data = File.ReadAllBytes(Setup(version));
            return new Release { Version = V(version), Tag = "v" + version, Repo = repo, FileName = Path.GetFileName(Setup(version)), Size = data.Length, Sha256 = Hash(data) };
        }
        public override InstallerFile Download(Release release, IProgress<int> progress, CancellationToken token) {
            token.WaitHandle.WaitOne(1000);   // a visible, cancellable download
            token.ThrowIfCancellationRequested();
            using (var input = File.OpenRead(Path.Combine(Work, release.FileName))) return InstallerFile.Receive(input, release, progress, token);
        }
        static string Setup(string version) { return Path.Combine(Work, "RareTest-Setup-" + version + ".exe"); }
    }

    /// <summary>Real installers that are not published yet. versions.json gives the version of each repository.</summary>
    sealed class FolderGitHub : GitHub {
        readonly string folder;
        readonly Dictionary<string, string> versions;
        public FolderGitHub(string folder) {
            this.folder = Path.GetFullPath(folder);
            versions = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(this.folder, "versions.json")));
        }
        public override string CatalogText() { throw new IOException("The built-in list is used, and nothing is saved on this PC."); }
        public override Release Latest(string repo, string installer) {
            string version;
            if (!versions.TryGetValue(repo, out version)) return null;
            string name = installer.Replace("{version}", version);
            var data = File.ReadAllBytes(Path.Combine(folder, name));
            return new Release { Version = V(version), Tag = "v" + version, Repo = repo, FileName = name, Size = data.Length, Sha256 = Hash(data) };
        }
        public override InstallerFile Download(Release release, IProgress<int> progress, CancellationToken token) {
            using (var input = File.OpenRead(Path.Combine(folder, release.FileName))) return InstallerFile.Receive(input, release, progress, token);
        }
    }
}
