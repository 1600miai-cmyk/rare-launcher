using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

/// <summary>
/// A line whose letters flicker, then settle from left to right.
/// Timings come from designbookmark.com/motion/scramble-text. Each letter keeps its final place,
/// so the line stays still even without a monospace font.
/// </summary>
sealed class Scramble : FrameworkElement {
    const string Glyphs = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789#%&*+=/<>";
    const double Flicker = .055, FirstLetter = .18, NextLetter = .035, Luck = .28, Tolerance = 1.08;
    const string NarrowGlyph = "l";
    const int FrameMs = 16;

    public Brush Settled = Brushes.White, Unsettled = Grey(0x6B);
    public bool ShowsCaret = true;
    public event Action Finished = delegate { };
    static readonly Random Chance = new Random();

    sealed class Cell {
        public char Final, Shown = ' ';
        public string Fitting = Glyphs;
        public double SettlesAt, NextGlyphAt, Left, Width;
        public bool Done;
    }

    readonly string text;
    readonly List<Cell> cells;
    readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(FrameMs) };
    readonly Stopwatch watch = new Stopwatch();
    readonly Dictionary<char, FormattedText> settledInk = new Dictionary<char, FormattedText>(), unsettledInk = new Dictionary<char, FormattedText>();
    double clock;

    /// <summary>The wait keeps the letters flickering longer, for a line that settles after another one.</summary>
    public Scramble(double wait, string text) {
        this.text = text;
        cells = text.Select((letter, i) => new Cell {
            Final = letter, SettlesAt = wait + FirstLetter + i * NextLetter + Chance.NextDouble() * Luck
        }).ToList();
        timer.Tick += delegate {
            double elapsed = watch.Elapsed.TotalSeconds;
            watch.Restart();
            Advance(elapsed);
        };
        Loaded += delegate { watch.Restart(); timer.Start(); };
        Unloaded += delegate { timer.Stop(); };
    }

    /// <summary>How long a text takes before its last letters start to settle.</summary>
    public static double TimeFor(string text) { return text.Length * NextLetter; }

    public string Shown { get { return new string(cells.Select(c => c.Shown).ToArray()); } }

    public void Advance(double seconds) {
        clock += seconds;
        foreach (var cell in cells.Where(c => !c.Done)) {
            if (clock >= cell.SettlesAt) {
                cell.Done = true;
                cell.Shown = cell.Final;
            } else if (cell.Final != ' ' && clock >= cell.NextGlyphAt) {
                cell.Shown = cell.Fitting[Chance.Next(cell.Fitting.Length)];
                cell.NextGlyphAt = clock + Flicker;
            }
        }
        InvalidateVisual();
        if (cells.Any(c => !c.Done)) return;
        timer.Stop();
        Finished();
    }

    // ---- Drawing

    FormattedText Ink(string letters, Brush brush) {
        var face = new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        return new FormattedText(letters, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face,
            TextElement.GetFontSize(this), brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    // The same few letters come back at every frame.
    FormattedText Letter(char letter, bool settled) {
        var known = settled ? settledInk : unsettledInk;
        FormattedText ink;
        if (!known.TryGetValue(letter, out ink)) known[letter] = ink = Ink(letter.ToString(), settled ? Settled : Unsettled);
        return ink;
    }

    double CaretWidth { get { return TextElement.GetFontSize(this) * .5; } }

    protected override Size MeasureOverride(Size available) {
        double left = 0;
        for (int i = 0; i < cells.Count; i++) {
            var cell = cells[i];
            double right = Ink(text.Substring(0, i + 1), Settled).WidthIncludingTrailingWhitespace;
            cell.Left = left;
            cell.Width = right - left;
            left = right;
            // Only letters that fit the place of the final one, so neighbours never overlap.
            cell.Fitting = String.Concat(Glyphs.Where(g => Letter(g, false).Width <= cell.Width * Tolerance));
            if (cell.Fitting.Length == 0) cell.Fitting = NarrowGlyph;
        }
        return new Size(left + CaretWidth * 1.3, Letter('A', false).Height);
    }

    protected override void OnRender(DrawingContext drawing) {
        foreach (var cell in cells) {
            var ink = Letter(cell.Shown, cell.Done);
            double centered = cell.Done ? 0 : (cell.Width - ink.WidthIncludingTrailingWhitespace) / 2;
            drawing.DrawText(ink, new Point(cell.Left + centered, 0));
        }
        if (!ShowsCaret) return;
        double end = cells.Count == 0 ? 0 : cells.Last().Left + cells.Last().Width;
        double height = ActualHeight * .86;
        drawing.DrawRoundedRectangle(Settled, null, new Rect(end + CaretWidth * .2, (ActualHeight - height) / 2, CaretWidth, height), 2, 2);
    }

    public static Brush Grey(byte grey) {
        var brush = new SolidColorBrush(Color.FromRgb(grey, grey, grey));
        brush.Freeze();
        return brush;
    }
}
