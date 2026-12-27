// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace BMS.App;

/// <summary>Shows the photorealistic showroom PNG written by headless Blender.</summary>
public sealed class ShowroomShotWindow : Window
{
    public ShowroomShotWindow(string pngPath)
    {
        Title = "Showroom Shot";
        Width = 980;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#111317"));
        var root = new DockPanel { Margin = new Thickness(16) };
        var caption = new TextBlock
        {
            Text = pngPath,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(caption, Dock.Bottom);
        root.Children.Add(caption);
        var image = new Image { Stretch = Stretch.Uniform };
        try
        {
            image.Source = new Bitmap(pngPath);
        }
        catch
        {
            caption.Text = "The showroom PNG could not be opened. It was saved at " + pngPath;
        }
        root.Children.Add(image);
        Content = root;
    }
}
