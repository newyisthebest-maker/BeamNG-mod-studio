// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;

namespace BMS.App;

/// <summary>Hands-free Blender or CAD import. Alignment and classification run automatically.</summary>
public sealed class BlenderWizardWindow : Window
{
    private readonly StudioSession _session;
    private readonly VehicleSpecs _specs;
    private ImportedModel? _model;
    private string? _path;
    private readonly StackPanel _body = new() { Spacing = 10 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#8B92A0") };
    private readonly StackPanel _review = new() { Spacing = 6, IsVisible = false };
    private string _driveStyle = "Street";
    private string _material = "Steel";
    private string _safety = "Modern";

    public bool Built { get; private set; }

    public BlenderWizardWindow(StudioSession session)
    {
        _session = session;
        _specs = session.Project.Specs ?? new VehicleSpecs();
        Title = "Upload from Blender";
        Width = 760;
        Height = 740;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#111317");
        var root = new Border
        {
            Margin = new Thickness(28),
            Padding = new Thickness(28),
            Background = Brush("#181A20"),
            BorderBrush = Brush("#262A33"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Child = new DockPanel()
        };
        var dock = (DockPanel)root.Child!;
        DockPanel.SetDock(_status, Dock.Bottom);
        dock.Children.Add(_status);
        dock.Children.Add(new ScrollViewer { Content = _body });
        Content = root;
        ShowPick();
    }

    private void ShowPick()
    {
        _body.Children.Clear();
        _body.Children.Add(TitleText("UPLOAD FROM BLENDER"));
        _body.Children.Add(Muted("Choose a .glb, .gltf, .obj, .dae, or .blend file. The studio scales, aligns, and names the parts by itself."));
        var choose = OrangeButton("CHOOSE BLENDER / 3D FILE");
        choose.Click += async (_, _) => await ChooseAsync();
        _body.Children.Add(choose);
        var library = OrangeButton("FREE 3D CAR LIBRARY");
        library.Click += async (_, _) =>
        {
            var win = new FreeCarLibraryWindow(_session);
            await win.ShowDialog(this);
            if (win.LoadedCar)
            {
                Built = true;
                Close();
            }
        };
        _body.Children.Add(library);
        _status.Text = "A .blend file needs Blender installed on this computer.";
    }

    private async Task ChooseAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose Blender or 3D file",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("3D model") { Patterns = new[] { "*.glb", "*.gltf", "*.obj", "*.dae", "*.blend" } } }
        });
        var path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path == null) return;
        _body.Children.Clear();
        _body.Children.Add(TitleText("READING MODEL..."));
        _status.Text = "Importing and aligning for BeamNG...";
        try
        {
            _path = path;
            var options = ImportOptions.ForExtension(path);
            _model = await Task.Run(() => ModelLoader.Load(path, options));
            ShowReady();
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            ShowPick();
        }
    }

    private void ShowReady()
    {
        _body.Children.Clear();
        _review.Children.Clear();
        var count = _model?.Objects.Count(o => o.Mesh.Faces.Count > 0) ?? 0;
        _body.Children.Add(TitleText("MODEL READY"));
        _body.Children.Add(new TextBlock
        {
            Text = $"Found {count} parts  ·  Auto-aligned for BeamNG",
            Foreground = Brush("#F3F5F8"),
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        _body.Children.Add(Muted("DRIVE STYLE"));
        _body.Children.Add(Pills(new[] { "Street", "Sport", "Rally", "Drift", "Off-Road" }, _driveStyle, v => { _driveStyle = v; ShowReady(); }));
        _body.Children.Add(Muted("MATERIAL"));
        _body.Children.Add(Pills(new[] { "Steel", "Aluminum", "Carbon Fiber" }, _material, v => { _material = v; ShowReady(); }));
        _body.Children.Add(Muted("SAFETY ERA"));
        _body.Children.Add(Pills(new[] { "Classic", "Modern", "Race" }, _safety, v => { _safety = v; ShowReady(); }));

        var reviewToggle = new Button
        {
            Content = _review.IsVisible ? "Hide parts" : "Review parts",
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brush("#8B92A0")
        };
        reviewToggle.Click += (_, _) =>
        {
            _review.IsVisible = !_review.IsVisible;
            reviewToggle.Content = _review.IsVisible ? "Hide parts" : "Review parts";
        };
        FillReview();
        _body.Children.Add(reviewToggle);
        _body.Children.Add(_review);

        var build = OrangeButton("BUILD MY MOD →");
        build.Click += (_, _) => Finish();
        _body.Children.Add(build);
        _status.Text = _model?.Log ?? "Ready.";
    }

    private void FillReview()
    {
        if (_model == null) return;
        var items = new List<ClassifyItem>();
        foreach (var obj in _model.Objects)
        {
            obj.Mesh.RecalculateBounds();
            items.Add(new ClassifyItem { Name = obj.Name, Bounds = ToBounds(obj.Mesh.Bounds) });
        }
        var vehicle = CombinedBounds();
        var results = AutoClassifier.ClassifyAll(items, vehicle, respectLocks: false);
        for (var i = 0; i < _model.Objects.Count; i++)
        {
            if (_model.Objects[i].Mesh.Faces.Count == 0) continue;
            _review.Children.Add(new TextBlock
            {
                Text = _model.Objects[i].Name + "  ·  " + CategoryNames.Display(results[i].Category),
                Foreground = Brush("#F3F5F8")
            });
        }
    }

    private void Finish()
    {
        if (_model == null) return;
        _specs.SuspensionFeel = _driveStyle switch
        {
            "Sport" or "Rally" => "Sport/Rally",
            "Drift" => "Drift",
            "Off-Road" => "Off-Road",
            _ => "Street"
        };
        _specs.ChassisMaterial = _material switch
        {
            "Aluminum" => "Aluminum",
            "Carbon Fiber" => "CarbonFiber",
            _ => "MildSteel"
        };
        _session.Edit("Blender wizard import", () =>
        {
            var added = SceneGraph.AddImported(_session.Project, _model);
            var items = new List<ClassifyItem>();
            foreach (var obj in added)
            {
                obj.Mesh.RecalculateBounds();
                items.Add(new ClassifyItem { Name = obj.Name, Bounds = ToBounds(obj.Mesh.Bounds) });
            }
            var results = AutoClassifier.ClassifyAll(items, CombinedSceneBounds(), respectLocks: false);
            for (var i = 0; i < added.Count; i++)
            {
                added[i].Category = results[i].Category;
                added[i].Material = _specs.ChassisMaterial switch
                {
                    "Aluminum" => StructuralMaterial.Aluminum,
                    "CarbonFiber" => StructuralMaterial.CarbonFiber,
                    _ => ComponentPropertyFactory.DefaultMaterial(added[i].Category)
                };
                added[i].Properties = ComponentPropertyFactory.Replace(added[i].Category, added[i].Properties);
                added[i].CategoryManuallySet = true;
                added[i].ClassificationReason = "Auto-classified by Upload from Blender.";
            }
            _session.Project.Specs = _specs;
            _session.Project.Realism.ChassisMaterial = _specs.ChassisMaterial;
            _session.Project.Realism.SafetyEra = _safety == "Race" ? "RaceRollCage" : _safety;
            _session.Project.SafetyEra = _session.Project.Realism.SafetyEra;
            if (added.Count > 0) _session.Project.SelectOnly(added[0].Id);
        });
        Built = true;
        _session.Log("Imported and classified " + Path.GetFileName(_path ?? "model") + ".");
        Close();
    }

    private BoundsInfo CombinedBounds()
    {
        var box = Aabb.Empty;
        if (_model == null) return default;
        foreach (var obj in _model.Objects)
        {
            obj.Mesh.RecalculateBounds();
            box = Aabb.Union(box, obj.Mesh.Bounds);
        }
        return ToBounds(box);
    }

    private BoundsInfo CombinedSceneBounds()
    {
        var box = SceneGraph.VehicleBounds(_session.Project);
        return ToBounds(box);
    }

    private static BoundsInfo ToBounds(Aabb box) =>
        box.IsEmpty ? default : new BoundsInfo(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);

    private Control Pills(string[] items, string selected, Action<string> apply)
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var item in items)
        {
            var captured = item;
            var button = new Button
            {
                Content = captured.ToUpperInvariant(),
                Margin = new Thickness(4),
                Padding = new Thickness(14, 8),
                CornerRadius = new CornerRadius(16),
                Background = captured == selected ? Brush("#FF6B1A") : Brush("#20232B"),
                Foreground = Brush("#F3F5F8"),
                BorderBrush = Brush("#2E323D"),
                BorderThickness = new Thickness(1)
            };
            button.Click += (_, _) => apply(captured);
            row.Children.Add(button);
        }
        return row;
    }

    private static Button OrangeButton(string text) => new()
    {
        Content = text,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Center,
        Padding = new Thickness(16, 14),
        FontWeight = FontWeight.Bold,
        Background = Brush("#FF6B1A"),
        Foreground = Brushes.White,
        BorderThickness = new Thickness(0),
        CornerRadius = new CornerRadius(10)
    };

    private static TextBlock TitleText(string text) => new()
    {
        Text = text,
        FontSize = 22,
        FontWeight = FontWeight.Bold,
        Foreground = Brush("#F3F5F8"),
        HorizontalAlignment = HorizontalAlignment.Center
    };

    private static TextBlock Muted(string text) => new()
    {
        Text = text,
        Foreground = Brush("#8B92A0"),
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Center
    };

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
