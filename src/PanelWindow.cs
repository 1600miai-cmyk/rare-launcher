using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;

/// <summary>The small window used to install and to uninstall: a title, a sentence, and buttons that give way to a progress bar.</summary>
abstract class PanelWindow {
    static readonly TimeSpan Glance = TimeSpan.FromMilliseconds(300);

    public readonly Window View;
    protected readonly TextBlock Hint;
    protected readonly Button Action, Second;
    protected bool Closed { get; private set; }
    readonly TextBlock title;
    readonly Border track, fill;
    bool working;

    protected PanelWindow(string windowTitle, string name, Version version) {
        using (var layout = Assets.Open("Panel.xaml")) View = (Window)XamlReader.Load(layout);
        title = Find<TextBlock>("Title");
        Hint = Find<TextBlock>("Hint");
        Action = Find<Button>("Action");
        Second = Find<Button>("Second");
        track = Find<Border>("Track");
        fill = Find<Border>("Fill");
        View.Title = windowTitle;
        Find<TextBlock>("ProductName").Text = name;
        Find<TextBlock>("ProductVersion").Text = Versions.Show(version);
        Chrome.Apply(View, Find<StackPanel>("WindowTools"), 60, 0);
        Find<Button>("Minimize").Click += delegate { SystemCommands.MinimizeWindow(View); };
        Find<Button>("CloseWindow").Click += delegate { View.Close(); };
        Motion.Attach(Action);
        Motion.Attach(Second);
        View.Loaded += delegate { Enter(); };
        Application.Current.SessionEnding += delegate { working = false; };   // never hold Windows back
        View.Closing += (sender, e) => { e.Cancel = working; };               // files are changing: a few seconds at most
        View.Closed += delegate { Closed = true; };
    }

    T Find<T>(string name) where T : class { return (T)View.FindName(name); }

    void Enter() {
        Motion.Rise(Find<StackPanel>("Brand"), 0, 6);
        Motion.Decode(title, Find<Canvas>("TitleLayer"));
        Motion.Rise(Hint, 300, 10);
        Motion.Rise(Find<Grid>("Bottom"), 380, 16);
        Action.Focus();
    }

    protected void SetTitle(string first, string second) {
        var lines = title.Inlines.OfType<Run>().ToList();
        lines[0].Text = first;
        lines[1].Text = second;
        if (!View.IsLoaded) return;
        title.UpdateLayout();
        Motion.Decode(title, Find<Canvas>("TitleLayer"));
    }

    protected void HideButtons() {
        Motion.Show(Action, false);
        Motion.Show(Second, false);
    }

    /// <summary>From here to StopWork the window cannot be closed.</summary>
    protected void StartWork() {
        working = true;
        HideButtons();
        Motion.Show(track, true);
        track.UpdateLayout();
        Motion.Sweep(fill, track.ActualWidth);
    }

    /// <summary>False when the person closed this window instead of the app.</summary>
    protected async Task<bool> WaitUntilClosed(string name, Func<bool> isOpen) {
        while (!Closed && await Task.Run(isOpen)) {
            Motion.Say(Hint, name + " is open. Close it to continue.");
            await Task.Delay(Glance);
        }
        return !Closed;
    }

    protected void StopWork() {
        working = false;
        Motion.Fill(fill, 0);
        Motion.Show(track, false);
    }
}
