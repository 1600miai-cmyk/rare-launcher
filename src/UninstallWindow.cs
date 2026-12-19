using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Removes the launcher alone, or the launcher and every app it knows. Windows' settings open this window.</summary>
sealed class UninstallWindow : PanelWindow {
    static readonly TimeSpan Goodbye = TimeSpan.FromMilliseconds(1800);
    static readonly List<AppEntry> NoApp = new List<AppEntry>();

    readonly List<AppEntry> known;
    readonly Func<bool> launcherIsOpen;
    readonly Action removeLauncher;
    Action onAction, onSecond;

    public UninstallWindow(List<AppEntry> known, Func<bool> launcherIsOpen, Action removeLauncher)
        : base("Uninstall Rare Launcher", "Rare Launcher", typeof(UninstallWindow).Assembly.GetName().Version) {
        this.known = known;
        this.launcherIsOpen = launcherIsOpen;
        this.removeLauncher = removeLauncher;
        Action.Click += delegate { onAction(); };
        Second.Click += delegate { onSecond(); };
        Offer();
    }

    List<AppEntry> Installed() { return known.Where(app => LocalApps.Find(app) != null).ToList(); }

    void Offer() {
        var apps = Installed();
        SetTitle("Uninstall,", "but how much?");
        Hint.Text = apps.Count == 0 ? "No other Rare app is installed." : "Also installed: " + Names(apps) + ".";
        ShowButtons(apps.Count == 0 ? "Uninstall" : "Only the launcher", () => Remove(NoApp), apps.Count == 0 ? null : "Launcher and all apps", Ask);
    }

    void ShowButtons(string action, Action whenAction, string second, Action whenSecond) {
        onAction = whenAction;
        onSecond = whenSecond;
        Action.Content = action;
        Second.Content = second;
        Motion.Show(Action, true);
        Motion.Show(Second, second != null);
    }

    // Removing several programs deserves a second click, like in the launcher.
    void Ask() {
        Motion.Say(Hint, "This also removes " + Names(Installed()) + ".");
        Motion.Label(Second, "Confirm");
        onSecond = () => Remove(Installed());
    }

    /// <summary>One app that resists never holds the others back, nor the launcher.</summary>
    async void Remove(List<AppEntry> apps) {
        HideButtons();
        if (!await WaitUntilClosed("Rare Launcher", launcherIsOpen)) return;
        var left = new List<AppEntry>();
        string reason = null;
        foreach (var app in apps) {
            try {
                if (!await RemoveApp(app)) return;
            } catch (Exception e) {
                left.Add(app);
                reason = e.Message;
            }
        }
        if (left.Count > 0) ShowLeft(left, reason);
        else await RemoveSelf();
    }

    /// <summary>False when the person closed this window instead of the app.</summary>
    async Task<bool> RemoveApp(AppEntry app) {
        if (LocalApps.IsOpen(app)) {
            Motion.Say(Hint, "Closing " + app.name + "…");
            await Task.Run(() => LocalApps.AskToClose(app));
            if (LocalApps.IsOpen(app)) ShowButtons("Close it now", () => ForceClose(app), null, null);
            if (!await WaitUntilClosed(app.name, () => LocalApps.IsOpen(app))) return false;
        }
        Motion.Say(Hint, "Removing " + app.name + "…");
        StartWork();
        try { await Task.Run(() => LocalApps.Uninstall(app)); }
        finally { StopWork(); }
        return true;
    }

    // The person asks for it: the app may be busy, or still running without a window.
    async void ForceClose(AppEntry app) {
        Action.IsEnabled = false;
        try { await Task.Run(() => LocalApps.ForceClose(app)); }
        finally { Action.IsEnabled = true; }
    }

    void ShowLeft(List<AppEntry> left, string reason) {
        bool one = left.Count == 1;
        SetTitle("Almost done,", one ? "one app is left." : "some apps are left.");
        Motion.Say(Hint, one ? reason : Names(left) + " could not be removed.");
        ShowButtons("Try again", () => Remove(left), one ? "Finish without it" : "Finish without them", () => Remove(NoApp));
    }

    async Task RemoveSelf() {
        SetTitle("Goodbye,", "see you soon.");
        Motion.Say(Hint, "The launcher now closes and removes itself.");
        StartWork();
        await Task.Delay(Goodbye);
        string problem = null;
        try { removeLauncher(); }
        catch (Exception e) { problem = e.Message; }
        StopWork();
        if (problem == null) { View.Close(); return; }
        SetTitle("Almost done,", "only the launcher is left.");
        Motion.Say(Hint, problem);
        ShowButtons("Try again", () => Remove(NoApp), null, null);
    }

    static string Names(List<AppEntry> apps) {
        var names = apps.Select(app => app.name).ToList();
        return names.Count < 2 ? String.Concat(names) : String.Join(", ", names.Take(names.Count - 1)) + " and " + names.Last();
    }
}
