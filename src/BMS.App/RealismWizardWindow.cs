// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BMS.JBeam;

namespace BMS.App;

/// <summary>Pre-export crash and material realism choices. Values are written onto the project.</summary>
public sealed class RealismWizardWindow : Window
{
    private readonly ExportRealism _realism;
    public bool Accepted { get; private set; }

    public RealismWizardWindow(ExportRealism realism)
    {
        _realism = realism;
        Title = "Crash & Material Realism";
        Width = 520;
        Height = 640;
        Background = new SolidColorBrush(Color.Parse("#1A1C1F"));
        var body = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 6 };
        body.Children.Add(new TextBlock { Text = "These values change the generated node weights and beam spring, damping, deform, and strength.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White });

        var chassis = Combo(new[] { "MildSteel", "HighStrengthSteel", "Aluminum", "CarbonFiber", "FiberglassPlastic", "HeavyTubeSteel" }, realism.ChassisMaterial);
        var era = Combo(new[] { "Classic", "Nineties", "Modern", "RaceRollCage" }, realism.SafetyEra is "1990s-2000s" ? "Nineties" : realism.SafetyEra);
        var detach = Combo(new[] { "Street", "Fragile", "Reinforced" }, realism.DetachProfile);
        var glass = new CheckBox { Content = "Shatter tempered glass on Window meshes", IsChecked = realism.ShatterGlass, Foreground = Brushes.White };
        var lenses = new CheckBox { Content = "Breakable light lenses", IsChecked = realism.BreakLightLenses, Foreground = Brushes.White };
        var weight = Field(realism.CurbWeightKg.ToString("0"));
        var front = Field(realism.FrontWeightPercent.ToString("0"));
        var panel = Combo(new[] { "MildSteel", "HighStrengthSteel", "Aluminum", "CarbonFiber", "FiberglassPlastic", "HeavyTubeSteel" },
            realism.PanelMaterials.TryGetValue("Door", out var doorMat) ? doorMat : realism.ChassisMaterial);

        body.Children.Add(Label("Chassis material"));
        body.Children.Add(chassis);
        body.Children.Add(Label("Safety era"));
        body.Children.Add(era);
        body.Children.Add(Label("Panel detach profile"));
        body.Children.Add(detach);
        body.Children.Add(glass);
        body.Children.Add(lenses);
        body.Children.Add(Label("Curb weight (kg)"));
        body.Children.Add(weight);
        body.Children.Add(Label("Front weight percent"));
        body.Children.Add(front);
        body.Children.Add(Label("Door / hood / trunk material"));
        body.Children.Add(panel);

        var ok = new Button { Content = "Use These Values", Classes = { "accent" } };
        var cancel = new Button { Content = "Cancel" };
        ok.Click += (_, _) =>
        {
            _realism.ChassisMaterial = chassis.SelectedItem as string ?? "MildSteel";
            _realism.SafetyEra = era.SelectedItem as string ?? "Modern";
            _realism.DetachProfile = detach.SelectedItem as string ?? "Street";
            _realism.ShatterGlass = glass.IsChecked == true;
            _realism.BreakLightLenses = lenses.IsChecked == true;
            if (double.TryParse(weight.Text, out var kg)) _realism.CurbWeightKg = Math.Clamp(kg, 200, 20000);
            if (double.TryParse(front.Text, out var split)) _realism.FrontWeightPercent = Math.Clamp(split, 30, 75);
            var panelMat = panel.SelectedItem as string ?? _realism.ChassisMaterial;
            foreach (var key in new[] { "Door", "Hood", "Trunk", "Fender", "Bumper" })
                _realism.PanelMaterials[key] = panelMat;
            Accepted = true;
            Close();
        };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        body.Children.Add(buttons);
        Content = new ScrollViewer { Content = body };
    }

    private static ComboBox Combo(string[] items, string selected) => new()
    {
        ItemsSource = items,
        SelectedItem = items.Contains(selected) ? selected : items[0],
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static TextBox Field(string text) => new() { Text = text };
    private static TextBlock Label(string text) => new() { Text = text, Foreground = new SolidColorBrush(Color.Parse("#9AA3AD")) };
}
