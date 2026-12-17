using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace EroDriverPro.Controls;

/// <summary>Küçük dairesel gösterge (0–100). Değer NaN ise yalnızca iz çizilir.</summary>
public sealed class ArcGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ArcGauge), new PropertyMetadata(double.NaN, OnValueChanged));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        nameof(Shown), typeof(double), typeof(ArcGauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(ArcGauge),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x2B, 0xD9, 0x64)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    private double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    private static readonly Pen TrackPen = new(new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x18)), 4);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (ArcGauge)d;
        var to = double.IsNaN((double)e.NewValue) ? 0 : Math.Clamp((double)e.NewValue, 0, 100);
        if (SystemParameters.ClientAreaAnimation && g.IsLoaded)
            g.BeginAnimation(ShownProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(400)));
        else { g.BeginAnimation(ShownProperty, null); g.Shown = to; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        var c = new Point(w / 2, h / 2);
        double r = Math.Min(w, h) / 2 - 3;
        dc.DrawEllipse(null, TrackPen, c, r, r);
        if (Shown <= 0.1) return;
        var pen = new Pen(Stroke, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (Shown >= 99.9) { dc.DrawEllipse(null, pen, c, r, r); return; }
        double sweep = 360 * Shown / 100;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(Pt(c, r, -90), false, false);
            ctx.ArcTo(Pt(c, r, -90 + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, pen, geo);
    }

    private static Point Pt(Point c, double r, double deg)
    {
        var a = deg * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
    }
}
