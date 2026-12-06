using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CpuRam.Core.Lighting;

namespace CpuRam.App.Controls;

/// <summary>
/// Векторная стрелочная шкала 0..100 % с плавным ходом стрелки
/// и цветной дугой, окрашенной так же, как подсветка «по нагрузке».
/// </summary>
public sealed class GaugeControl : FrameworkElement
{
    private const double StartAngle = 135;
    private const double SweepAngle = 270;

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(GaugeControl),
        new PropertyMetadata(0d, OnValueChanged));

    private static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        "DisplayValue", typeof(double), typeof(GaugeControl),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(GaugeControl),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, InvalidateLayer));

    public static readonly DependencyProperty FaceBrushProperty = DependencyProperty.Register(
        nameof(FaceBrush), typeof(Brush), typeof(GaugeControl),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender, InvalidateLayer));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(GaugeControl),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender, InvalidateLayer));

    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(GaugeControl),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender, InvalidateLayer));

    public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register(
        nameof(MutedBrush), typeof(Brush), typeof(GaugeControl),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender, InvalidateLayer));

    public static readonly DependencyProperty NeedleBrushProperty = DependencyProperty.Register(
        nameof(NeedleBrush), typeof(Brush), typeof(GaugeControl),
        new FrameworkPropertyMetadata(Brushes.OrangeRed, FrameworkPropertyMetadataOptions.AffectsRender, InvalidateLayer));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public Brush FaceBrush
    {
        get => (Brush)GetValue(FaceBrushProperty);
        set => SetValue(FaceBrushProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public Brush MutedBrush
    {
        get => (Brush)GetValue(MutedBrushProperty);
        set => SetValue(MutedBrushProperty, value);
    }

    public Brush NeedleBrush
    {
        get => (Brush)GetValue(NeedleBrushProperty);
        set => SetValue(NeedleBrushProperty, value);
    }

    private static readonly Typeface DisplayFace =
        new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Typeface RegularFace =
        new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    // Всё, что не зависит от значения (циферблат, шкала, подписи), рисуется один раз
    // в кэш и при каждом кадре анимации только переиспользуется: это и убирает подлагивания.
    private DrawingGroup? _layer;
    private Size _layerSize;
    private Pen? _needlePen;
    private int _numberValue = -1;
    private FormattedText? _number;
    private FormattedText? _percent;

    private static void InvalidateLayer(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var gauge = (GaugeControl)d;
        gauge._layer = null;
        gauge._number = null;
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var gauge = (GaugeControl)d;
        double target = Math.Clamp((double)e.NewValue, 0, 100);
        double current = (double)gauge.GetValue(DisplayValueProperty);

        // Мелкие колебания не стоят новой анимации и лишних кадров.
        if (Math.Abs(target - current) < 0.3)
            return;

        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Timeline.SetDesiredFrameRate(animation, 60);
        animation.Freeze();
        gauge.BeginAnimation(DisplayValueProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double side = Math.Min(
            double.IsInfinity(availableSize.Width) ? 220 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 220 : availableSize.Height);
        return new Size(side, side);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _layer = null;
        _number = null;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _layer = null;
        _number = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size < 40)
            return;

        var renderSize = new Size(ActualWidth, ActualHeight);
        if (_layer == null || _layerSize != renderSize)
        {
            _layer = BuildLayer(size);
            _layerSize = renderSize;
            _needlePen = new Pen(NeedleBrush, Math.Max(2, size * 0.014)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Triangle };
            _needlePen.Freeze();
        }

        dc.DrawDrawing(_layer);

        double value = (double)GetValue(DisplayValueProperty);
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double radius = size / 2 - 4;
        double arcRadius = radius - size * 0.07;
        double arcThickness = size * 0.045;
        double tickOuter = arcRadius - arcThickness;

        if (value > 0.3)
            DrawArc(dc, center, arcRadius, StartAngle, SweepAngle * value / 100, LoadBrush(value), arcThickness);

        // Число перестраиваем только когда меняется целое значение.
        int rounded = (int)Math.Round(value);
        if (_number == null || rounded != _numberValue)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            _numberValue = rounded;
            _number = Text(rounded.ToString(CultureInfo.InvariantCulture), size * 0.17, TextBrush, dpi, DisplayFace);
            _percent ??= Text("%", size * 0.07, MutedBrush, dpi, RegularFace);
        }

        double textY = center.Y + radius * 0.36;
        double totalWidth = _number.Width + _percent!.Width;
        dc.DrawText(_number, new Point(center.X - totalWidth / 2, textY - _number.Height / 2));
        dc.DrawText(_percent, new Point(center.X - totalWidth / 2 + _number.Width, textY - _number.Height / 2 + _number.Baseline - _percent.Baseline));

        double needleAngle = StartAngle + SweepAngle * value / 100;
        dc.DrawLine(_needlePen!, PointAt(center, -radius * 0.12, needleAngle), PointAt(center, tickOuter - size * 0.015, needleAngle));
        dc.DrawEllipse(NeedleBrush, null, center, size * 0.04, size * 0.04);
        dc.DrawEllipse(FaceBrush, null, center, size * 0.017, size * 0.017);
    }

    private DrawingGroup BuildLayer(double size)
    {
        var group = new DrawingGroup();
        using (DrawingContext dc = group.Open())
        {
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            double radius = size / 2 - 4;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            dc.DrawEllipse(FaceBrush, null, center, radius, radius);

            double arcRadius = radius - size * 0.07;
            double arcThickness = size * 0.045;
            DrawArc(dc, center, arcRadius, StartAngle, SweepAngle, TrackBrush, arcThickness);

            // Деления: крупные каждые 10 %, мелкие каждые 5 %.
            var majorPen = new Pen(TextBrush, Math.Max(1.5, size * 0.008)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var minorPen = new Pen(MutedBrush, Math.Max(1, size * 0.005));
            majorPen.Freeze();
            minorPen.Freeze();

            double tickOuter = arcRadius - arcThickness;
            double labelRadius = tickOuter - size * 0.11;
            double labelSize = Math.Max(9, size * 0.05);

            for (int step = 0; step <= 20; step++)
            {
                double angle = StartAngle + SweepAngle * step / 20;
                bool major = step % 2 == 0;
                double inner = tickOuter - (major ? size * 0.05 : size * 0.028);
                dc.DrawLine(major ? majorPen : minorPen, PointAt(center, tickOuter, angle), PointAt(center, inner, angle));

                if (major && step % 4 == 0)
                {
                    var label = Text((step * 5).ToString(CultureInfo.InvariantCulture), labelSize, MutedBrush, dpi, RegularFace);
                    Point p = PointAt(center, labelRadius, angle);
                    dc.DrawText(label, new Point(p.X - label.Width / 2, p.Y - label.Height / 2));
                }
            }

            var title = Text(Title, Math.Max(10, size * 0.065), MutedBrush, dpi, DisplayFace);
            dc.DrawText(title, new Point(center.X - title.Width / 2, center.Y - radius * 0.42 - title.Height / 2));
        }

        group.Freeze();
        return group;
    }

    // Кисти цвета дуги: 101 вариант на всю шкалу, создаются один раз на всё приложение.
    private static readonly SolidColorBrush[] LoadBrushes = CreateLoadBrushes();

    private static SolidColorBrush[] CreateLoadBrushes()
    {
        var brushes = new SolidColorBrush[101];
        for (int i = 0; i <= 100; i++)
        {
            Rgb rgb = LightingEngine.LoadColor(i);
            brushes[i] = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
            brushes[i].Freeze();
        }
        return brushes;
    }

    private static Brush LoadBrush(double value) => LoadBrushes[(int)Math.Round(Math.Clamp(value, 0, 100))];

    private static void DrawArc(DrawingContext dc, Point center, double radius, double startAngle, double sweep, Brush brush, double thickness)
    {
        if (sweep <= 0)
            return;

        var geometry = new StreamGeometry();
        using (StreamGeometryContext ctx = geometry.Open())
        {
            ctx.BeginFigure(PointAt(center, radius, startAngle), false, false);
            ctx.ArcTo(PointAt(center, radius, startAngle + sweep), new Size(radius, radius), 0,
                sweep > 180, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();

        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private static Point PointAt(Point center, double radius, double angleDegrees)
    {
        double a = angleDegrees * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a));
    }

    private static FormattedText Text(string text, double size, Brush brush, double dpi, Typeface typeface) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush, dpi);
}
