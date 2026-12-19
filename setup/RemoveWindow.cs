using System;
using System.Threading.Tasks;

/// <summary>Windows' settings open this window to remove one app.</summary>
sealed class RemoveWindow : PanelWindow {
    static readonly TimeSpan Goodbye = TimeSpan.FromMilliseconds(1800);
    readonly Product product;

    public RemoveWindow(Product product) : base("Uninstall " + product.Name, product.Name, product.Offered()) {
        this.product = product;
        SetTitle("Uninstall,", "are you sure?");
        Hint.Text = "This removes " + product.Name + " from this PC.";
        Action.Content = "Uninstall";
        Action.Click += delegate { Remove(); };
    }

    async void Remove() {
        HideButtons();
        try {
            if (!await WaitUntilClosed(product.Name, product.IsOpen)) return;
            Motion.Say(Hint, "Removing " + product.Name + "…");
            StartWork();
            await Task.Run(() => Remover.Run(product));
            StopWork();
            SetTitle("Goodbye,", "see you soon.");
            Motion.Say(Hint, product.Name + " is removed.");
            await Task.Delay(Goodbye);
            View.Close();
        } catch (Exception e) {
            StopWork();
            Motion.Say(Hint, e.Message);
            Action.Content = "Try again";
            Motion.Show(Action, true);
        }
    }
}
