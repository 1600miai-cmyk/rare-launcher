using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Removes the launcher alone, or the launcher and every app it knows. Windows' settings open this window.</summary>
sealed class UninstallWindow : PanelWindow {
    static readonly TimeSpan Goodbye = TimeSpan.FromMilliseconds(1800);

    readonly List<AppEntry> known;
    readonly Func<bool> launcherIsOpen;
    readonly Action removeLauncher;
    bool confirming;

    public UninstallWindow(List<AppEntry> known, Func<bool> launcherIsOpen, Action removeLauncher)
        : base("Uninstall Rare Launcher", "Rare Launcher", typeof(UninstallWindow).Assembly.GetName().Version) {
        this.known = known;
        this.launcherIsOpen = launcherIsOpen;
        this.removeLauncher = removeLauncher;
        SetTitle("Uninstall,", "but how much?");
        Action.Click += delegate { Remove(new List<AppEntry>()); };
        Second.Click += delegate { if (confirming) Remove(Installed()); else Ask(); };
        Offer(null);
    }

    List<AppEntry> Installed() { return known.Where(app => LocalApps.Find(app) != null).ToList(); }

    void Offer(string problem) {
        var apps = Installed();
        confirming = false;
        Motion.Say(Hint, problem ?? (apps.Count == 0 ? "No other Rare app is installed." : "Also installed: " + Names(apps) + "."));
        Action.Content = apps.Count == 0 ? "Uninstall" : "Only the launcher";
        Second.Content = "Launcher and all apps";
        Motion.Show(Action, true);
        Motion.Show(Second, apps.Count > 0);
    }

    // Removing several programs deserves a second click, like in the launcher.
    void Ask() {
        confirming = true;
        Motion.Say(Hint, "This also removes " + Names(Installed()) + ".");
        Motion.Label(Second, "Confirm");
    }

    async void Remove(List<AppEntry> apps) {
        HideButtons();
        try {
            if (!await WaitUntilClosed("Rare Launcher", launcherIsOpen)) return;
            StartWork();
            foreach (var app in apps) {
                Motion.Say(Hint, "Removing " + app.name + "…");
                await Task.Run(() => LocalApps.Uninstall(app));
            }
            SetTitle("Goodbye,", "see you soon.");
            Motion.Say(Hint, "The launcher now closes and removes itself.");
            await Task.Delay(Goodbye);
            removeLauncher();
            StopWork();
            View.Close();
        } catch (Exception e) {
            StopWork();
            SetTitle("Uninstall,", "but how much?");
            Offer(e.Message);
        }
    }

    static string Names(List<AppEntry> apps) {
        var names = apps.Select(app => app.name).ToList();
        return names.Count < 2 ? String.Concat(names) : String.Join(", ", names.Take(names.Count - 1)) + " and " + names.Last();
    }
}
