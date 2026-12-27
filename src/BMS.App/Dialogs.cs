// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BMS.Geometry;

namespace BMS.App;

internal static class Dialogs
{
    public static async Task ShowMessage(Window owner, string title, string message)
    {
        var dialog = Base(title, 480, 200);
        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right, Classes = { "accent" } };
        ok.Click += (_, _) => dialog.Close();
        dialog.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                ok.DockBottom(),
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) }
            }
        };
        await dialog.ShowDialog(owner);
    }

    public static async Task<bool> Confirm(Window owner, string title, string message)
    {
        var dialog = Base(title, 480, 200);
        var result = false;
        var yes = new Button { Content = "Yes", Classes = { "accent" } };
        var no = new Button { Content = "No" };
        yes.Click += (_, _) => { result = true; dialog.Close(); };
        no.Click += (_, _) => dialog.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(no);
        buttons.Children.Add(yes);
        dialog.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                buttons.DockBottom(),
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
            }
        };
        await dialog.ShowDialog(owner);
        return result;
    }

    public static async Task<ImportOptions?> AskImport(Window owner, string path)
    {
        var defaults = ImportOptions.ForExtension(path);
        var dialog = Base("Import " + Path.GetFileName(path), 460, 420);
        var up = Combo(new[] { "Auto", "Y-up", "Z-up", "X-up" }, defaults.UpAxis switch
        {
            UpAxisPreference.YUp => 1,
            UpAxisPreference.ZUp => 2,
            UpAxisPreference.XUp => 3,
            _ => 0
        });
        var scale = Combo(new[] { "Auto", "Meters", "Centimeters", "Millimeters", "Inches", "Feet" }, 0);
        var flip = new CheckBox { Content = "Flip X so +X is BeamNG left", IsChecked = defaults.FlipX };
        var ground = new CheckBox { Content = "Sit the model on Z = 0", IsChecked = true };
        var align = new CheckBox { Content = "Align the longest axis to Y", IsChecked = true };
        var nose = new CheckBox { Content = "Aim the narrower end toward -Y", IsChecked = true };
        ImportOptions? result = null;
        var import = new Button { Content = "Import", Classes = { "accent" } };
        var cancel = new Button { Content = "Cancel" };
        import.Click += (_, _) =>
        {
            result = new ImportOptions
            {
                UpAxis = up.SelectedIndex switch
                {
                    1 => UpAxisPreference.YUp,
                    2 => UpAxisPreference.ZUp,
                    3 => UpAxisPreference.XUp,
                    _ => UpAxisPreference.Auto
                },
                Scale = scale.SelectedIndex switch
                {
                    1 => ScalePreference.Meters,
                    2 => ScalePreference.Centimeters,
                    3 => ScalePreference.Millimeters,
                    4 => ScalePreference.Inches,
                    5 => ScalePreference.Feet,
                    _ => ScalePreference.Auto
                },
                FlipX = flip.IsChecked == true,
                GroundOnZ0 = ground.IsChecked == true,
                AlignLengthToY = align.IsChecked == true,
                AimNarrowEndToNegativeY = nose.IsChecked == true
            };
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();

        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Alignment runs locally. glTF defaults to Y-up; OBJ defaults to automatic detection.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } });
        panel.Children.Add(Label("Up axis"));
        panel.Children.Add(up);
        panel.Children.Add(Label("Source units"));
        panel.Children.Add(scale);
        panel.Children.Add(flip);
        panel.Children.Add(ground);
        panel.Children.Add(align);
        panel.Children.Add(nose);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(import);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        await dialog.ShowDialog(owner);
        return result;
    }

    public static async Task<string?> AskText(Window owner, string title, string initial)
    {
        var dialog = Base(title, 420, 160);
        var box = new TextBox { Text = initial };
        string? result = null;
        var ok = new Button { Content = "OK", Classes = { "accent" } };
        ok.Click += (_, _) => { result = box.Text; dialog.Close(); };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        panel.Children.Add(box);
        panel.Children.Add(ok);
        dialog.Content = panel;
        await dialog.ShowDialog(owner);
        return result;
    }

    private static Window Base(string title, double width, double height) => new()
    {
        Title = title,
        Width = width,
        Height = height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = new SolidColorBrush(Color.Parse("#1A1C1F")),
        CanResize = false
    };

    private static ComboBox Combo(string[] items, int selected)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch };
        return box;
    }

    private static TextBlock Label(string text) => new() { Text = text, Classes = { "muted" } };

    private static T DockBottom<T>(this T control) where T : Control
    {
        DockPanel.SetDock(control, Dock.Bottom);
        return control;
    }
}
