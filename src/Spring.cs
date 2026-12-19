using System;
using System.Windows.Media.Animation;

/// <summary>
/// A spring described the way Motion and anime.js do: the time it seems to take, and how much it bounces (0 to 1).
/// </summary>
sealed class Spring : IEasingFunction {
    const double RestFactor = 9.2;   // by then, what is left of the movement is under a thousandth

    readonly double damping, frequency;
    public readonly TimeSpan Duration;

    public Spring(int perceivedMs, double bounce) {
        if (perceivedMs <= 0) throw new ArgumentOutOfRangeException("perceivedMs");
        if (bounce < 0 || bounce >= 1) throw new ArgumentOutOfRangeException("bounce");
        damping = 1 - bounce;
        frequency = 2 * Math.PI / (perceivedMs / 1000.0);
        Duration = TimeSpan.FromSeconds(RestFactor / (damping * frequency));
    }

    public double Ease(double progress) {
        if (progress <= 0) return 0;
        if (progress >= 1) return 1;
        double time = progress * Duration.TotalSeconds;
        double decay = Math.Exp(-damping * frequency * time);
        if (damping >= 1) return 1 - decay * (1 + frequency * time);
        double root = Math.Sqrt(1 - damping * damping);
        double angle = frequency * root * time;
        return 1 - decay * (Math.Cos(angle) + damping / root * Math.Sin(angle));
    }
}
