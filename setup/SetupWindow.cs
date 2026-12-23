using System;
using System.Threading.Tasks;

/// <summary>One button: it installs, then opens the app.</summary>
sealed class SetupWindow : PanelWindow {
    static readonly TimeSpan ShortestInstall = TimeSpan.FromMilliseconds(1100);   // long enough to see what happens

    readonly Product product;
    bool done, firstTime;

    public SetupWindow(Product product) : base(product.Name + " Setup", product.Name, product.Offered()) {
        this.product = product;
        string refusal = product.app.Refusal(LocalApps.WindowsBuild);
        if (refusal != null) {
            SetTitle("Sorry,", "not on this PC.");
            Hint.Text = refusal;
            Action.Content = "Close";
            Action.Click += delegate { View.Close(); };
            return;
        }
        SetTitle("Rare apps,", "all in one place.");
        Action.Click += delegate { if (done) Open(); else Install(); };
        Offer();
    }

    void Offer() {
        var installed = product.Installed();
        firstTime = installed == null;
        if (installed == null) {
            Action.Content = "Install";
            Hint.Text = "Takes a few seconds. No administrator rights needed.";
        } else if (installed < product.Offered()) {
            Action.Content = "Update";
            Hint.Text = "Version " + Versions.Show(installed) + " is installed. This one is " + Versions.Show(product.Offered()) + ".";
        } else if (installed > product.Offered()) {
            Action.Content = "Install " + Versions.Show(product.Offered());   // older, or numbered again from 1.0
            Hint.Text = "Version " + Versions.Show(installed) + " is installed. This one is " + Versions.Show(product.Offered()) + ".";
        } else {
            Action.Content = "Install again";
            Hint.Text = "Version " + Versions.Show(installed) + " is already installed.";
        }
    }

    async void Install() {
        HideButtons();
        try {
            if (!await WaitUntilClosed(product.Name, product.IsOpen)) return;
            Motion.Say(Hint, "Installing…");
            StartWork();
            var shortest = Task.Delay(ShortestInstall);
            int code = await Task.Run(() => Engine.Run(product, LocalApps.Silent(product.app)));
            await shortest;
            if (code != 0) throw new InvalidOperationException("The installation did not finish (code " + code + "). Try again.");
            if (product.Installed() != product.Offered()) throw new InvalidOperationException("The installation ended, but " + product.Name + " is not there. Try again.");
            done = true;
            StopWork();
            SetTitle("All set,", "ready to open.");
            Motion.Say(Hint, firstTime ? "You will also find it on your desktop and in the Start menu." :
                "Version " + Versions.Show(product.Offered()) + " is installed.");
            ShowAction("Open " + product.Name);
        } catch (Exception e) {
            StopWork();
            Motion.Say(Hint, e.Message);
            ShowAction("Try again");
        }
    }

    void ShowAction(string label) {
        Action.Content = label;
        Motion.Show(Action, true);
        Action.Focus();
    }

    void Open() {
        try { product.Start(); }
        catch (Exception e) { Motion.Say(Hint, e.Message); return; }
        View.Close();
    }
}
