// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;
using BMS.Viewport;

namespace BMS.App;

public partial class MainWindow
{
    private bool _scratchStudio;
    private bool _fixturePanel = true;
    private string _fixtureTab = "Headlights";
    private string _fixtureSource = "Built-In";
    private string? _armedFixture;
    private bool _fixtureDrag;
    private float _fixtureSize = 1f;
    private float _wheelSize = 1f;
    private float _wheelOffset;
    private string _wheelStyle = "wheel_sport_5spoke";
    private int _fixturePage;
    private const int FixturePageSize = 30;
    private FixtureDef? _dragFixture;
    private FixtureDef? _activeDragFixture;
    private Point _dragStart;
    private bool _fixtureDragMoved;
    private Vector3 _liveFixturePoint;
    private Vector3 _liveFixtureNormal;
    private bool _liveFixtureHit;
    private EditableMesh? _previewMount;
    private EditableMesh? _previewMirrorMount;
    private readonly Dictionary<string, Border> _fixtureCards = new(StringComparer.OrdinalIgnoreCase);
    private string _fixtureHint = "";

    private bool InCarStudio =>
        !_mapStudio && !_aircraft && (_builtCar || _automation || _scratchStudio || BodyObject() != null);

    private void WireFixtures()
    {
        StudioMoldButton.Click += (_, _) => EnterStudioMold();
        StudioFixturesButton.Click += (_, _) =>
        {
            _fixturePanel = true;
            _session.EditMode = EditMode.Object;
            Viewport.FixturePlaceMode = false;
            ApplySimpleChrome();
        };
        StudioPaintButton.Click += (_, _) => EnterStudioPaint();
        BlueprintGuidesButton.Click += (_, _) =>
        {
            _session.Project.ShowBlueprint = !_session.Project.ShowBlueprint;
            BlueprintGuidesButton.Content = _session.Project.ShowBlueprint ? "Hide Blueprint Guides" : "Show Blueprint Guides";
            Viewport.RequestRedraw();
        };
        FixtureMirrorDefault.IsCheckedChanged += (_, _) => { };
        FixtureDragButton.Click += (_, _) =>
        {
            _fixtureDrag = !_fixtureDrag;
            Viewport.FixtureDragMode = _fixtureDrag;
            FixtureDragButton.Classes.Set("accent", _fixtureDrag);
        };
        FixtureSizeDown.Click += (_, _) => NudgeFixtureSize(-0.08f);
        FixtureSizeUp.Click += (_, _) => NudgeFixtureSize(0.08f);
        FixtureSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name == nameof(Slider.Value))
                ApplyFixtureSize((float)FixtureSizeSlider.Value);
        };
        FixtureRotateButton.Click += (_, _) => RotateSelectedFixture();
        FixtureMirrorButton.Click += (_, _) => ToggleSelectedMirror();
        FixtureSwapButton.Click += (_, _) => SwapSelectedFixture();
        FixtureDeleteButton.Click += (_, _) => DeleteSelectedFixture();
        WheelSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != nameof(Slider.Value)) return;
            _wheelSize = (float)WheelSizeSlider.Value;
            ApplyWheelTune();
        };
        WheelOffsetSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != nameof(Slider.Value)) return;
            _wheelOffset = (float)WheelOffsetSlider.Value;
            ApplyWheelTune();
        };

        Viewport.FixtureHovered += (point, normal) =>
        {
            if (_armedFixture == null && !_fixtureDrag) return;
            UpdateFixturePreview(point, normal);
        };
        AddHandler(PointerMovedEvent, OnWindowFixturePointer, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnWindowFixtureReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnWindowFixtureCaptureLost, RoutingStrategies.Tunnel);
        Viewport.FixturePlaced += (point, normal) => PlaceArmedFixture(point, normal);
        Viewport.FixtureDragged += (point, normal) => DragSelectedFixture(point, normal);
        Viewport.FixtureHoverMissed += OnFixtureHoverMissed;
        Viewport.FixturePlaceCanceled += CancelFixturePlacement;
        Viewport.ObjectPicked += id =>
        {
            if (id is Guid picked)
                SelectFixtureGroup(picked);
        };

        DragDrop.SetAllowDrop(Viewport, true);
        DragDrop.SetAllowDrop(ViewportStage, true);
        Viewport.AddHandler(DragDrop.DragOverEvent, OnFixtureDragOver);
        Viewport.AddHandler(DragDrop.DropEvent, OnFixtureDrop);
        Viewport.FixtureDragOver += OnFixtureDragOver;
        Viewport.FixtureDrop += OnFixtureDrop;
        ViewportStage.AddHandler(DragDrop.DragOverEvent, OnFixtureDragOver);
        ViewportStage.AddHandler(DragDrop.DropEvent, OnFixtureDrop);
        if (BeamNGVehicleCatalog.IsDetected(_session.Settings.BeamNGInstallFolder))
            _fixtureSource = "BeamNG";
        FixtureSearch.TextChanged += (_, _) =>
        {
            _fixturePage = 0;
            BuildFixtureList();
        };
        FixturePrev.Click += (_, _) =>
        {
            if (_fixturePage <= 0) return;
            _fixturePage--;
            BuildFixtureList();
        };
        FixtureNext.Click += (_, _) =>
        {
            _fixturePage++;
            BuildFixtureList();
        };
        BuildFixtureTabs();
    }

    private static EditableMesh CombineParts(IReadOnlyList<AssetPart> parts)
    {
        var mesh = new EditableMesh();
        foreach (var part in parts)
        {
            var start = mesh.Vertices.Count;
            foreach (var v in part.Mesh.Vertices)
                mesh.AddVertex(v.Position, v.Uv);
            foreach (var face in part.Mesh.Faces)
                mesh.AddFace(face.Indices.Select(i => i + start));
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private void BuildFixtureTabs()
    {
        FixtureTabs.Children.Clear();
        var builtIn = new Button { Content = "BUILT-IN FIXTURES", Padding = new Avalonia.Thickness(8, 4) };
        if (_fixtureSource == "Built-In") builtIn.Classes.Add("accent");
        builtIn.Click += (_, _) =>
        {
            _fixtureSource = "Built-In";
            _fixturePage = 0;
            BuildFixtureTabs();
        };
        FixtureTabs.Children.Add(builtIn);
        var custom = new Button { Content = "CUSTOM / BLUEPRINT", Padding = new Avalonia.Thickness(8, 4) };
        if (_fixtureSource == "Custom") custom.Classes.Add("accent");
        custom.Click += (_, _) =>
        {
            _fixtureSource = "Custom";
            _fixturePage = 0;
            _fixtureTab = CustomFixtureCatalogService.TabName;
            BuildFixtureTabs();
        };
        FixtureTabs.Children.Add(custom);
        if (BeamNGVehicleCatalog.IsDetected(_session.Settings.BeamNGInstallFolder) || BeamNGFixtureIndex.Ready)
        {
            var beamng = new Button { Content = "BEAMNG PARTS", Padding = new Avalonia.Thickness(8, 4) };
            if (_fixtureSource == "BeamNG") beamng.Classes.Add("accent");
            beamng.Click += (_, _) =>
            {
                _fixtureSource = "BeamNG";
                _fixturePage = 0;
                if (!BeamNGFixtureIndex.Ready)
                    BeamNGFixtureIndex.Start(_session.Settings.BeamNGInstallFolder);
                BuildFixtureTabs();
            };
            FixtureTabs.Children.Add(beamng);
        }
        if (_fixtureSource != "Custom")
        {
            foreach (var tab in FixtureCatalog.Tabs)
            {
                var captured = tab;
                var button = new Button { Content = captured, Padding = new Avalonia.Thickness(8, 4) };
                if (captured == _fixtureTab) button.Classes.Add("accent");
                button.Click += (_, _) =>
                {
                    _fixtureTab = captured;
                    _fixturePage = 0;
                    BuildFixtureTabs();
                    BuildFixtureList();
                };
                FixtureTabs.Children.Add(button);
            }
        }
        BuildFixtureList();
    }

    private void BuildFixtureList()
    {
        FixtureListBox.Children.Clear();
        WheelTuneHost.IsVisible = _fixtureTab == "Wheels";
        IEnumerable<FixtureDef> fixtures = _fixtureSource == "Custom"
            ? CustomFixtureCatalogService.List()
            : _fixtureSource == "BeamNG"
            ? BeamNGFixtureIndex.InTab(_fixtureTab)
            : FixtureCatalog.InTab(_fixtureTab);
        var query = FixtureSearch.Text?.Trim() ?? "";
        if (query.Length > 0)
            fixtures = fixtures.Where(f => f.Label.Contains(query, StringComparison.OrdinalIgnoreCase));
        var list = fixtures.ToList();
        var pages = Math.Max(1, (int)Math.Ceiling(list.Count / (double)FixturePageSize));
        _fixturePage = Math.Clamp(_fixturePage, 0, pages - 1);
        FixturePageLabel.Text = list.Count == 0 ? "0" : $"{_fixturePage + 1} / {pages}";
        FixturePrev.IsEnabled = _fixturePage > 0;
        FixtureNext.IsEnabled = _fixturePage < pages - 1;
        if (_fixtureSource == "BeamNG" && !BeamNGFixtureIndex.Ready)
        {
            FixtureListBox.Children.Add(new TextBlock
            {
                Text = "Indexing BeamNG parts from your install...",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Foreground = Avalonia.Media.Brushes.Gray
            });
        }
        _fixtureCards.Clear();
        foreach (var fixture in list.Skip(_fixturePage * FixturePageSize).Take(FixturePageSize))
        {
            var captured = fixture;
            var image = new Image
            {
                Width = FixtureThumbnails.Width,
                Height = FixtureThumbnails.Height,
                MinHeight = FixtureThumbnails.Height,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                Source = FixtureThumbnails.Cached(captured.Id) ?? FixtureThumbnails.PlaceholderBitmap(captured)
            };
            FixtureThumbnails.Request(captured, bitmap => image.Source = bitmap);
            var name = new TextBlock
            {
                Text = captured.Label,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                FontSize = 11,
                Foreground = Brushes.White,
                Margin = new Thickness(4, 4, 4, 2),
                MaxWidth = 140
            };
            var card = new Border
            {
                Width = 148,
                Margin = new Thickness(3),
                Padding = new Thickness(4),
                Background = new SolidColorBrush(Color.Parse("#1A1D22")),
                BorderBrush = new SolidColorBrush(Color.Parse(_armedFixture == captured.Id ? "#FF6B1A" : "#2E323D")),
                BorderThickness = new Thickness(_armedFixture == captured.Id ? 2 : 1),
                CornerRadius = new CornerRadius(8),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel { Children = { image, name } },
                Tag = captured.Id
            };
            card.AddHandler(PointerPressedEvent, (_, e) => BeginFixturePointer(captured, card, e), RoutingStrategies.Tunnel);
            _fixtureCards[captured.Id] = card;
            FixtureListBox.Children.Add(card);
        }
    }

    private void BeginFixturePointer(FixtureDef fixture, Border card, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
        _activeDragFixture = fixture;
        _dragFixture = fixture;
        _dragStart = e.GetPosition(this);
        _fixtureDragMoved = false;
        _liveFixtureHit = false;
        // Capture on the window. A ScrollViewer cancels capture taken by a card inside it.
        e.Handled = true;
        e.Pointer.Capture(this);
        ArmFixture(fixture, rebuildList: false);
    }

    private void OnWindowFixturePointer(object? sender, PointerEventArgs e)
    {
        if (_activeDragFixture != null || _dragFixture != null)
        {
            MoveFixturePointer(e);
            return;
        }
        if (_armedFixture == null || !Viewport.FixturePlaceMode) return;
        HoverArmedFixture(e);
    }

    private void OnWindowFixtureReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_activeDragFixture == null && _dragFixture == null) return;
        EndFixturePointer(e);
    }

    private void OnWindowFixtureCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        // Window tunnel moves and releases keep the drag alive if a child tries to steal capture.
        _ = e;
    }

    private void MoveFixturePointer(PointerEventArgs e)
    {
        if ((_activeDragFixture ?? _dragFixture) == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var pos = e.GetPosition(this);
        if (!_fixtureDragMoved && Math.Abs(pos.X - _dragStart.X) + Math.Abs(pos.Y - _dragStart.Y) < 6)
            return;
        _fixtureDragMoved = true;
        HoverArmedFixture(e);
        e.Handled = true;
    }

    private void HoverArmedFixture(PointerEventArgs e)
    {
        var overlay = Viewport.HitTarget;
        var pt = e.GetPosition(overlay);
        var name = FindFixture(_armedFixture ?? _activeDragFixture?.Id ?? _dragFixture?.Id ?? "")?.Label ?? "fixture";
        if (overlay.Bounds.Width > 0 && overlay.Bounds.Height > 0
            && pt.X >= 0 && pt.Y >= 0 && pt.X <= overlay.Bounds.Width && pt.Y <= overlay.Bounds.Height
            && Viewport.UpdateLiveFixturePreview(pt, out var point, out var normal))
        {
            _liveFixtureHit = true;
            _liveFixturePoint = point;
            _liveFixtureNormal = normal;
            SetFixtureHint($"Placing [{name}] — snapped to car body ({point.X:0.00}, {point.Y:0.00}, {point.Z:0.00})");
            UpdateFixturePreview(point, normal);
            return;
        }
        _liveFixtureHit = false;
        Viewport.PreviewMesh = null;
        Viewport.PreviewMirrorMesh = null;
        Viewport.RequestRedraw();
        SetFixtureHint($"Drag over the car body to place [{name}]");
    }

    private void EndFixturePointer(PointerReleasedEventArgs e)
    {
        var fixture = _activeDragFixture ?? _dragFixture;
        var dragged = _fixtureDragMoved;
        _activeDragFixture = null;
        _dragFixture = null;
        _fixtureDragMoved = false;
        e.Pointer.Capture(null);
        if (fixture == null) return;
        if (!dragged)
        {
            HighlightArmedCards();
            SetFixtureHint("Selected — click anywhere on the car to place " + fixture.Label + ". Right-click or Esc cancels.");
            e.Handled = true;
            return;
        }
        var overlay = Viewport.HitTarget;
        var pt = e.GetPosition(overlay);
        var inside = overlay.Bounds.Width > 0 && overlay.Bounds.Height > 0
            && pt.X >= 0 && pt.Y >= 0 && pt.X <= overlay.Bounds.Width && pt.Y <= overlay.Bounds.Height;
        if (fixture.Wheel)
        {
            if (inside) ArmFixture(fixture, rebuildList: false);
            e.Handled = true;
            return;
        }
        if (inside && Viewport.UpdateLiveFixturePreview(pt, out var point, out var normal))
        {
            _armedFixture = fixture.Id;
            PlaceArmedFixture(point, normal);
            Viewport.CommitLiveFixturePreview();
        }
        else if (inside && _liveFixtureHit)
        {
            _armedFixture = fixture.Id;
            PlaceArmedFixture(_liveFixturePoint, _liveFixtureNormal);
            Viewport.CommitLiveFixturePreview();
        }
        else
        {
            Viewport.PreviewMesh = null;
            Viewport.PreviewMirrorMesh = null;
            Viewport.FixturePlaceMode = true;
            _armedFixture = fixture.Id;
            HighlightArmedCards();
            SetFixtureHint($"Drag over the car body to place [{fixture.Label}]");
            Viewport.RequestRedraw();
        }
        _liveFixtureHit = false;
        e.Handled = true;
    }

    private bool OverViewport(Point pt)
    {
        var overlay = Viewport.HitTarget;
        return overlay.Bounds.Width > 0 && overlay.Bounds.Height > 0
            && pt.X >= 0 && pt.Y >= 0 && pt.X <= overlay.Bounds.Width && pt.Y <= overlay.Bounds.Height;
    }

    private void HighlightArmedCards()
    {
        foreach (var pair in _fixtureCards)
        {
            var armed = pair.Key.Equals(_armedFixture, StringComparison.OrdinalIgnoreCase);
            pair.Value.BorderBrush = new SolidColorBrush(Color.Parse(armed ? "#FF6B1A" : "#2E323D"));
            pair.Value.BorderThickness = new Thickness(armed ? 2 : 1);
            if (pair.Value.Child is StackPanel stack && stack.Children.Count > 1 && stack.Children[1] is TextBlock label)
            {
                var def = FindFixture(pair.Key);
                label.Text = armed && def != null
                    ? def.Label + "\nSelected — click anywhere on the car to place"
                    : def?.Label ?? pair.Key;
            }
        }
    }

    private void SetFixtureHint(string hint)
    {
        _fixtureHint = hint;
        if (StatusText != null)
            StatusText.Text = hint + "  ·  " + GpuStatus();
    }

    private void OnFixtureHoverMissed()
    {
        if (_armedFixture == null && _dragFixture == null && _activeDragFixture == null) return;
        var name = FindFixture(_armedFixture ?? _activeDragFixture?.Id ?? _dragFixture?.Id ?? "")?.Label ?? "fixture";
        SetFixtureHint($"Drag over the car body to place [{name}]");
    }

    private void CancelFixturePlacement()
    {
        _dragFixture = null;
        _activeDragFixture = null;
        _fixtureDragMoved = false;
        _liveFixtureHit = false;
        _armedFixture = null;
        _previewMount = null;
        _previewMirrorMount = null;
        Viewport.PreviewMesh = null;
        Viewport.PreviewMirrorMesh = null;
        Viewport.FixturePlaceMode = false;
        _fixtureHint = "";
        HighlightArmedCards();
        Viewport.RequestRedraw();
        _session.Log("Fixture placement cancelled.");
    }

    private static FixtureDef? FindFixture(string id) =>
        FixtureCatalog.Find(id) ?? CustomFixtureCatalogService.Find(id) ?? BeamNGFixtureIndex.Find(id);

    private void ArmFixture(FixtureDef fixture) => ArmFixture(fixture, rebuildList: true);

    private void ArmFixture(FixtureDef fixture, bool rebuildList)
    {
        if (fixture.Wheel)
        {
            _wheelStyle = fixture.Id;
            _session.Edit("Swap wheels", () =>
                BlueprintTemplateBuilder.ReplaceWheels(_session.Project, fixture, _wheelSize, _wheelOffset, "Placed from the fixture menu."));
            Viewport.RequestRedraw();
            _session.Log(fixture.Label + " mounted on all four hubs.");
            return;
        }

        _armedFixture = fixture.Id;
        Viewport.FixturePlaceMode = true;
        Viewport.EditMode = EditMode.Object;
        _session.EditMode = EditMode.Object;
        try
        {
            EditableMesh preview;
            if (BeamNGLiveParts.IsLiveFile(fixture.File))
                preview = CombineParts(BeamNGLiveParts.Load(fixture.File));
            else if (CustomFixtureCatalogService.IsCustomFile(fixture.File) || fixture.Id.StartsWith("custom_", StringComparison.OrdinalIgnoreCase))
                preview = CombineParts(CustomFixtureCatalogService.Load(fixture.Id));
            else
                preview = StudioAssets.Combined(fixture.File);
            BlueprintTemplateBuilder.PrepareMountMesh(preview, fixture, false);
            _previewMount = preview;
            Viewport.PreviewMesh = null;
            Viewport.PreviewMirrorMesh = null;
            if (FixtureMirrorDefault.IsChecked == true && fixture.Paired)
            {
                var twin = BlueprintTemplateBuilder.CloneMesh(preview);
                BlueprintTemplateBuilder.MirrorX(twin);
                _previewMirrorMount = twin;
            }
            else
            {
                _previewMirrorMount = null;
            }
        }
        catch (Exception ex)
        {
            _session.Log(ex.Message);
        }
        if (rebuildList) BuildFixtureList();
        else HighlightArmedCards();
        SetFixtureHint("Selected — click anywhere on the car to place " + fixture.Label + ". Right-click or Esc cancels.");
        _session.Log("Click the car to place " + fixture.Label + ", or drag it onto the body.");
    }

    private void UpdateFixturePreview(Vector3 point, Vector3 normal)
    {
        var def = _armedFixture == null ? null : FindFixture(_armedFixture);
        Viewport.PreviewPosition = BlueprintTemplateBuilder.MountPoint(point, normal);
        Viewport.PreviewNormal = normal;
        if (def != null)
            Viewport.PreviewRotation = BlueprintTemplateBuilder.AlignMountEuler(normal);
        if (_previewMount != null)
        {
            var molded = BlueprintTemplateBuilder.CloneMesh(_previewMount);
            MoldMesh(molded, _previewMount, point, normal, def);
            Viewport.PreviewMesh = molded;
        }
        if (def != null && FixtureMirrorDefault.IsChecked == true && def.Paired && _previewMirrorMount != null)
        {
            var twinPoint = new Vector3(-point.X, point.Y, point.Z);
            var twinNormal = new Vector3(-normal.X, normal.Y, normal.Z);
            Viewport.PreviewMirrorPosition = BlueprintTemplateBuilder.MountPoint(twinPoint, twinNormal);
            Viewport.PreviewMirrorRotation = BlueprintTemplateBuilder.AlignMountEuler(twinNormal);
            var twin = BlueprintTemplateBuilder.CloneMesh(_previewMirrorMount);
            MoldMesh(twin, _previewMirrorMount, twinPoint, twinNormal, def);
            Viewport.PreviewMirrorMesh = twin;
        }
        else Viewport.PreviewMirrorMesh = null;
        Viewport.RequestRedraw();
    }

    private void PlaceArmedFixture(Vector3 point, Vector3 normal)
    {
        if (_armedFixture == null) return;
        var def = FindFixture(_armedFixture);
        if (def == null || def.Wheel) return;
        var mirror = FixtureMirrorDefault.IsChecked == true && def.Paired;
        _session.Edit("Place " + def.Label, () =>
        {
            var placed = BlueprintTemplateBuilder.PlaceFixture(_session.Project, def, point, normal, mirror, "Placed from the fixture menu.");
            foreach (var obj in placed)
                obj.Transform.Scale = new Vector3(_fixtureSize);
            MoldPlaced(placed, def);
            if (placed.Count > 0) SelectFixtureGroup(placed[0].Id);
            else _session.Log("Could not load " + def.Label + " to place it on the car.");
        });
        Viewport.PreviewMesh = null;
        Viewport.PreviewMirrorMesh = null;
        _previewMount = null;
        _previewMirrorMount = null;
        Viewport.FixturePlaceMode = false;
        _armedFixture = null;
        Viewport.SceneVersion = _session.SceneVersion;
        Viewport.CommitLiveFixturePreview();
        Viewport.RequestRedraw();
        UpdateFixtureChrome();
        HighlightArmedCards();
        _fixtureHint = "";
    }

    private void OnFixtureDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains("bms-fixture") ? DragDropEffects.Copy : DragDropEffects.None;
        if (e.Data.Get("bms-fixture") is string id)
        {
            _armedFixture = id;
            var pos = e.GetPosition(Viewport.HitTarget);
            if (OverViewport(pos) && Viewport.TryPlacePoint(pos, out var point, out var normal, out _))
                UpdateFixturePreview(point, normal);
        }
        e.Handled = true;
    }

    private void OnFixtureDrop(object? sender, DragEventArgs e)
    {
        if (e.Handled) return;
        if (e.Data.Get("bms-fixture") is not string id) return;
        var def = FindFixture(id);
        if (def == null) return;
        if (def.Wheel)
        {
            ArmFixture(def);
            e.Handled = true;
            return;
        }
        _armedFixture = id;
        var pos = e.GetPosition(Viewport.HitTarget);
        if (OverViewport(pos) && Viewport.TryPlacePoint(pos, out var point, out var normal, out _))
            PlaceArmedFixture(point, normal);
        e.Handled = true;
    }

    private void SelectFixtureGroup(Guid id)
    {
        var obj = _session.Project.Find(id);
        if (obj == null || string.IsNullOrWhiteSpace(obj.FixtureGroup)) 
        {
            UpdateFixtureChrome();
            return;
        }
        foreach (var part in _session.Project.Objects)
            part.Selected = part.FixtureGroup == obj.FixtureGroup;
        UpdateFixtureChrome();
    }

    private IEnumerable<SceneObject> SelectedFixtureParts()
    {
        var selected = _session.Project.Objects.FirstOrDefault(o => o.Selected && !string.IsNullOrWhiteSpace(o.FixtureGroup));
        if (selected == null) return Array.Empty<SceneObject>();
        return _session.Project.Objects.Where(o => o.FixtureGroup == selected.FixtureGroup);
    }

    private void UpdateFixtureChrome()
    {
        var parts = SelectedFixtureParts().ToList();
        FixtureFloatBar.IsVisible = InCarStudio && parts.Count > 0;
        if (parts.Count > 0)
            _fixtureSize = parts[0].Transform.Scale.X <= 0 ? 1f : parts[0].Transform.Scale.X;
    }

    private void NudgeFixtureSize(float delta) => ApplyFixtureSize(Math.Clamp(_fixtureSize + delta, 0.5f, 1.8f));

    private void ApplyFixtureSize(float size)
    {
        var parts = SelectedFixtureParts().ToList();
        if (parts.Count == 0) return;
        _fixtureSize = size;
        foreach (var part in parts)
            part.Transform.Scale = new Vector3(size);
        Viewport.RequestRedraw();
    }

    private void RotateSelectedFixture()
    {
        var parts = SelectedFixtureParts().ToList();
        if (parts.Count == 0) return;
        _session.Edit("Rotate fixture", () =>
        {
            foreach (var part in parts)
            {
                var r = part.Transform.RotationDegrees;
                r.Z += 15f;
                part.Transform.RotationDegrees = r;
            }
        });
        Viewport.RequestRedraw();
    }

    private void ToggleSelectedMirror()
    {
        var parts = SelectedFixtureParts().ToList();
        if (parts.Count == 0) return;
        var def = FindFixture(parts[0].FixtureId);
        if (def == null || !def.Paired) return;
        var origin = parts[0].Transform.Translation;
        var twin = _session.Project.Objects.Where(o => o.FixtureId == def.Id && o.FixtureGroup != parts[0].FixtureGroup)
            .FirstOrDefault(o => MathF.Abs(o.Transform.Translation.X + origin.X) < 0.08f && MathF.Abs(o.Transform.Translation.Y - origin.Y) < 0.12f);
        _session.Edit("Mirror fixture", () =>
        {
            if (twin != null)
            {
                var group = twin.FixtureGroup;
                _session.Project.Objects.RemoveAll(o => o.FixtureGroup == group);
            }
            else
            {
                var point = new Vector3(-origin.X, origin.Y, origin.Z);
                BlueprintTemplateBuilder.PlaceFixture(_session.Project, def, point, new Vector3(-1, 0, 0) * MathF.Sign(origin.X == 0 ? 1 : origin.X) * -1f, false, "Placed from the fixture menu.");
            }
        });
        Viewport.RequestRedraw();
    }

    private void SwapSelectedFixture()
    {
        var parts = SelectedFixtureParts().ToList();
        if (parts.Count == 0) return;
        var current = FindFixture(parts[0].FixtureId);
        if (current == null) return;
        var options = (current.File.StartsWith("beamng:", StringComparison.OrdinalIgnoreCase)
            ? BeamNGFixtureIndex.InTab(current.CategoryTab)
            : FixtureCatalog.InTab(current.CategoryTab)).Where(f => !f.Wheel).ToList();
        if (options.Count == 0) return;
        var index = options.FindIndex(f => f.Id == current.Id);
        var next = options[(index + 1) % options.Count];
        var point = parts[0].Transform.Translation;
        var side = parts[0].Properties.Side;
        _session.Edit("Swap fixture", () =>
        {
            var group = parts[0].FixtureGroup;
            _session.Project.Objects.RemoveAll(o => o.FixtureGroup == group);
            var normal = current.OutwardY == 0 ? (point.X >= 0 ? Vector3.UnitX : -Vector3.UnitX) : new Vector3(0, current.OutwardY, 0);
            BlueprintTemplateBuilder.PlaceFixture(_session.Project, next, point, normal, false, "Placed from the fixture menu.");
            _ = side;
        });
        Viewport.RequestRedraw();
        UpdateFixtureChrome();
    }

    private void DeleteSelectedFixture()
    {
        var parts = SelectedFixtureParts().ToList();
        if (parts.Count == 0) return;
        _session.Edit("Delete fixture", () =>
        {
            var group = parts[0].FixtureGroup;
            _session.Project.Objects.RemoveAll(o => o.FixtureGroup == group);
        });
        Viewport.RequestRedraw();
        UpdateFixtureChrome();
    }

    private void DragSelectedFixture(Vector3 point, Vector3 normal)
    {
        var parts = SelectedFixtureParts().ToList();
        if (parts.Count == 0) return;
        var euler = BlueprintTemplateBuilder.AlignMountEuler(normal);
        var snapped = BlueprintTemplateBuilder.MountPoint(point, normal);
        foreach (var part in parts)
        {
            part.Transform.Translation = snapped;
            part.Transform.RotationDegrees = euler;
        }
        MoldPlaced(parts, FindFixture(parts[0].FixtureId), point, normal);
        Viewport.RequestRedraw();
    }

    private void MoldPlaced(IReadOnlyList<SceneObject> parts, FixtureDef? def, Vector3? point = null, Vector3? normal = null)
    {
        if (parts.Count == 0) return;
        var sources = parts.Select(p => p.MountMesh ?? p.Mesh).ToList();
        var footprint = FixtureMolder.Footprint(sources);
        var strength = FixtureMolder.StrengthFor(def?.CategoryTab, def?.Wheel == true);
        foreach (var part in parts)
        {
            var source = part.MountMesh ?? BlueprintTemplateBuilder.CloneMesh(part.Mesh);
            part.MountMesh ??= BlueprintTemplateBuilder.CloneMesh(source);
            Vector3 hit;
            Vector3 n;
            if (point is Vector3 placedPoint && normal is Vector3 placedNormal)
            {
                hit = placedPoint;
                n = placedNormal;
            }
            else
            {
                n = Vector3.TransformNormal(Vector3.UnitZ, part.Transform.ToMatrix());
                if (n.LengthSquared() > 1e-8f) n = Vector3.Normalize(n);
                else n = Vector3.UnitZ;
                hit = part.Transform.Translation - n * 0.004f;
            }
            var mount = BlueprintTemplateBuilder.MountMatrix(hit, n);
            FixtureMolder.Mold(part.Mesh, source, mount, hit, n, footprint, BodyRay, strength);
        }
    }

    private void MoldMesh(EditableMesh dest, EditableMesh source, Vector3 point, Vector3 normal, FixtureDef? def)
    {
        var strength = FixtureMolder.StrengthFor(def?.CategoryTab, def?.Wheel == true);
        var mount = BlueprintTemplateBuilder.MountMatrix(point, normal);
        FixtureMolder.Mold(dest, source, mount, point, normal, FixtureMolder.Footprint(new[] { source }), BodyRay, strength);
    }

    private bool BodyRay(Vector3 origin, Vector3 direction, out Vector3 point, out Vector3 normal) =>
        Viewport.TryBodySurface(Viewport.LastPlaceHitId, origin, direction, out point, out normal)
        || Viewport.TryBodySurface(Guid.Empty, origin, direction, out point, out normal);

    private void ApplyWheelTune()
    {
        var def = FindFixture(_wheelStyle) ?? FixtureCatalog.Find("wheel_sport_5spoke");
        if (def == null) return;
        BlueprintTemplateBuilder.ReplaceWheels(_session.Project, def, _wheelSize, _wheelOffset, "Placed from the fixture menu.");
        Viewport.RequestRedraw();
    }

    private void EnterStudioMold()
    {
        _fixturePanel = true;
        _session.EditMode = EditMode.Mold;
        Viewport.EditMode = EditMode.Mold;
        Viewport.FixturePlaceMode = false;
        Viewport.Brush = SculptBrush.Grab;
        var body = BodyObject();
        if (body != null) _session.Project.SelectOnly(body.Id);
        if (_latticeRest.Count == 0) SnapshotLatticeRest();
        Viewport.ShowLattice = true;
        RefreshLatticeCage();
        _session.Log("Mold mode. Drag the lattice cage or the body. Right-drag rotates the view.");
        ApplySimpleChrome();
    }

    private void EnterStudioPaint()
    {
        _fixturePanel = true;
        _session.EditMode = EditMode.Object;
        Viewport.FixturePlaceMode = false;
        if (_automation)
        {
            SetAutomationStep(2);
            return;
        }
        AutomationHost.IsVisible = true;
        AutomationHost.Children.Clear();
        AutomationHost.Children.Add(new TextBlock { Text = "PAINT", FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Brushes.White });
        BuildPaintStep();
        ApplySimpleChrome();
    }

    private void ShowCarStudioChrome()
    {
        var studio = InCarStudio;
        StudioMoldButton.IsVisible = studio;
        StudioFixturesButton.IsVisible = studio;
        StudioPaintButton.IsVisible = studio;
        OpenInBlenderButton.IsVisible = studio;
        RenderShowroomButton.IsVisible = studio;
        BlueprintGuidesButton.IsVisible = studio && _session.Project.Blueprint != null;
        FixturePanel.IsVisible = studio && _fixturePanel;
        if (studio)
        {
            DesignerRight.IsVisible = false;
            ViewportToolbar.IsVisible = true;
            TopExportButton.Content = "EXPORT TO BEAMNG";
            if (_builtCar) WorkspaceTitle.Text = "CAR STUDIO";
            BuildFixtureTabs();
            UpdateFixtureChrome();
        }
        else
        {
            FixturePanel.IsVisible = false;
            FixtureFloatBar.IsVisible = false;
        }
    }

    private void BuildScratchStudio()
    {
        if (!_scratchStudio) return;
        AutomationHost.IsVisible = true;
        AutomationHost.Children.Clear();
        AutomationHost.Children.Add(new TextBlock { Text = "START FROM SCRATCH", FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Brushes.White });
        AutomationHost.Children.Add(MutedText("Place a Blender starter body, mold it, then drag fixtures from the menu on the right."));
        foreach (var style in new[] { "Coupe", "Sedan", "Muscle", "Hatchback", "SUV", "Pickup Truck", "Supercar", "Van", "Off-Road" })
        {
            var captured = style;
            var button = new Button { Content = captured, HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (_, _) => PlaceStarterBody(captured);
            AutomationHost.Children.Add(button);
        }
    }
}
