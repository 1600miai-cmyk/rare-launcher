using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

/// <summary>A thin bar with a name. Its apps stay hidden until it is clicked.</summary>
sealed class Section {
    readonly string name;
    readonly List<AppRow> rows;
    readonly ToggleButton bar;
    readonly StackPanel content = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
    readonly Border fold = new Border { Visibility = Visibility.Collapsed, ClipToBounds = true };

    public readonly StackPanel View = new StackPanel();

    public Section(string name, List<AppRow> rows) {
        this.name = name;
        this.rows = rows;
        bar = new ToggleButton { Style = (Style)Application.Current.FindResource("SectionBar") };
        foreach (var row in rows) {
            row.Changed += Summarize;
            content.Children.Add(row.View);
        }
        View.Children.Add(bar);
        fold.Child = content;
        View.Children.Add(fold);
        bar.Checked += delegate { Fold(true); };
        bar.Unchecked += delegate { Fold(false); };
        Summarize();
    }

    void Fold(bool open) {
        bar.ApplyTemplate();
        Motion.Flip((FrameworkElement)bar.Template.FindName("Arrow", bar), open);
        if (open) for (int i = 0; i < rows.Count; i++) Motion.Rise(rows[i].View, 60 * i, 14);
        Motion.Unfold(fold, open, View.BringIntoView);
    }

    // An update inside a closed section must not go unnoticed.
    void Summarize() {
        string text = rows.Any(r => r.HasUpdate) ? name + " · Update available" : name;
        bar.Content = text;
        AutomationProperties.SetName(bar, text);
    }
}
