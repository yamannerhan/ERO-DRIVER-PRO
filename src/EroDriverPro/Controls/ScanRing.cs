using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace EroDriverPro.Controls;

/// <summary>Altın tarama halkası: dönen yay + gerçek ilerlemeye göre yanan çentikler.</summary>
public sealed class ScanRing : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(ScanRing), new PropertyMetadata(0.0, OnProgressChanged));
    public static readonly DependencyProperty AlwaysLitProperty = DependencyProperty.Register(
        nameof(AlwaysLit), typeof(bool), typeof(ScanRing), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        nameof(Shown), typeof(double), typeof(ScanRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty AngleProperty = DependencyProperty.Register(
        nameof(Angle), typeof(double), typeof(ScanRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public bool AlwaysLit { get => (bool)GetValue(AlwaysLitProperty); set => SetValue(AlwaysLitProperty, value); }
    private double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }
    private double Angle { get => (double)GetValue(AngleProperty); set => SetValue(AngleProperty, value); }

    private static readonly Pen RingPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xC9, 0x9A, 0x3A)), 2));
    private static readonly Pen ThinPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x5A, 0x45, 0x1A)), 1));
    private static readonly Pen LitPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xF2, 0xC6, 0x4E)), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen DimPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x3A, 0x2E, 0x14)), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen ArcPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xE2, 0x8A)), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    private static Pen Frozen(Pen p) { p.Freeze(); return p; }

    public ScanRing()
    {
        Loaded += (_, _) =>
        {
            Shown = Math.Clamp(Progress, 0, 1);
            if (SystemParameters.ClientAreaAnimation)
                BeginAnimation(AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(8)) { RepeatBehavior = RepeatBehavior.Forever });
        };
        Unloaded += (_, _) => BeginAnimation(AngleProperty, null);
    }

    private static void OnProgressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var r = (ScanRing)d;
        var to = Math.Clamp((double)e.NewValue, 0, 1);
        if (SystemParameters.ClientAreaAnimation && r.IsLoaded)
            r.BeginAnimation(ShownProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(300)));
        else { r.BeginAnimation(ShownProperty, null); r.Shown = to; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 40) return;
        var c = new Point(w / 2, h / 2);
        double R = Math.Min(w, h) / 2 - 6;

        dc.DrawEllipse(null, RingPen, c, R, R);
        dc.DrawEllipse(null, ThinPen, c, R - 8, R - 8);

        const int n = 96;
        double rIn = R - 36, rOut = R - 16;
        double lit = AlwaysLit ? 1 : Shown;
        for (int i = 0; i < n; i++)
        {
            double a = (i / (double)n) * 360 - 90;
            bool on = (i + 0.5) / n <= lit;
            dc.DrawLine(on ? LitPen : DimPen, Pt(c, rIn, a), Pt(c, rOut, a));
        }

        // Dönen parlak yay
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(Pt(c, R, Angle), false, false);
            ctx.ArcTo(Pt(c, R, Angle + 50), new Size(R, R), 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, ArcPen, g);
    }

    private static Point Pt(Point c, double r, double deg)
    {
        var a = deg * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
    }
}
