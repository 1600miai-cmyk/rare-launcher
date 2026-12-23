using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>One app on screen: what is installed, what GitHub offers, and the buttons between the two.</summary>
sealed class AppRow {
    const int IconPixels = 128;
    static readonly TimeSpan ConfirmDelay = TimeSpan.FromSeconds(4);

    readonly AppEntry app;
    readonly GitHub github;
    readonly TextBlock status;
    readonly Border track, fill;
    readonly Button install, update, open, uninstall, cancel;
    readonly DispatcherTimer confirm = new DispatcherTimer { Interval = ConfirmDelay };
    InstalledApp installed;
    Release release;
    CancellationTokenSource download;
    string problem;
    bool confirming, checking, working, sweeping;

    public readonly Border View;
    public string Id { get { return app.id; } }
    public string Section { get { return app.section; } }
    public bool Busy { get; private set; }
    /// <summary>The published version is the right one, even when its number is lower: every app went back to 1.0.</summary>
    public bool HasUpdate { get { return installed != null && release != null && release.Version != installed.Version; } }
    public bool IsInstalled { get { return installed != null; } }
    public event Action Changed = delegate { };

    public AppRow(AppEntry app, GitHub github) {
        this.app = app;
        this.github = github;
        using (var layout = Assets.Open("Row.xaml")) View = (Border)XamlReader.Load(layout);
        Find<TextBlock>("AppName").Text = app.name;
        status = Find<TextBlock>("Status");
        track = Find<Border>("Track");
        fill = Find<Border>("Fill");
        install = Setup("Install", Download);
        update = Setup("Update", Download);
        open = Setup("Open", Open);
        uninstall = Setup("Uninstall", Uninstall);
        cancel = Setup("Cancel", CancelDownload);
        confirm.Tick += delegate { StopConfirming(); Refresh(); };
        Motion.AttachCard(View, Find<Image>("Icon"));
        ShowIcon();
        Refresh();
    }

    T Find<T>(string name) where T : class { return (T)View.FindName(name); }

    Button Setup(string name, Action action) {
        var button = Find<Button>(name);
        System.Windows.Automation.AutomationProperties.SetName(button, name + " " + app.name);
        Motion.Attach(button);
        button.Click += delegate { action(); };
        return button;
    }

    async void ShowIcon() {
        try {
            var bundled = Assets.Open("icons/" + app.id + ".png");
            using (var stream = bundled ?? new MemoryStream(await Task.Run(() => github.Icon(app)))) {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = IconPixels;
                image.StreamSource = stream;
                image.EndInit();
                Find<Image>("Icon").Source = image;
            }
        } catch (Exception) {
            // Decoders throw many different types. The row stays fully usable without its picture.
        }
    }

    /// <summary>Asks GitHub for the latest version. Returns false when GitHub cannot be reached.</summary>
    public async Task<bool> Check() {
        if (Busy || checking) return true;
        checking = true;
        problem = null;
        Refresh();
        bool reached = true;
        string answer = null;
        try {
            release = await Task.Run(() => github.Latest(app.repo, app.installer));
            if (release == null) answer = "Not published yet.";
        } catch (Exception e) {
            var web = e as WebException;
            reached = web == null || web.Response != null;   // a refusal is still an answer
            answer = Explain(e);
        }
        checking = false;
        if (!Busy) problem = answer;   // a download started meanwhile has its own message
        Refresh();
        return reached;
    }

    public static string Explain(Exception e) {
        var web = e as WebException;
        if (web == null) return e.Message;
        var response = web.Response as HttpWebResponse;
        if (response != null && (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429))
            return "GitHub is limiting requests. Try again in an hour.";
        return "GitHub cannot be reached. Check your connection.";
    }

    /// <summary>Re-reads what is installed, so apps installed or removed elsewhere show up too.</summary>
    public void Refresh() {
        bool idle = !Busy;
        if (idle) {
            installed = LocalApps.Find(app);
            Motion.Say(status, Describe());
        }
        install.IsEnabled = release != null;
        Motion.Show(install, idle && installed == null);
        Motion.Show(update, idle && HasUpdate);
        Motion.Show(open, idle && installed != null);
        Motion.Show(uninstall, idle && installed != null);
        Motion.Show(cancel, download != null);
        ShowProgress();
        Changed();
    }

