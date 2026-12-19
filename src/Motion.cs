using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

/// <summary>The movements of Rare Cutter and Rare Sniffer. Nothing moves when Windows animations are off.</summary>
static class Motion {
    const int HoverMs = 200, RevealMs = 220, HeroMs = 900, RowMs = 450;
    static bool Enabled { get { return SystemParameters.ClientAreaAnimation; } }

    static DoubleAnimationUsingKeyFrames Ease(double from, double to, int ms, int delay) {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
        if (delay > 0) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.FromMilliseconds(delay)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(to, TimeSpan.FromMilliseconds(ms + delay), new KeySpline(.22, 1, .36, 1)));
        return animation;
    }

    public static void Rise(FrameworkElement element, int delay, bool hero) {
        if (!Enabled) return;
        int duration = hero ? HeroMs : RowMs;
        var offset = new TranslateTransform();
        element.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.YProperty, Ease(hero ? 24 : 6, 0, duration, delay));
        element.BeginAnimation(UIElement.OpacityProperty, Ease(0, 1, duration, delay));
        if (!hero) return;
        var blur = new BlurEffect { Radius = 0 };
        element.Effect = blur;
        var focus = Ease(6, 0, duration, delay);
        focus.Completed += delegate { if (element.Effect == blur) element.Effect = null; };
        blur.BeginAnimation(BlurEffect.RadiusProperty, focus);
    }

    public static void Reveal(FrameworkElement card) {
        if (!Enabled) return;
        var scale = new ScaleTransform();
        card.RenderTransformOrigin = new Point(.5, 0);
        card.RenderTransform = scale;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(.97, 1, RevealMs, 0));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Ease(.97, 1, RevealMs, 0));
        card.BeginAnimation(UIElement.OpacityProperty, Ease(0, 1, RevealMs, 0));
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
        button.PreviewMouseLeftButtonDown += delegate { Press(button, .97); };
        button.LostMouseCapture += delegate { Press(button, 1); };
    }

    static void Fade(SolidColorBrush brush, Color target) {
        Color previous = brush.Color;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        brush.Color = target;
        if (Enabled && previous != target)
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(previous, target, TimeSpan.FromMilliseconds(HoverMs)) { FillBehavior = FillBehavior.Stop });
    }

    static void Press(Button button, double size) {
        if (!Enabled) return;
        button.RenderTransformOrigin = new Point(.5, .5);
        button.RenderTransform = new ScaleTransform(size, size);
    }
}
