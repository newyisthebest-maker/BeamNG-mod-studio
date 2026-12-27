// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BMS.JBeam;

namespace BMS.App;

/// <summary>Draws the calculated torque and horsepower curves for the mechanical studio.</summary>
public sealed class CurveGraph : Control
{
    public MechanicalSetup Setup { get; set; } = new();

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        context.FillRectangle(new SolidColorBrush(Color.Parse("#121417")), new Rect(0, 0, w, h));
        var points = MechanicalCurves.Build(Setup);
        if (points.Count < 2 || w < 20 || h < 20) return;
        var maxRpm = points.Max(p => p.Rpm);
        var maxTorque = Math.Max(1, points.Max(p => p.TorqueNm));
        var maxHp = Math.Max(1, points.Max(p => p.Horsepower));
        DrawSeries(context, points, maxRpm, maxTorque, w, h, p => p.TorqueNm, Color.Parse("#F0A202"));
        DrawSeries(context, points, maxRpm, maxHp, w, h, p => p.Horsepower, Color.Parse("#3D8BFD"));
        var label = new FormattedText(
            $"Torque Nm (gold)   Horsepower (blue)   peak {points.Max(p => p.Horsepower):0} hp",
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            12,
            Brushes.White);
        context.DrawText(label, new Point(8, 6));
    }

    private static void DrawSeries(DrawingContext context, List<CurvePoint> points, double maxRpm, double maxY, double w, double h, Func<CurvePoint, double> value, Color color)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (var i = 0; i < points.Count; i++)
            {
                var x = 28 + (w - 40) * points[i].Rpm / Math.Max(1, maxRpm);
                var y = h - 18 - (h - 36) * value(points[i]) / Math.Max(1, maxY);
                if (i == 0) ctx.BeginFigure(new Point(x, y), false);
                else ctx.LineTo(new Point(x, y));
            }
            ctx.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(new SolidColorBrush(color), 2), geo);
    }
}
