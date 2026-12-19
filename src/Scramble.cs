using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

/// <summary>
/// A line whose letters flicker, then settle from left to right, one phrase after another.
/// Timings come from designbookmark.com/motion/scramble-text. Each letter keeps its final place,
/// so the line stays still even without a monospace font.
/// </summary>
sealed class Scramble : FrameworkElement {
    const string Glyphs = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789#%&*+=/<>";
    const double Hold = 2.6, Flicker = .055, FirstLetter = .18, NextLetter = .035, Luck = .28, BlinksPerSecond = 1.8, Tolerance = 1.08;
    const char NarrowGlyph = 'l';
    const int BusyMs = 16, CalmMs = 100;

    public Brush Settled = Brushes.White, Unsettled = Grey(0x6B);
    public bool ShowsCaret = true;
    public event Action Finished = delegate { };
    static readonly Random Chance = new Random();

    sealed class Cell {
        public char? Final;
        public char Shown;
        public double SettlesAt, NextGlyphAt, Left, Width;
        public bool Done;
    }

    readonly string[] phrases;
    readonly double wait;
    readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render);
    readonly Stopwatch watch = new Stopwatch();
    List<Cell> cells = new List<Cell>();
    int phrase;
    Dictionary<char, double> glyphWidths;
    double clock, hold;
    bool running;

    public Scramble(params string[] phrases) : this(0, phrases) { }

    /// <summary>The wait keeps the letters flickering longer, for a line that settles after another one.</summary>
    public Scramble(double wait, params string[] phrases) {
        if (phrases == null || phrases.Length == 0) throw new ArgumentException("At least one phrase is needed.", "phrases");
        this.phrases = phrases;
        this.wait = wait;
        timer.Tick += delegate {
            double elapsed = watch.Elapsed.TotalSeconds;
            watch.Restart();
            Advance(elapsed);
            timer.Interval = TimeSpan.FromMilliseconds(running ? BusyMs : CalmMs);
        };
        Loaded += delegate { Start(); };
        Unloaded += delegate { timer.Stop(); };
        MouseEnter += delegate { if (!running && timer.IsEnabled) Decode(); };
        Decode();
    }

    /// <summary>How long a text takes before its last letters start to settle.</summary>
    public static double TimeFor(string text) { return text.Length * NextLetter; }

    public string Phrase { get { return phrases[phrase]; } }
    public string Shown { get { return new string(cells.Select(c => c.Shown).ToArray()); } }

    // With Windows animations off, the first phrase is simply there.
    void Start() {
        if (!SystemParameters.ClientAreaAnimation) { if (running) Advance(wait + FirstLetter + NextLetter * cells.Count + Luck); return; }
        watch.Restart();
        timer.Interval = TimeSpan.FromMilliseconds(BusyMs);
        timer.Start();
    }

    // A longer phrase before this one scrambles away at its end.
    void Decode() {
        string text = Phrase;
        var old = cells;
        cells = Enumerable.Range(0, Math.Max(text.Length, old.Count)).Select(i => new Cell {
            Final = i < text.Length ? text[i] : (char?)null,
            Shown = ' ',
            SettlesAt = clock + wait + FirstLetter + i * NextLetter + Chance.NextDouble() * Luck
        }).ToList();
        running = true;
        InvalidateMeasure();
    }

    public void Advance(double seconds) {
        clock += seconds;
        if (!running) {
            hold -= seconds;
            if (hold <= 0 && phrases.Length > 1) {
                phrase = (phrase + 1) % phrases.Length;
                Decode();
            }
        }
        if (running) Flick();
        InvalidateVisual();
    }

    void Flick() {
        foreach (var cell in cells.Where(c => !c.Done)) {
            if (clock >= cell.SettlesAt) {
                cell.Done = true;
                if (cell.Final != null) cell.Shown = cell.Final.Value;
            } else if (cell.Final != ' ' && clock >= cell.NextGlyphAt) {
                cell.Shown = GlyphFor(cell);
                cell.NextGlyphAt = clock + Flicker;
            }
        }
        cells = cells.Where(c => !c.Done || c.Final != null).ToList();
        if (cells.Any(c => !c.Done)) return;
        running = false;
        hold = Hold;
        Finished();
    }

    // Only letters that fit the place of the final one, so neighbours never overlap.
    char GlyphFor(Cell cell) {
        string fitting = glyphWidths == null ? Glyphs : new string(Glyphs.Where(g => glyphWidths[g] <= cell.Width * Tolerance).ToArray());
        return fitting.Length == 0 ? NarrowGlyph : fitting[Chance.Next(fitting.Length)];
    }

    // ---- Drawing

    FormattedText Ink(string text, Brush brush) {
        var face = new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face,
            TextElement.GetFontSize(this), brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    double WidthOf(string text) { return Ink(text, Settled).WidthIncludingTrailingWhitespace; }

    double CaretWidth { get { return TextElement.GetFontSize(this) * .5; } }

    // Room for the longest phrase, so nothing around the line ever moves.
    protected override Size MeasureOverride(Size available) {
        glyphWidths = Glyphs.ToDictionary(g => g, g => WidthOf(g.ToString()));
        double left = 0, spare = WidthOf("n");
        for (int i = 0; i < cells.Count; i++) {
            double right = i < Phrase.Length ? WidthOf(Phrase.Substring(0, i + 1)) : left + spare;
            cells[i].Left = left;
            cells[i].Width = right - left;
            left = right;
        }
        double width = phrases.Max(p => WidthOf(p)) + CaretWidth * 1.3;
        return new Size(Math.Min(width, available.Width), Ink("A", Settled).Height);
    }

    protected override void OnRender(DrawingContext drawing) {
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // the mouse also counts between letters
        foreach (var cell in cells) {
            var ink = Ink(cell.Shown.ToString(), cell.Done ? Settled : Unsettled);
            double centered = cell.Done ? 0 : (cell.Width - ink.WidthIncludingTrailingWhitespace) / 2;
            drawing.DrawText(ink, new Point(cell.Left + centered, 0));
        }
        if (!ShowsCaret || !running && clock * BlinksPerSecond % 2 >= 1) return;
        double end = cells.Count == 0 ? 0 : cells[cells.Count - 1].Left + cells[cells.Count - 1].Width;
        double height = ActualHeight * .86;
        drawing.DrawRoundedRectangle(Settled, null, new Rect(end + CaretWidth * .2, (ActualHeight - height) / 2, CaretWidth, height), 2, 2);
    }

    public static Brush Grey(byte grey) {
        var brush = new SolidColorBrush(Color.FromRgb(grey, grey, grey));
        brush.Freeze();
        return brush;
    }

    // ---- Screen readers hear the real phrase, never the flicker

    protected override AutomationPeer OnCreateAutomationPeer() { return new Reader(this); }

    sealed class Reader : FrameworkElementAutomationPeer {
        public Reader(Scramble owner) : base(owner) { }
        protected override string GetNameCore() { return ((Scramble)Owner).Phrase; }
        protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Text; }
    }
}
