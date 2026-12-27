// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BMS.Core;
using BMS.Geometry;

namespace BMS.App;

/// <summary>Built-in browser for free CC0 / open-license artist car models.</summary>
public sealed class FreeCarLibraryWindow : Window
{
    private readonly StudioSession _session;
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly TextBox _search = new() { Watermark = "Search sedan, coupe, bus..." };
    private readonly TextBox _url = new() { Watermark = "Or paste a direct .glb URL" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#8B92A0") };

    public bool LoadedCar { get; private set; }

    private static readonly (string Title, string File, string Tags, string License)[] Catalog =
    {
        ("Family Sedan", "body_sedan.glb", "sedan family", "CC0 tevy"),
        ("Classic 1970s Coupe", "body_sports_coupe.glb", "coupe classic sports", "CC0 tevy"),
        ("Muscle Car", "body_muscle.glb", "muscle", "CC0 tevy"),
        ("Five-Door Hatchback", "body_hatchback.glb", "hatchback", "CC0 tevy"),
        ("Mid-Size SUV", "body_suv.glb", "suv crossover", "CC0 tevy"),
        ("Crew-Cab Pickup", "body_pickup.glb", "pickup truck", "CC0 tevy"),
        ("Mid-Engine Supercar", "body_supercar.glb", "supercar", "CC0 tevy"),
        ("High-Roof Delivery Van", "body_van_bus.glb", "van", "CC0 tevy"),
        ("Off-Road 4x4", "body_offroad.glb", "offroad jeep", "CC0 tevy"),
        ("Family Estate Car", "library_estate.glb", "estate wagon", "CC0 tevy"),
        ("Rally Car", "library_rally.glb", "rally", "CC0 tevy"),
        ("City Taxi", "library_taxi.glb", "taxi", "CC0 tevy"),
        ("Kei Van", "library_kei_van.glb", "kei van", "CC0 tevy"),
        ("Low-Floor City Bus", "library_city_bus.glb", "bus", "CC0 tevy"),
        ("Family Minivan", "library_minivan.glb", "minivan", "CC0 tevy"),
        ("Khronos CarConcept", "library_carconcept.glb", "concept sports", "CC-BY 4.0 Khronos")
    };

    public FreeCarLibraryWindow(StudioSession session)
    {
        _session = session;
        Title = "Free 3D Car Library";
        Width = 720;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#111317");
        var root = new StackPanel { Margin = new Thickness(24), Spacing = 10 };
        root.Children.Add(new TextBlock { Text = "FREE 3D CAR LIBRARY", FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White });
        root.Children.Add(new TextBlock
        {
            Text = "Real artist car models with paint, glass, chrome, tires, and cabin. One click loads the car into the showroom studio.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("#8B92A0")
        });
        _search.TextChanged += (_, _) => Fill();
        root.Children.Add(_search);
        root.Children.Add(new ScrollViewer { Height = 420, Content = _list });
        root.Children.Add(_url);
        var download = new Button { Content = "DOWNLOAD GLB AND LOAD", Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        download.Click += async (_, _) => await DownloadAsync();
        root.Children.Add(download);
        root.Children.Add(_status);
        Content = root;
        Fill();
    }

    private void Fill()
    {
        _list.Children.Clear();
        var q = (_search.Text ?? "").Trim();
        foreach (var item in Catalog)
        {
            if (q.Length > 0 && (item.Title + " " + item.Tags).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            var captured = item;
            var button = new Button
            {
                Content = captured.Title + "   ·   " + captured.License,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Classes = { "homerow" }
            };
            button.Click += (_, _) => LoadEmbedded(captured.File, captured.Title);
            _list.Children.Add(button);
        }
    }

    private void LoadEmbedded(string file, string title)
    {
        try
        {
            _session.Edit("Free 3D library", () =>
            {
                _session.Project.Objects.Clear();
                BlueprintTemplateBuilder.PlaceAsset(_session.Project, file, "Loaded from the Free 3D Car Library.");
                _session.Project.Name = title;
                _session.Project.ShowBlueprint = false;
                _session.Project.ShowJBeam = false;
            });
            LoadedCar = true;
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private async Task DownloadAsync()
    {
        var url = (_url.Text ?? "").Trim();
        if (url.Length == 0)
        {
            _status.Text = "Paste a direct .glb link, or pick a car from the list.";
            return;
        }
        _status.Text = "Downloading free model...";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            var bytes = await http.GetByteArrayAsync(url);
            var temp = Path.Combine(Path.GetTempPath(), "bms_library_" + Guid.NewGuid().ToString("N") + ".glb");
            await File.WriteAllBytesAsync(temp, bytes);
            try
            {
                _session.Edit("Download free car", () =>
                {
                    _session.Project.Objects.Clear();
                    try
                    {
                        BlueprintTemplateBuilder.PlaceBytes(_session.Project, bytes, Path.GetFileName(temp), "Downloaded from a free GLB link.");
                    }
                    catch
                    {
                        var model = ModelLoader.Load(temp, ImportOptions.ForExtension(temp));
                        SceneGraph.AddImported(_session.Project, model);
                    }
                    _session.Project.ShowBlueprint = false;
                    _session.Project.ShowJBeam = false;
                });
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
            LoadedCar = true;
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = "Could not load that GLB. " + ex.Message;
        }
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
