// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using BMS.JBeam;

namespace BMS.App;

/// <summary>Read-only importer for the user's own installed BeamNG.drive vehicle zips.</summary>
public sealed class BeamNGCarImportWindow : Window
{
    private readonly StudioSession _session;
    private readonly WrapPanel _grid = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#8B92A0") };
    private readonly CheckBox _showProps = new() { Content = "Show props", Foreground = Brushes.White };
    private string? _folder;

    public bool LoadedCar { get; private set; }

    public BeamNGCarImportWindow(StudioSession session, string? customFolder = null)
    {
        _session = session;
        _folder = customFolder;
        Title = "My BeamNG Cars";
        Width = 860;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#111317");
        var root = new DockPanel { Margin = new Thickness(24) };
        var top = new StackPanel { Spacing = 10 };
        top.Children.Add(new TextBlock { Text = "MY BEAMNG CARS", FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White });
        top.Children.Add(new TextBlock
        {
            Text = "Reads your installed BeamNG.drive cars without changing the game. Pick a car to mold, paint, add fixtures, and export as a new mod.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("#8B92A0")
        });
        var browse = new Button { Content = "CHOOSE BEAMNG FOLDER", HorizontalAlignment = HorizontalAlignment.Stretch };
        browse.Click += async (_, _) => await BrowseAsync();
        top.Children.Add(browse);
        _showProps.IsCheckedChanged += (_, _) => _ = ScanAsync();
        top.Children.Add(_showProps);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(_status);
        root.Children.Add(new ScrollViewer { Content = _grid, Margin = new Thickness(0, 12, 0, 8) });
        Content = root;
        Opened += async (_, _) => await ScanAsync();
    }

    private async Task ScanAsync()
    {
        _status.Text = "Scanning every Steam library and drive for BeamNG.drive...";
        _grid.Children.Clear();
        var includeProps = _showProps.IsChecked == true;
        var folder = _folder;
        List<BeamNGVehicleZip> cars;
        string? best;
        try
        {
            (best, cars) = await Task.Run(() =>
            {
                var found = BeamNGVehicleCatalog.BestVehiclesFolder(folder);
                var list = BeamNGVehicleCatalog.ListInstalledCars(folder, includeProps, readPreview: true);
                return (found, list);
            });
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            return;
        }

        foreach (var car in cars)
            _grid.Children.Add(Card(car));

        _status.Text = cars.Count == 0
            ? "No BeamNG cars found yet. Choose the BeamNG.drive folder or content/vehicles."
            : cars.Count + " cars from " + (best ?? "your BeamNG folders") + ". Game files stay read-only.";
    }

    private Control Card(BeamNGVehicleZip car)
    {
        var captured = car;
        var panel = new StackPanel { Width = 180, Margin = new Thickness(6), Spacing = 6 };
        var image = new Image { Height = 96, Stretch = Stretch.Uniform };
        if (car.PreviewPng is { Length: > 32 })
        {
            try
            {
                using var ms = new MemoryStream(car.PreviewPng);
                image.Source = new Bitmap(ms);
            }
            catch
            {
                // Preview is optional.
            }
        }
        panel.Children.Add(new Border
        {
            Background = Brush("#20232B"),
            CornerRadius = new CornerRadius(8),
            Height = 104,
            Child = image
        });
        panel.Children.Add(new TextBlock
        {
            Text = car.DisplayName,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeight.SemiBold
        });
        panel.Children.Add(new TextBlock
        {
            Text = car.Type + (car.IsUserMod ? " · Mod" : ""),
            Foreground = Brush("#8B92A0"),
            FontSize = 11
        });
        var button = new Button { Content = "LOAD", HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "accent" } };
        button.Click += async (_, _) => await LoadAsync(captured);
        panel.Children.Add(button);
        return panel;
    }

    private async Task BrowseAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose BeamNG.drive or content/vehicles" });
        var path = folders.Count == 0 ? null : folders[0].TryGetLocalPath();
        if (path == null) return;
        _folder = path;
        _session.Settings.BeamNGInstallFolder = path;
        _session.Settings.Save();
        await ScanAsync();
    }

    private async Task LoadAsync(BeamNGVehicleZip car)
    {
        _status.Text = "Reading " + car.DisplayName + "...";
        try
        {
            var model = await Task.Run(() => BeamNGStudioLoader.LoadStockCar(car, _session.Settings.IncludeMechanicalMeshes));
            BeamNGStudioLoader.ApplyToProject(_session, car, model);
            LoadedCar = true;
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
