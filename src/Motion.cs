using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

/// <summary>Every movement of the launcher. Nothing moves when Windows animations are off.</summary>
static class Motion {
    const int HoverMs = 200, SweepMs = 1100, PulseMs = 700;
    const double PressedSize = .96, LiftedIcon = 1.07, SweepShare = .3;

    static readonly Spring Arrive = new Spring(520, .12);
    static readonly Spring Settle = new Spring(380, 0);
    static readonly Spring Quick = new Spring(140, 0);
    static readonly Spring Bouncy = new Spring(380, .4);

    static bool Enabled { get { return SystemParameters.ClientAreaAnimation; } }

    static DoubleAnimationUsingKeyFrames Along(Spring spring, double from, double to, int delay) {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        var start = TimeSpan.FromMilliseconds(delay);
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
        if (delay > 0) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, start));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, start + spring.Duration, spring));
        return animation;
    }

    /// <summary>Leaves from wherever the value is now, so a movement can change its mind halfway.</summary>
    static void Glide(IAnimatable target, DependencyProperty property, double to, Spring spring) {
        var holder = (DependencyObject)target;
        double from = (double)holder.GetValue(property);
        holder.SetValue(property, to);
        target.BeginAnimation(property, Enabled && from != to ? Along(spring, from, to, 0) : null);
    }

    static ScaleTransform ScaleOf(FrameworkElement element) {
        var scale = element.RenderTransform as ScaleTransform;
        if (scale != null && !scale.IsFrozen) return scale;
        scale = new ScaleTransform();
        element.RenderTransformOrigin = new Point(.5, .5);
        element.RenderTransform = scale;
        return scale;
    }

    static void Resize(FrameworkElement element, double size, Spring spring) {
        var scale = ScaleOf(element);
        Glide(scale, ScaleTransform.ScaleXProperty, size, spring);
        Glide(scale, ScaleTransform.ScaleYProperty, size, spring);
    }

    static void Grow(FrameworkElement element, double from, Spring spring) {
        var scale = ScaleOf(element);
        double rest = (double)scale.GetAnimationBaseValue(ScaleTransform.ScaleXProperty);   // larger under the mouse
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Along(spring, from * rest, rest, 0));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Along(spring, from * rest, rest, 0));
    }

    // ---- Arrivals

    public static void Rise(FrameworkElement element, int delay, double distance) {
        if (!Enabled) return;
        var offset = new TranslateTransform();
        element.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.YProperty, Along(Arrive, distance, 0, delay));
        element.BeginAnimation(UIElement.OpacityProperty, Along(Settle, 0, 1, delay));
    }

    /// <summary>
    /// The title decodes letter by letter, as one long line. Moving copies of its lines sit in the layer above,
    /// at the exact place of the real ones. The real title takes over at the end, and is what screen readers read.
    /// </summary>
    public static void Decode(TextBlock title, Canvas layer) {
        if (!Enabled) return;
        layer.Children.Clear();   // the title changed before it had finished decoding
        var runs = title.Inlines.OfType<Run>().ToList();
        double wait = 0;
        int left = runs.Count;
        foreach (var run in runs) {
            var place = run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            bool bright = ((SolidColorBrush)run.Foreground).Color == Colors.White;
            var line = new Scramble(wait, run.Text) {
                Settled = run.Foreground, Unsettled = Scramble.Grey(bright ? (byte)0x6B : (byte)0x3A), ShowsCaret = run == runs.Last()
            };
            TextElement.SetFontSize(line, title.FontSize);
            Canvas.SetLeft(line, place.Left);
            Canvas.SetTop(line, place.Top);
            line.Finished += delegate {
                if (--left > 0) return;
                title.Opacity = 1;
                layer.Children.Clear();
            };
            layer.Children.Add(line);
            wait += Scramble.TimeFor(run.Text);
        }
        title.Opacity = 0;
    }

    public static void Reveal(FrameworkElement card) {
        if (!Enabled) return;
        Grow(card, .9, new Spring(300, .25));
        card.RenderTransformOrigin = new Point(.5, 0);
        card.BeginAnimation(UIElement.OpacityProperty, Along(Quick, 0, 1, 0));
    }

    /// <summary>Shows or hides a control. One that appears grows into place.</summary>
    public static void Show(FrameworkElement element, bool visible) {
        bool appears = visible && element.Visibility != Visibility.Visible;
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!appears || !Enabled) return;
        Grow(element, .85, Bouncy);
        element.BeginAnimation(UIElement.OpacityProperty, Along(Quick, 0, 1, 0));
    }

    /// <summary>Opens or closes a block by its height. It can be reversed at any moment.</summary>
    public static void Unfold(FrameworkElement block, bool open, Action opened) {
        double from = block.Visibility == Visibility.Visible ? block.ActualHeight : 0;
        block.BeginAnimation(FrameworkElement.HeightProperty, null);
        block.Visibility = Visibility.Visible;
        block.UpdateLayout();
        double to = open ? block.ActualHeight : 0;
        Action finish = delegate {
            if (!open) block.Visibility = Visibility.Collapsed;
            else if (opened != null) opened();
        };
        int turn = Turn(block);
        if (!Enabled || from == to) { finish(); return; }
        var height = Along(Settle, from, to, 0);
        height.Completed += delegate { if (Equals(block.Tag, turn)) finish(); };
        block.BeginAnimation(FrameworkElement.HeightProperty, height);
        block.BeginAnimation(UIElement.OpacityProperty, Along(Settle, open ? 0 : 1, open ? 1 : 0, 0));
    }

    // Tells a movement that ended from one that was replaced by the next.
    static int Turn(FrameworkElement block) {
        int turn = block.Tag is int ? (int)block.Tag + 1 : 1;
        block.Tag = turn;
        return turn;
    }

    // ---- Changes

    /// <summary>Replaces a text. The new one rises into place.</summary>
    public static void Say(TextBlock line, string text) {
        if (line.Text == text) return;
        line.Text = text;
        if (!Enabled || !line.IsLoaded) return;
        var offset = new TranslateTransform();
        line.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.YProperty, Along(Settle, 5, 0, 0));
        line.BeginAnimation(UIElement.OpacityProperty, Along(Settle, 0, 1, 0));
    }

    /// <summary>Changes the label of a button. Its width follows instead of jumping.</summary>
    public static void Label(Button button, string text) {
        if (Equals(button.Content, text)) return;
        double from = button.ActualWidth;
        button.BeginAnimation(FrameworkElement.WidthProperty, null);
        button.Content = text;
        if (!Enabled || !button.IsVisible || from == 0) return;
        button.UpdateLayout();
        button.BeginAnimation(FrameworkElement.WidthProperty, Along(Settle, from, button.ActualWidth, 0));
        var label = ((Border)VisualTreeHelper.GetChild(button, 0)).Child;
        label.BeginAnimation(UIElement.OpacityProperty, Along(Settle, 0, 1, 0));
    }

    public static void Flip(FrameworkElement arrow, bool over) {
        var rotation = arrow.RenderTransform as RotateTransform;
        if (rotation == null || rotation.IsFrozen) {
            rotation = new RotateTransform();
            arrow.RenderTransformOrigin = new Point(.5, .5);
            arrow.RenderTransform = rotation;
        }
        Glide(rotation, RotateTransform.AngleProperty, over ? 180 : 0, Bouncy);
    }

    /// <summary>A small jump of joy, when an app has just been installed.</summary>
    public static void Pop(FrameworkElement element) {
        if (Enabled) Grow(element, .7, Bouncy);
    }

    // ---- Work in progress

    public static void Fill(FrameworkElement fill, double width) {
        fill.RenderTransform = null;
        if (width <= 0) {
            fill.BeginAnimation(FrameworkElement.WidthProperty, null);
            fill.Width = 0;
        } else Glide(fill, FrameworkElement.WidthProperty, width, Settle);
    }

    /// <summary>For work that gives no percentage: a light goes back and forth until it stops.</summary>
    public static void Sweep(FrameworkElement fill, double room) {
        fill.BeginAnimation(FrameworkElement.WidthProperty, null);
        fill.Width = Enabled ? room * SweepShare : room;
        if (!Enabled) return;
        var offset = new TranslateTransform();
        fill.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.XProperty, Endless(0, room * (1 - SweepShare), SweepMs));
    }

    /// <summary>The white dot breathes while GitHub is being asked.</summary>
    public static void Pulse(FrameworkElement dot, bool active) {
        var scale = ScaleOf(dot);
        if (active && Enabled) {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Endless(1, .55, PulseMs));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Endless(1, .55, PulseMs));
        } else Resize(dot, 1, Bouncy);
    }

    static DoubleAnimation Endless(double from, double to, int ms) {
        return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
    }

    // ---- Under the mouse

    /// <summary>A card lights up a little and its icon comes forward.</summary>
    public static void AttachCard(Border card, FrameworkElement icon) {
        var background = ((SolidColorBrush)card.Background).Clone();
        var border = ((SolidColorBrush)card.BorderBrush).Clone();
        Color back = background.Color, edge = border.Color;
        card.Background = background;
        card.BorderBrush = border;
        Action update = delegate {
            bool lit = card.IsMouseOver;
            Fade(background, lit ? Color.FromRgb(0x14, 0x14, 0x14) : back);
            Fade(border, lit ? Color.FromRgb(0x3A, 0x3A, 0x3A) : edge);
            Resize(icon, lit ? LiftedIcon : 1, Bouncy);
        };
        card.MouseEnter += delegate { update(); };
        card.MouseLeave += delegate { update(); };
    }

    /// <summary>Dark buttons turn white under the mouse, white ones turn light grey. All of them give a little when pressed.</summary>
    public static void Attach(Button button) {
        var background = ((SolidColorBrush)button.Background).Clone();
        var foreground = ((SolidColorBrush)button.Foreground).Clone();
        Color back = background.Color, text = foreground.Color;
        Color hover = back == Colors.White ? Color.FromRgb(0xD6, 0xD6, 0xD6) : Colors.White;
        button.Background = background;
        button.Foreground = foreground;
        Action update = delegate {
            bool lit = button.IsEnabled && button.IsMouseOver;
            Fade(background, lit ? hover : back);
            Fade(foreground, lit ? Colors.Black : text);
        };
        button.MouseEnter += delegate { update(); };
        button.MouseLeave += delegate { update(); };
        button.IsEnabledChanged += delegate { update(); };
        button.PreviewMouseLeftButtonDown += delegate { if (Enabled) Resize(button, PressedSize, Quick); };
        button.LostMouseCapture += delegate { Resize(button, 1, Bouncy); };
    }

    static void Fade(SolidColorBrush brush, Color target) {
        Color previous = brush.Color;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        brush.Color = target;
        if (Enabled && previous != target)
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(previous, target, TimeSpan.FromMilliseconds(HoverMs)) { FillBehavior = FillBehavior.Stop });
    }
}
