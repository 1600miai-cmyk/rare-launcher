using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Shell;

sealed class MainWindow {
    static readonly Version Current = typeof(MainWindow).Assembly.GetName().Version;

    public readonly Window View;
    readonly GitHub github;
    readonly Button check, updateLauncher;
    readonly TextBlock hint;
    readonly StackPanel list;
    List<AppRow> rows = new List<AppRow>();
    string shownApps;
    Release launcherRelease;
    CancellationTokenSource launcherDownload;
    bool checking, offline;

    public MainWindow(GitHub github, List<AppEntry> apps) {
        this.github = github;
        using (var layout = Assets.Open("Window.xaml")) View = (Window)XamlReader.Load(layout);
        check = Find<Button>("Check");
        updateLauncher = Find<Button>("UpdateLauncher");
        hint = Find<TextBlock>("HeroHint");
        list = Find<StackPanel>("Apps");
        SetupTitleBar();
        SetupInfo();
        Motion.Attach(check);
        Motion.Attach(updateLauncher);
        check.Click += delegate { CheckAll(); };
        updateLauncher.Click += delegate { UpdateLauncher(); };
        ShowApps(apps);
        View.Loaded += delegate { Enter(); CheckAll(); };
        View.Activated += delegate { foreach (var row in rows) row.Refresh(); };
        View.Closed += delegate {
            if (launcherDownload != null) launcherDownload.Cancel();
            foreach (var row in rows) row.CancelDownload();
        };
    }

    T Find<T>(string name) where T : class { return (T)View.FindName(name); }

    void Enter() {
        Motion.Rise(Find<StackPanel>("Brand"), 0, false);
        Motion.Rise(Find<StackPanel>("Actions"), 80, false);
        Motion.Rise(Find<TextBlock>("HeroTitle"), 0, true);
        Motion.Rise(hint, 160, true);
        RiseRows();
    }

    void RiseRows() {
        for (int i = 0; i < rows.Count; i++) Motion.Rise(rows[i].View, 240 + 80 * i, false);
    }

    void ShowApps(List<AppEntry> apps) {
        string key = new JavaScriptSerializer().Serialize(apps);
        if (key == shownApps) return;
        shownApps = key;
        rows = apps.Select(app => new AppRow(app, github)).ToList();
        list.Children.Clear();
        foreach (var row in rows) {
            row.Changed += Summarize;
            list.Children.Add(row.View);
        }
        Summarize();
        if (View.IsLoaded) RiseRows();
    }

    void Summarize() {
        updateLauncher.IsEnabled = launcherDownload == null && !rows.Any(r => r.Busy);
        if (launcherDownload != null) return;   // the launcher's own progress is on screen
        int updates = rows.Count(r => r.HasUpdate);
        hint.Text = checking ? "Checking for updates…" :
            offline ? "GitHub cannot be reached. Installed apps still work." :
            updates > 0 ? updates + (updates == 1 ? " update available." : " updates available.") :
            "Pick an app. It installs in one click.";
    }

    async void CheckAll() {
        if (checking || launcherDownload != null) return;
        checking = true;
        check.IsEnabled = false;
        Summarize();
        try {
            await RefreshCatalog();
            var launcher = CheckLauncher();
            var answers = await Task.WhenAll(rows.Select(r => r.Check()));
            await launcher;
            offline = answers.All(reached => !reached);
        } finally {
            checking = false;
            check.IsEnabled = true;
            Summarize();
        }
    }

    async Task RefreshCatalog() {
        try {
            string json = await Task.Run(() => github.CatalogText());
            var apps = Catalog.Parse(json);
            if (rows.Any(r => r.Busy)) return;   // never replace a row in the middle of its work
            Catalog.Save(json);
            ShowApps(apps);
        } catch (Exception) {
            // The list already on screen stays, and each app reports its own connection problem.
        }
    }

    async Task CheckLauncher() {
        try {
            var latest = await Task.Run(() => github.Latest(GitHub.LauncherRepo, GitHub.LauncherInstaller));
            launcherRelease = latest != null && latest.Version > Current ? latest : null;
        } catch (Exception) {
            launcherRelease = null;   // the apps already say when GitHub is out of reach
        }
        ResetLauncherButton();
    }

