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
/// Tests.exe --demo     opens the launcher on the stand-in app, without GitHub.
/// Tests.exe --online   checks every app of catalog.json against its real release, without installing anything.
/// </summary>
static class Tests {
    static readonly string Work = Path.Combine(Path.GetDirectoryName(typeof(Tests).Assembly.Location));
    static readonly AppEntry Demo = new AppEntry {
        id = "rare-test", name = "Rare Test", tagline = "A stand-in app.", repo = "rare-test",
        installer = "RareTest-Setup-{version}.exe", type = "nsis", uninstallKey = "RareTest", exe = "RareTest.exe"
    };
    static readonly string Goodbye = Path.Combine(Work, "launcher-removed.txt");
    static int failures;

    [STAThread]
    static int Main(string[] args) {
        Catalog.CacheFile = Path.Combine(Work, "test-catalog.json");
        if (args.Contains("--demo")) { Program.Run(new FakeGitHub(), new List<AppEntry> { Demo }); return 0; }
        if (args.Contains("--demo-section")) { Demo.section = "Miscellaneous"; Program.Run(new FakeGitHub(), new List<AppEntry> { Demo }); return 0; }
        if (args.Contains("--demo-scramble")) { ScrambleDemo(); return 0; }
        if (args.Contains("--demo-uninstall")) {
            Program.Run(() => new UninstallWindow(new List<AppEntry> { Demo }, () => false, () => File.WriteAllText(Goodbye, "")).View);
            return 0;
        }
        if (args.Contains("--online")) { Online(); return failures; }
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
        Check("a self-update waits for the app to close, then reopens it", SelfUpdate);
        Check("a failed self-update restores and reopens the old version", FailedUpdate);
        Check("the installer window installs, waits for the app to close and updates", SetupCycle);
        Check("the window opened from Windows' settings removes the app", RemoveCycle);
        Check("the uninstall window removes the launcher alone or with its apps", UninstallChoice);
        Check("springs start at 0, end at 1 and only bounce when asked", Springs);
        Check("scrambled text always settles on the real phrase", ScrambledText);
        Check("the whole cycle works from the window", WindowCycle);
        Check("a section stays folded until it is clicked", FoldedSection);
        Console.WriteLine(failures == 0 ? "All tests passed." : failures + " test(s) failed.");
        return failures;
    }

    static void Check(string name, Action test) {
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
        string older = bundled.Replace("\"revision\": 1,", "").Replace("Rare Cutter", "Old name");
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
                var window = WaitFor(() => { demo.Refresh(); return demo.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(demo.MainWindowHandle); }, "the window opens");
                Click(window, "Install Rare Test");
                Click(window, "Cancel Rare Test");
                WaitText(window, "Version 1.0 · 0 MB", "Download cancelled.");
                Click(window, "Install Rare Test");
                WaitText(window, "Version 1.0 · Up to date");
                Click(window, "Check for updates");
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
            WaitText(window, "Version 1.1 is installed. This one is older.");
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

    static void UseUninstaller(Action<AutomationElement> use) {
        File.Delete(Goodbye);
        using (var process = Process.Start(new ProcessStartInfo(typeof(Tests).Assembly.Location, "--demo-uninstall") { UseShellExecute = false })) {
            try {
                use(WaitFor(() => { process.Refresh(); return process.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(process.MainWindowHandle); }, "the window opens"));
                True(process.WaitForExit(30000) && File.Exists(Goodbye), "the launcher is removed last");
            } finally { if (!process.HasExited) process.Kill(); }
        }
        File.Delete(Goodbye);
    }

    static void UseSetup(string version, Action<Process, AutomationElement> use) {
        using (var setup = Process.Start(new ProcessStartInfo(Path.Combine(Work, "RareTest-Setup-" + version + ".exe")) { UseShellExecute = false })) {
            try {
                use(setup, WaitFor(() => { setup.Refresh(); return setup.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(setup.MainWindowHandle); }, "the installer opens"));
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
        const string first = "See what fills your disk.", second = "Trim a clip.";
        var line = new Scramble(first, second);
        line.Advance(.1);
        True(line.Shown.Length == first.Length && line.Shown != first, "it starts scrambled");
        True(first.Select((c, i) => c != ' ' || line.Shown[i] == ' ').All(ok => ok), "spaces stay spaces");
        for (int i = 0; i < 80; i++) line.Advance(.02);
        True(line.Shown == first, "the first phrase settles");
        line.Advance(3);
        True(line.Phrase == second && line.Shown.Length == first.Length, "the next one decodes over the longer one");
        for (int i = 0; i < 80; i++) line.Advance(.02);
        True(line.Shown == second, "the extra letters are gone");
    }

    static void ScrambleDemo() {
        var line = new Scramble("See what fills your disk.", "Trim a clip and export it.", "All in one place.") {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        new System.Windows.Application().Run(new System.Windows.Window {
            Title = "Scramble text", Width = 760, Height = 320, Background = System.Windows.Media.Brushes.Black, Content = line,
            FontFamily = new System.Windows.Media.FontFamily("Helvetica Neue, Helvetica, Arial"), FontSize = 32,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen
        });
    }

    static void FoldedSection() {
        var start = new ProcessStartInfo(typeof(Tests).Assembly.Location, "--demo-section") { UseShellExecute = false };
        using (var demo = Process.Start(start)) {
            try {
                var window = WaitFor(() => { demo.Refresh(); return demo.MainWindowHandle == IntPtr.Zero ? null : AutomationElement.FromHandle(demo.MainWindowHandle); }, "the window opens");
                Func<string, AutomationElement> find = name => window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
                var bar = (TogglePattern)WaitFor(() => find("Miscellaneous"), "the bar").GetCurrentPattern(TogglePattern.Pattern);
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
        WaitFor(() => accepted.Select(t => window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, t))).FirstOrDefault(e => e != null),
            "text \"" + accepted[0] + "\"");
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
        public override string CatalogText() { throw new WebException("No catalog in the tests."); }
        public override Release Latest(string repo, string installer) {
            if (repo == LauncherRepo) return null;
            string version = LocalApps.Find(Demo) == null ? "1.0.0" : "1.1.0";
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
}
