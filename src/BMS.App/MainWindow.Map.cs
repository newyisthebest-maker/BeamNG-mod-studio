// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BMS.Map;

namespace BMS.App;

public partial class MainWindow
{
    private string _pendingPropKind = "";
    private float _roadWidth = 6f;
    private readonly Dictionary<Guid, Vector3> _partOrigins = new();

    private async Task StartMapCreatorAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        HideHome();
        _automation = false;
        _aircraft = false;
        _builtCar = false;
        _mapStudio = true;
        _session.NewProject();
        _session.Project.Name = "New Map";
        _session.Project.Map.DisplayName = "BeamNG Mod Studio Map";
        _session.Project.Map.MapId = "bms_map";
        WorkspaceTabs.SelectedIndex = 7;
        EnsureTerrain();
        ApplySimpleChrome();
        BuildMapCreator();
        Viewport.FrameMap();
        _session.Log("Map Creator: left-drag to sculpt. Right-drag still orbits.");
    }

    private void LeaveMapStudio()
    {
        _mapStudio = false;
        _pendingPropKind = "";
        Viewport.PropClickMode = false;
        Viewport.RoadClickMode = false;
        Viewport.TerrainSculptMode = false;
        _session.Project.ShowTerrain = false;
        PlaceViewport(false);
    }

    private void PlaceViewport(bool map)
    {
        if (!_homeReady) return;
        var host = map ? (Panel)MapViewportHost : DesignerViewportHost;
        if (ViewportStage.Parent is Panel parent && !ReferenceEquals(parent, host))
            parent.Children.Remove(ViewportStage);
        if (!host.Children.Contains(ViewportStage))
            host.Children.Add(ViewportStage);
    }

    private void SnapshotPartOrigins()
    {
        _partOrigins.Clear();
        foreach (var obj in _session.Project.Objects)
            _partOrigins[obj.Id] = obj.Transform.Translation;
    }

    private void BuildMapCreator()
    {
        if (!_homeReady) return;
        MapCreatorHost.Children.Clear();
        var map = _session.Project.Map;
        MapCreatorHost.Children.Add(new TextBlock
        {
            Text = "CREATE A MAP",
            FontSize = 18,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White
        });
        MapCreatorHost.Children.Add(MutedText("Left-drag on the ground. Right-drag rotates the view."));
        var brushes = new WrapPanel();
        brushes.Children.Add(MapBrushButton("Raise", TerrainBrush.Raise));
        brushes.Children.Add(MapBrushButton("Lower", TerrainBrush.Lower));
        brushes.Children.Add(MapBrushButton("Smooth", TerrainBrush.Smooth));
        brushes.Children.Add(MapBrushButton("Flatten", TerrainBrush.Flatten));
        MapCreatorHost.Children.Add(brushes);
        MapCreatorHost.Children.Add(ShapeSlider("Brush Size", 2, 24, Viewport.TerrainRadius, v => Viewport.TerrainRadius = (float)v));
        var drawRoad = new Button { Content = Viewport.RoadClickMode ? "CLICK THE GROUND FOR THE ROAD" : "DRAW ROAD", HorizontalAlignment = HorizontalAlignment.Stretch };
        if (Viewport.RoadClickMode) drawRoad.Classes.Add("accent");
        drawRoad.Click += (_, _) =>
        {
            EnsureTerrain();
            Viewport.RoadClickMode = true;
            Viewport.PropClickMode = false;
            _pendingPropKind = "";
            _session.Log("Click the ground to draw a road, then Finish Road.");
            BuildMapCreator();
        };
        var finishRoad = new Button { Content = "FINISH ROAD", HorizontalAlignment = HorizontalAlignment.Stretch };
        finishRoad.Click += (_, _) =>
        {
            FinishRoad();
            BuildMapCreator();
        };
        MapCreatorHost.Children.Add(drawRoad);
        MapCreatorHost.Children.Add(finishRoad);
        var addProp = new Button { Content = "ADD PROP", HorizontalAlignment = HorizontalAlignment.Stretch };
        addProp.Click += (_, _) => ArmProp("Building");
        MapCreatorHost.Children.Add(addProp);
        var props = new WrapPanel();
        foreach (var kind in new[] { "Building", "Garage", "Tree", "Barrier", "Lamp" })
        {
            var captured = kind;
            var button = new Button { Content = captured };
            if (captured == _pendingPropKind) button.Classes.Add("accent");
            button.Click += (_, _) => ArmProp(captured);
            props.Children.Add(button);
        }
        MapCreatorHost.Children.Add(props);
        if (ModeBox.SelectedIndex > 0)
        {
            MapCreatorHost.Children.Add(ShapeSlider("Sun", 0, 360, map.SunAzimuth, v => map.SunAzimuth = (float)v));
            MapCreatorHost.Children.Add(ShapeSlider("Water", 0, 20, map.WaterHeight, v =>
            {
                map.WaterHeight = (float)v;
                Viewport.RequestRedraw();
            }));
        }
        var export = new Button
        {
            Content = "EXPORT MAP",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        export.Click += (_, _) => _ = ExportMapAsync(false);
        MapCreatorHost.Children.Add(export);
    }

    private Button MapBrushButton(string label, TerrainBrush brush)
    {
        var button = new Button { Content = label };
        if (Viewport.TerrainBrush == brush && !Viewport.RoadClickMode && !Viewport.PropClickMode)
            button.Classes.Add("accent");
        button.Click += (_, _) =>
        {
            SetTerrainBrush(brush);
            Viewport.PropClickMode = false;
            _pendingPropKind = "";
            BuildMapCreator();
        };
        return button;
    }

    private void ArmProp(string kind)
    {
        EnsureTerrain();
        _pendingPropKind = kind;
        Viewport.PropClickMode = true;
        Viewport.RoadClickMode = false;
        _session.Log("Click the terrain to place a " + kind.ToLowerInvariant() + ".");
        BuildMapCreator();
    }

    private void PlacePendingProp(Vector3 point)
    {
        var z = _session.Project.Map.Sample(point.X, point.Y);
        if (_importedPropMesh != null)
        {
            _session.Project.Map.Props.Add(new MapProp
            {
                Name = string.IsNullOrWhiteSpace(_importedPropName) ? "Imported Structure" : _importedPropName,
                SourcePath = _importedPropPath,
                Position = new Vector3(point.X, point.Y, z),
                Mesh = _importedPropMesh
            });
            _session.Log("Placed " + _importedPropName + ".");
            _importedPropMesh = null;
            _importedPropName = "";
            _importedPropPath = "";
            Viewport.PropClickMode = false;
        }
        else if (!string.IsNullOrWhiteSpace(_pendingPropKind))
        {
            _session.Project.Map.Props.Add(new MapProp
            {
                Name = _pendingPropKind + " " + (_session.Project.Map.Props.Count + 1),
                Position = new Vector3(point.X, point.Y, z),
                Mesh = MapPropFactory.Create(_pendingPropKind)
            });
            _session.Log("Placed " + _pendingPropKind + ".");
        }
        else return;
        Viewport.RequestRedraw();
        BuildMapCreator();
    }
}