    // The bar follows the download, then sweeps while the installer works without giving a percentage.
    void ShowProgress() {
        if (Busy != working) {
            working = Busy;
            Motion.Unfold(Find<Border>("TrackSpace"), working, null);
        }
        bool sweep = working && download == null;
        if (sweep && !sweeping) Motion.Sweep(fill, track.ActualWidth);
        if (sweeping && !sweep) Motion.Fill(fill, 0);   // otherwise it would go on unseen
        sweeping = sweep;
    }

    // "97 MB", or "0.3 MB" for the smallest apps.
    static string Megabytes(long bytes) {
        double size = bytes / 1000000.0;
        return size.ToString(size < 1 ? "0.0" : "0", CultureInfo.InvariantCulture) + " MB";
    }

    string Describe() {
        if (confirming) return "Remove " + app.name + " from this PC?";
        string current = installed == null ? "" : "Version " + Versions.Show(installed.Version) + " · ";
        if (problem != null) return current + problem;
        if (release == null) return current + (checking ? "Checking GitHub…" : "Not checked yet");
        string offer = Versions.Show(release.Version) + " · " + Megabytes(release.Size);
        if (installed == null) return "Version " + offer;
        return current + (HasUpdate ? "Update to " + offer : "Up to date");
    }

    async void Download() {
        var wanted = release;
        if (Busy || wanted == null) return;
        problem = app.Refusal(LocalApps.WindowsBuild);
        if (problem != null) { Refresh(); return; }   // said before the download, not after
        string verb = installed == null ? "Installing…" : "Updating…";
        Busy = true;
        problem = null;
        StopConfirming();
        download = new CancellationTokenSource();
        var token = download.Token;
        Motion.Say(status, "Starting download…");
        Refresh();
        Progress(0);
        try {
            var progress = new Progress<int>(percent => {
                if (download == null || token.IsCancellationRequested) return;
                Progress(percent);
                status.Text = percent == 100 ? "Verifying…" : "Downloading " + percent + " %";
            });
            using (var setup = await Task.Run(() => github.Download(wanted, progress, token))) {
                token.ThrowIfCancellationRequested();
                EndDownload();   // the installer takes over: from here it must not be interrupted
                Motion.Say(status, verb);
                Refresh();
                await Task.Run(() => LocalApps.Install(app, wanted, setup));
            }
            Motion.Pop(Find<Image>("Icon"));
        } catch (OperationCanceledException) {
            problem = "Download cancelled.";
        } catch (Exception e) {
            problem = Explain(e);
        } finally {
            EndDownload();
            Busy = false;
            Refresh();
        }
    }

    void EndDownload() {
        if (download == null) return;
        download.Dispose();
        download = null;
    }

    void Progress(int percent) {
        track.UpdateLayout();
        Motion.Fill(fill, track.ActualWidth * percent / 100);
    }

    void Open() {
        StopConfirming();
        problem = null;
        try { LocalApps.Open(installed); }
        catch (Exception e) { problem = Explain(e); }
        Refresh();
    }

    // The first click asks, the second one removes. The question goes away by itself.
    async void Uninstall() {
        if (Busy) return;
        if (!confirming) {
            confirming = true;
            Motion.Label(uninstall, "Confirm");
            confirm.Start();
            Refresh();
            return;
        }
        Busy = true;
        problem = null;
        StopConfirming();
        Motion.Say(status, "Removing…");
        Refresh();
        try { await Task.Run(() => LocalApps.Uninstall(app)); }
        catch (Exception e) { problem = Explain(e); }
        Busy = false;
        Refresh();
    }

    void StopConfirming() {
        confirm.Stop();
        confirming = false;
        Motion.Label(uninstall, "Uninstall");
    }

    public void CancelDownload() { if (download != null) download.Cancel(); }
}
