// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BMS.App;

/// <summary>Dashed rounded drop target for a blueprint sheet.</summary>
public sealed class BlueprintDropZone : Grid
{
    public BlueprintDropZone()
    {
        MinHeight = 148;
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        Children.Add(new DashFrame());
    }

    public Control? Child
    {
        get => Children.Count > 1 ? Children[1] : null;
        set
        {
            while (Children.Count > 1)
                Children.RemoveAt(1);
            if (value != null)
            {
                value.Margin = new Thickness(16, 18);
                Children.Add(value);
            }
        }
    }

    private sealed class DashFrame : Control
    {
        private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#14171C"));
        private static readonly Pen DashPen = new(new SolidColorBrush(Color.Parse("#FF6B00")), 1.4)
        {
            DashStyle = new DashStyle(new double[] { 5, 4 }, 0)
        };

        public override void Render(DrawingContext context)
        {
            var rect = new Rect(0.7, 0.7, Math.Max(0, Bounds.Width - 1.4), Math.Max(0, Bounds.Height - 1.4));
            context.DrawRectangle(Fill, null, rect, 14, 14);
            context.DrawRectangle(null, DashPen, rect, 14, 14);
        }
    }
}
