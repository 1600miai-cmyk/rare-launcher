using System.Windows.Forms;

// Stand-in app for the tests: an empty window that closes by itself. With --stubborn it refuses to close.
// With --background it works without a window, like an app near the clock.
static class RareTest {
    const int LifeMs = 60000;

    static void Main(string[] args) {
        string option = args.Length == 1 ? args[0] : "";
        var life = new Timer { Interval = LifeMs, Enabled = true };
        life.Tick += delegate { System.Environment.Exit(0); };
        if (option == "--background") {
            new Hidden();
            Application.Run();
            return;
        }
        var window = new Form { Text = "Rare Test", Width = 260, Height = 120 };
        window.FormClosing += (sender, e) => { e.Cancel = option == "--stubborn"; };
        Application.Run(window);
    }

    sealed class Hidden : NativeWindow {
        const int Close = 0x0010;
        public Hidden() { CreateHandle(new CreateParams { Caption = "Rare Test" }); }
        protected override void WndProc(ref Message message) {
            if (message.Msg == Close) Application.Exit();
            else base.WndProc(ref message);
        }
    }
}
