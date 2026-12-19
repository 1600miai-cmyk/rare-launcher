using System.Windows.Forms;

// Stand-in app for the tests: an empty window that closes by itself. With --stubborn it refuses to close.
static class RareTest {
    const int LifeMs = 60000;

    static void Main(string[] args) {
        bool stubborn = args.Length == 1 && args[0] == "--stubborn";
        var window = new Form { Text = "Rare Test", Width = 260, Height = 120 };
        var life = new Timer { Interval = LifeMs, Enabled = true };
        life.Tick += delegate { System.Environment.Exit(0); };
        window.FormClosing += (sender, e) => { e.Cancel = stubborn; };
        Application.Run(window);
    }
}
