// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace BMS.App;

/// <summary>
/// 2D sketch surface for Draw-to-3D. Click to place points, close the loop, then extrude from the modeling panel.
/// Canvas horizontal is profile X and canvas vertical is profile Y, in meters.
/// </summary>
public sealed class SketchCanvas : Control
{
    private readonly List<Vector2> _points = new();
    private float _pixelsPerMeter = 64f;

    public SketchCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        MinHeight = 180;
    }

    public IReadOnlyList<Vector2> Points => _points;
    public bool Closed { get; private set; }
    public event Action? Changed;

    public void CloseLoop()
    {
        if (_points.Count < 3) return;
        Closed = true;
        Changed?.Invoke();
        InvalidateVisual();
    }

    public void ClearSketch()
    {
        _points.Clear();
        Closed = false;
        Changed?.Invoke();
        InvalidateVisual();
    }

    public void UndoPoint()
    {
        if (_points.Count == 0) return;
        _points.RemoveAt(_points.Count - 1);
        Closed = false;
        Changed?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetCurrentPoint(this);
        if (p.Properties.IsRightButtonPressed)
        {
            UndoPoint();
            return;
        }
        if (!p.Properties.IsLeftButtonPressed || Closed) return;
        _points.Add(ToMeters(p.Position));
        Changed?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _pixelsPerMeter = Math.Clamp(_pixelsPerMeter * (e.Delta.Y > 0 ? 1.1f : 0.9f), 16f, 240f);
        InvalidateVisual();
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        context.FillRectangle(new SolidColorBrush(Color.Parse("#121417")), new Rect(0, 0, w, h));
        var grid = new Pen(new SolidColorBrush(Color.Parse("#2A3038")), 1);
        var axis = new Pen(new SolidColorBrush(Color.Parse("#4A5562")), 1.2);
        var cx = w / 2;
        var cy = h / 2;
        for (var m = -8; m <= 8; m++)
        {
            var x = cx + m * _pixelsPerMeter;
            var y = cy - m * _pixelsPerMeter;
            context.DrawLine(m == 0 ? axis : grid, new Point(x, 0), new Point(x, h));
            context.DrawLine(m == 0 ? axis : grid, new Point(0, y), new Point(w, y));
        }

        var line = new Pen(new SolidColorBrush(Color.Parse("#3D8BFD")), 1.6);
        var closePen = new Pen(new SolidColorBrush(Color.Parse("#F0A202")), 1.6);
        for (var i = 1; i < _points.Count; i++)
            context.DrawLine(line, ToScreen(_points[i - 1]), ToScreen(_points[i]));
        if (Closed && _points.Count >= 3)
            context.DrawLine(closePen, ToScreen(_points[^1]), ToScreen(_points[0]));

        var fill = new SolidColorBrush(Color.Parse("#F0A202"));
        foreach (var p in _points)
        {
            var s = ToScreen(p);
            context.DrawEllipse(fill, null, s, 3.5, 3.5);
        }

        var label = Closed
            ? $"{_points.Count} points, loop closed"
            : $"{_points.Count} points — click to add, right-click to undo";
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, new SolidColorBrush(Color.Parse("#9AA3AD")));
        context.DrawText(text, new Point(8, 6));
    }

    private Vector2 ToMeters(Point p)
    {
        var x = (float)((p.X - Bounds.Width / 2) / _pixelsPerMeter);
        var y = (float)((Bounds.Height / 2 - p.Y) / _pixelsPerMeter);
        return new Vector2(x, y);
    }

    private Point ToScreen(Vector2 p) =>
        new(Bounds.Width / 2 + p.X * _pixelsPerMeter, Bounds.Height / 2 - p.Y * _pixelsPerMeter);
}