    void ResetLauncherButton() {
        updateLauncher.Content = "Update launcher";
        updateLauncher.ToolTip = launcherRelease == null ? null :
            "Version " + Versions.Show(launcherRelease.Version) + ". The launcher restarts by itself.";
        updateLauncher.Visibility = launcherRelease == null ? Visibility.Collapsed : Visibility.Visible;
    }

    async void UpdateLauncher() {
        var wanted = launcherRelease;
        if (wanted == null || checking || launcherDownload != null || rows.Any(r => r.Busy)) return;
        launcherDownload = new CancellationTokenSource();
        var token = launcherDownload.Token;
        list.IsEnabled = check.IsEnabled = updateLauncher.IsEnabled = false;
        hint.Text = "Updating the launcher. It restarts by itself.";
        string problem;
        try {
            var progress = new Progress<int>(percent => { if (launcherDownload != null) updateLauncher.Content = "Downloading " + percent + " %"; });
            using (var setup = await Task.Run(() => github.Download(wanted, progress, token))) {
                token.ThrowIfCancellationRequested();
                LocalApps.UpdateLauncher(setup);
            }
            View.Close();
            return;
        } catch (Exception e) {
            problem = AppRow.Explain(e);
        }
        launcherDownload.Dispose();
        launcherDownload = null;
        list.IsEnabled = check.IsEnabled = true;
        ResetLauncherButton();
        Summarize();
        hint.Text = "The launcher was not updated. " + problem;
    }

    void SetupInfo() {
        var info = Find<ToggleButton>("Info");
        var panel = Find<Popup>("InfoPanel");
        WindowChrome.SetIsHitTestVisibleInChrome(info, true);
        Find<TextBlock>("InfoVersion").Text = "Version " + Versions.Show(Current);
        panel.Opened += delegate { Motion.Reveal(Find<Border>("InfoCard")); };
        View.Deactivated += delegate { panel.IsOpen = false; };
        View.PreviewKeyDown += (sender, e) => {
            if (!panel.IsOpen || e.Key != Key.Escape) return;
            panel.IsOpen = false;
            e.Handled = true;
        };
        Find<Button>("OpenGitHub").Click += delegate {
            panel.IsOpen = false;
            using (Process.Start("https://github.com/" + GitHub.Owner + "?tab=repositories")) { }
        };
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    void SetupTitleBar() {
        var chrome = new WindowChrome {
            CaptionHeight = 72, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8), UseAeroCaptionButtons = false
        };
        WindowChrome.SetWindowChrome(View, chrome);
        WindowChrome.SetIsHitTestVisibleInChrome(Find<StackPanel>("WindowTools"), true);
        View.SourceInitialized += delegate {
            const int cornerPreference = 33, borderColor = 34;
            int round = 2, edge = 0x00292929;
            var handle = new WindowInteropHelper(View).Handle;
            if (DwmSetWindowAttribute(handle, cornerPreference, ref round, sizeof(int)) < 0) return;
            chrome.GlassFrameThickness = new Thickness(1);   // lets Windows 11 round the window itself
            DwmSetWindowAttribute(handle, borderColor, ref edge, sizeof(int));
        };
        Find<Button>("Minimize").Click += delegate { SystemCommands.MinimizeWindow(View); };
        Find<Button>("CloseWindow").Click += delegate { View.Close(); };
        Find<Button>("Maximize").Click += delegate {
            if (View.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(View);
            else SystemCommands.MaximizeWindow(View);
        };
        View.StateChanged += delegate { ShowWindowState(View.WindowState == WindowState.Maximized); };
    }

    void ShowWindowState(bool full) {
        var frame = Find<Border>("WindowFrame");
        var maximize = Find<Button>("Maximize");
        frame.CornerRadius = new CornerRadius(full ? 0 : 8);
        frame.BorderThickness = new Thickness(full ? 0 : 1);
        frame.Padding = new Thickness(full ? 7 : 0);   // a maximized window overflows the screen by its resize border
        maximize.Content = full ? "\uE923" : "\uE922";
        maximize.ToolTip = full ? "Restore" : "Maximize";
    }
}
