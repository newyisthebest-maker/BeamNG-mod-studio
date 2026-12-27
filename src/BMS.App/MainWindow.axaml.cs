// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BMS.Blueprint;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;
using BMS.ScriptingAI;
using BMS.Viewport;

namespace BMS.App;

public partial class MainWindow : Window
{
    private readonly StudioSession _session = new();
    private bool _refreshing;
    private bool _consoleVisible = true;
    private bool _quickStartDismissed;
    private int _tutorialStep;
    private int _lastPokeCount = -1;

    public MainWindow()
    {
        InitializeComponent();
        Viewport.Project = _session.Project;
        Viewport.ObjectPicked += OnObjectPicked;
        Viewport.VertexPicked += OnVertexPicked;
        Viewport.SculptStrokeStarted += () => _session.BeginEdit("Mold stroke");
        Viewport.SculptStrokeFinished += () => Dispatcher.UIThread.Post(() =>
        {
            _session.CommitEdit();
            _session.Log("Molded the mesh. Ctrl+Z undoes the whole stroke.");
        });
        Viewport.SculptCanceled += () => Dispatcher.UIThread.Post(() => _session.CancelEdit());
        Viewport.RendererChanged += name => Dispatcher.UIThread.Post(() =>
        {
            RendererLabel.Text = name;
            RefreshUi();
        });
        _session.Changed += () => Dispatcher.UIThread.Post(RefreshUi);
        _session.Recovery.Start(() => _session.Project, () => _session.FilePath, () => _session.IsDirty,
            TimeSpan.FromSeconds(_session.Settings.AutosaveSeconds));

        Wire();
        WirePhases();
        WireHome();
        WireFixtures();
        ModeBox.SelectedIndex = (int)_session.Settings.Mode;
        DepthBox.Text = _session.Settings.DefaultExtrudeDepth.ToString("0.###", CultureInfo.InvariantCulture);
        GridBox.IsChecked = _session.Settings.ShowGrid;
        AxesBox.IsChecked = _session.Settings.ShowAxes;
        Viewport.ShowGrid = _session.Settings.ShowGrid;
        Viewport.ShowAxes = _session.Settings.ShowAxes;
        Viewport.MeasurementChanged += text => Dispatcher.UIThread.Post(() =>
        {
            MeasureLabel.Text = text;
            _session.Log(text);
        });
        ApplyModeLayout();
        RefreshUi();
        var fpsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        fpsTimer.Tick += (_, _) =>
        {
            if (StatusText == null) return;
            var text = StatusText.Text ?? "";
            var marker = "  ·  GPU:";
            var cut = text.IndexOf(marker, StringComparison.Ordinal);
            if (cut >= 0) text = text[..cut];
            StatusText.Text = text + "  ·  " + GpuStatus();
        };
        fpsTimer.Start();
        Opened += async (_, _) =>
        {
            BeamNGFixtureIndex.Start(_session.Settings.BeamNGInstallFolder);
            BeamNGFixtureIndex.Changed += () => Dispatcher.UIThread.Post(() =>
            {
                if (FixturePanel.IsVisible) BuildFixtureTabs();
            });
            await OfferRecoveryAsync();
            ShowHome();
            ApplySimpleChrome();
            if (!_session.Settings.HasCompletedTutorial)
                ShowTutorial(0);
        };
        Closing += (_, _) =>
        {
            _session.Settings.Mode = (StudioMode)Math.Clamp(ModeBox.SelectedIndex, 0, 2);
            _session.Settings.ShowGrid = GridBox.IsChecked == true;
            _session.Settings.ShowAxes = AxesBox.IsChecked == true;
            _session.Settings.Save();
            if (!_session.IsDirty)
                _session.Recovery.MarkCleanShutdown();
        };
        AddHandler(DragDrop.DropEvent, OnDrop);
        DragDrop.SetAllowDrop(this, true);
        KeyDown += OnWindowKeyDown;
    }

    private void Wire()
    {
        NewButton.Click += async (_, _) => await NewAsync();
        OpenButton.Click += async (_, _) => await OpenAsync();
        SaveButton.Click += async (_, _) => await SaveAsync(false);
        SaveAsButton.Click += async (_, _) => await SaveAsync(true);
        ImportModelButton.Click += async (_, _) => await ImportModelAsync();
        OpenInBlenderButton.Click += async (_, _) => await OpenActiveBlendAsync();
        RenderShowroomButton.Click += async (_, _) => await RenderShowroomShotAsync();
        ViewportOpenBlenderButton.Click += async (_, _) => await OpenActiveBlendAsync();
        ViewportShowroomButton.Click += async (_, _) => await RenderShowroomShotAsync();
        Viewport.LatticePointMoved += (index, point) => Dispatcher.UIThread.Post(() => MoveLatticePoint(index, point));
        ExportObjButton.Click += async (_, _) => await ExportObjAsync();
        ImportBlueprintButton.Click += async (_, _) => await ImportBlueprintAsync();
        BlueprintImportAgain.Click += async (_, _) => await ImportBlueprintAsync();
        UndoButton.Click += (_, _) => { _session.Undo(); };
        RedoButton.Click += (_, _) => { _session.Redo(); };
        SettingsButton.Click += (_, _) => ShowSettingsOverlay();
        LicenseButton.Click += async (_, _) => await Dialogs.ShowMessage(this, "License", _session.License.Statement);
        TutorialButton.Click += (_, _) => ShowTutorial(0);
        TutorialBack.Click += (_, _) => ShowTutorial(_tutorialStep - 1);
        TutorialNext.Click += (_, _) => ShowTutorial(_tutorialStep + 1);
        TutorialSkip.Click += (_, _) => FinishTutorial();
        TutorialStart.Click += (_, _) => FinishTutorial();
        QuickStartScratch.Click += (_, _) =>
        {
            CreateSection.IsExpanded = true;
            Sketch.Focus();
            _session.Log("Draw a closed outline, then Make 3D from Drawing. Or use Create Sedan.");
        };
        QuickStartBlueprint.Click += async (_, _) => await OpenBlueprintWizardAsync();
        QuickStartModel.Click += async (_, _) => await OpenBlenderWizardAsync();
        BlueprintWizardButton.Click += async (_, _) => await OpenBlueprintWizardAsync();
        BlenderWizardButton.Click += async (_, _) => await OpenBlenderWizardAsync();
        ShowInteriorViewerButton.Click += (_, _) =>
        {
            _session.Project.ShowInteriorReference = true;
            RefreshInteriorViewer();
        };
        InteriorViewerHide.Click += (_, _) =>
        {
            _session.Project.ShowInteriorReference = false;
            InteriorViewer.IsVisible = false;
        };
        InteriorViewerLoad.Click += async (_, _) => await LoadInteriorPhotoAsync();
        QuickStartDismiss.Click += (_, _) =>
        {
            _quickStartDismissed = true;
            QuickStartCard.IsVisible = false;
        };
        ModeBox.SelectionChanged += (_, _) =>
        {
            if (_refreshing) return;
            _session.Settings.Mode = (StudioMode)Math.Clamp(ModeBox.SelectedIndex, 0, 2);
        ApplyModeLayout();
        ApplySimpleChrome();
        RefreshUi();
    };

        CloseLoopButton.Click += (_, _) => Sketch.CloseLoop();
        ClearSketchButton.Click += (_, _) => Sketch.ClearSketch();
        ExtrudeSketchButton.Click += (_, _) => ExtrudeSketch();
        BoxButton.Click += (_, _) => RunCommand("create box 1.8 4.4 1.4");
        PlaneButton.Click += (_, _) => RunCommand("create plane 2 4");
        CylinderButton.Click += (_, _) => RunCommand("create cylinder 0.33 0.22");
        ChipSedan.Click += (_, _) => RunCommand("create sedan 4.6");
        ChipCoupe.Click += (_, _) => RunCommand("create coupe 4.4");
        ChipTruck.Click += (_, _) => RunCommand("create truck 5.2");
        BarSedan.Click += (_, _) => RunCommand("create sedan 4.6");
        BarCoupe.Click += (_, _) => RunCommand("create coupe 4.4");
        BarTruck.Click += (_, _) => RunCommand("create truck 5.2");
        BarLowerRoof.Click += (_, _) => RunCommand("lower roofline 0.06");
        BarFlareRear.Click += (_, _) => RunCommand("flare rear 0.15");
        BarMirror.Click += (_, _) => RunCommand("mirror x");
        BarClassify.Click += (_, _) => RunCommand("auto classify");
        SaveProfileButton.Click += (_, _) => SaveProfile();
        LoftButton.Click += (_, _) => RunCommand("loft profiles");
        SweepButton.Click += (_, _) => RunCommand("sweep dash");
        ClearProfilesButton.Click += (_, _) =>
        {
            _session.Edit("Clear profiles", () => _session.Project.Profiles.Clear());
            _session.Log("Cleared saved profiles.");
        };
        NudgeLeftButton.Click += (_, _) => RunCommand("move 0.1 0 0");
        NudgeRightButton.Click += (_, _) => RunCommand("move -0.1 0 0");
        NudgeForwardButton.Click += (_, _) => RunCommand("move 0 -0.1 0");
        NudgeBackButton.Click += (_, _) => RunCommand("move 0 0.1 0");
        NudgeUpButton.Click += (_, _) => RunCommand("move 0 0 0.1");
        NudgeDownButton.Click += (_, _) => RunCommand("move 0 0 -0.1");
        BeginnerRotateButton.Click += (_, _) => RunCommand("rotate 0 0 15");
        BeginnerBiggerButton.Click += (_, _) => RunCommand("scale 1.1 1.1 1.1");
        BeginnerSmallerButton.Click += (_, _) => RunCommand("scale 0.9 0.9 0.9");
        CutWindowButton.Click += (_, _) => RunCommand($"cut window {CutWidthBox.Text} {CutHeightBox.Text}");
        CutArchButton.Click += (_, _) => RunCommand($"cut wheel arch {CutRadiusBox.Text}");
        CutBoxButton.Click += (_, _) => RunCommand($"cut box {CutWidthBox.Text} {CutWidthBox.Text} {CutHeightBox.Text}");
        CutCylinderButton.Click += (_, _) => RunCommand($"cut cylinder {CutRadiusBox.Text}");
        CutPlaneButton.Click += (_, _) =>
        {
            var axis = CutPlaneAxisBox.SelectedIndex switch { 1 => "y", 2 => "z", _ => "x" };
            RunCommand($"cut plane {axis} {CutPlaneOffsetBox.Text}");
        };
        CabinOffsetButton.Click += (_, _) =>
        {
            if (!float.TryParse(CabinThicknessBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mm))
            {
                _session.Log("Cabin wall thickness must be a number of millimeters.");
                return;
            }
            RunCommand("cabin offset " + (mm / 1000f).ToString("0.###", CultureInfo.InvariantCulture));
        };
        AlignGroundButton.Click += (_, _) => RunCommand("align ground");
        CenterXButton.Click += (_, _) => RunCommand("center x");
        HideRoofBox.IsCheckedChanged += (_, _) => SetProjectFlag(() => _session.Project.HideRoof = HideRoofBox.IsChecked == true);
        HalfCarBox.IsCheckedChanged += (_, _) => SetProjectFlag(() => _session.Project.HalfCarCutaway = HalfCarBox.IsChecked == true);
        GuidesBox.IsCheckedChanged += (_, _) => SetProjectFlag(() => _session.Project.ShowErgonomicGuides = GuidesBox.IsChecked == true);
        PokeBox.IsCheckedChanged += (_, _) =>
        {
            SetProjectFlag(() => _session.Project.ShowPokeHighlights = PokeBox.IsChecked == true);
            RefreshPokeCheck();
        };
        MeasureBox.IsCheckedChanged += (_, _) =>
        {
            Viewport.MeasureMode = MeasureBox.IsChecked == true;
            Viewport.ClearMeasurement();
            MeasureLabel.Text = Viewport.MeasureMode ? "Ruler on. Click two points on the mesh." : SizeReadout();
        };
        SnapBox.IsCheckedChanged += (_, _) => SetProjectFlag(() => _session.Project.SnapToGrid = SnapBox.IsChecked == true);
        GuideScaleSlider.PropertyChanged += (_, e) =>
        {
            if (_refreshing || e.Property.Name != nameof(Slider.Value)) return;
            _session.Project.GuideScale = (float)GuideScaleSlider.Value;
            Viewport.RequestRedraw();
        };

        ObjectModeButton.Click += (_, _) => { _session.EditMode = EditMode.Object; _session.Log("Object mode."); RefreshUi(); };
        VertexModeButton.Click += (_, _) => { _session.EditMode = EditMode.Vertex; _session.Log("Vertex mode. Click a vertex in the viewport."); RefreshUi(); };
        MoldModeButton.Click += (_, _) =>
        {
            _session.EditMode = EditMode.Mold;
            _session.Log("Mold mode. Left-drag on the mesh. Right-drag still orbits.");
            RefreshUi();
        };
        BrushGrabButton.Click += (_, _) => SetBrush(SculptBrush.Grab);
        BrushInflateButton.Click += (_, _) => SetBrush(SculptBrush.Inflate);
        BrushSmoothButton.Click += (_, _) => SetBrush(SculptBrush.Smooth);
        BrushFlattenButton.Click += (_, _) => SetBrush(SculptBrush.Flatten);
        BrushRadiusSlider.PropertyChanged += (_, e) =>
        {
            if (_refreshing || e.Property.Name != nameof(Slider.Value)) return;
            Viewport.BrushRadius = (float)BrushRadiusSlider.Value;
            BrushRadiusLabel.Text = $"Brush radius {Viewport.BrushRadius:0.00} m";
            Viewport.RequestRedraw();
        };
        BrushStrengthSlider.PropertyChanged += (_, e) =>
        {
            if (_refreshing || e.Property.Name != nameof(Slider.Value)) return;
            Viewport.BrushStrength = (float)BrushStrengthSlider.Value;
            BrushStrengthLabel.Text = $"Strength {Viewport.BrushStrength:0.00}";
        };
        PushInBox.IsCheckedChanged += (_, _) => Viewport.PushIn = PushInBox.IsChecked == true;
        SymmetryBox.IsCheckedChanged += (_, _) =>
        {
            if (_refreshing) return;
            _session.Edit("Symmetry", () => _session.Project.SymmetryX = SymmetryBox.IsChecked == true);
        };
        ApplyMoveButton.Click += (_, _) => RunCommand($"move {MoveX.Text} {MoveY.Text} {MoveZ.Text}");
        ApplyRotateButton.Click += (_, _) => RunCommand($"rotate {RotX.Text} {RotY.Text} {RotZ.Text}");
        ApplyScaleButton.Click += (_, _) => RunCommand($"scale {ScaleX.Text} {ScaleY.Text} {ScaleZ.Text}");
        SelectAllVertsButton.Click += (_, _) =>
        {
            if (_session.Selected == null) { _session.Log("Select an object first."); return; }
            _session.EditMode = EditMode.Vertex;
            _session.Selected.Mesh.SelectAllVertices();
            _session.Log($"Selected {_session.Selected.Mesh.Vertices.Count} vertices.");
            _session.Touch();
        };
        ClearVertsButton.Click += (_, _) =>
        {
            _session.Selected?.Mesh.SelectAllVertices(false);
            _session.Touch();
        };
        SelectTopButton.Click += (_, _) =>
        {
            if (_session.Selected == null) { _session.Log("Select an object first."); return; }
            var n = _session.Selected.Mesh.SelectTopFaces();
            _session.Log($"Selected {n} upward face(s).");
            _session.Touch();
        };
        ExtrudeFacesButton.Click += (_, _) => RunCommand("extrude 0.12");
        MirrorButton.Click += (_, _) => RunCommand("mirror x");
        CutawaySlider.PropertyChanged += (_, e) =>
        {
            if (_refreshing || e.Property.Name != nameof(Slider.Value)) return;
            _session.Project.Cutaway = CutawaySlider.Value;
            CutawayLabel.Text = CutawaySlider.Value <= 0.001 ? "Off" : $"Clipping from +X at {CutawaySlider.Value:0.00}";
            Viewport.RequestRedraw();
        };

        ViewPersp.Click += (_, _) => SetView(CameraView.Perspective);
        ViewFront.Click += (_, _) => SetView(CameraView.Front);
        ViewSide.Click += (_, _) => SetView(CameraView.Side);
        ViewTop.Click += (_, _) => SetView(CameraView.Top);
        ViewRear.Click += (_, _) => SetView(CameraView.Rear);
        ShadeSolid.Click += (_, _) => SetShading(ShadingMode.Solid);
        ShadeWire.Click += (_, _) => SetShading(ShadingMode.Wireframe);
        ShadeXray.Click += (_, _) => SetShading(ShadingMode.XRay);
        FrameButton.Click += (_, _) => Viewport.FrameSelection();
        GridBox.IsCheckedChanged += (_, _) => { Viewport.ShowGrid = GridBox.IsChecked == true; Viewport.RequestRedraw(); };
        AxesBox.IsCheckedChanged += (_, _) => { Viewport.ShowAxes = AxesBox.IsChecked == true; Viewport.RequestRedraw(); };

        RunCommandButton.Click += (_, _) => RunCommand(CommandBox.Text ?? "");
        CommandBox.KeyDown += OnCommandKey;
        CommandBox.TextChanged += (_, _) => UpdateSuggestions();
        SuggestionList.SelectionChanged += (_, _) =>
        {
            if (SuggestionList.SelectedItem is string s)
            {
                CommandBox.Text = s;
                SuggestionList.IsVisible = false;
                SuggestionList.Height = 0;
            }
        };
        ConsoleToggle.Click += (_, _) =>
        {
            _consoleVisible = !_consoleVisible;
            ConsoleList.IsVisible = _consoleVisible;
            ConsoleList.Height = _consoleVisible ? 120 : 0;
        };

        RenameButton.Click += async (_, _) => await RenameAsync();
        DeleteButton.Click += (_, _) => RunCommand("delete");
        HideButton.Click += (_, _) =>
        {
            if (_session.Selected == null) return;
            _session.Edit("Visibility", () => _session.Selected.Visible = !_session.Selected.Visible);
        };
        HierarchyTree.SelectionChanged += (_, _) =>
        {
            if (_refreshing) return;
            if (HierarchyTree.SelectedItem is TreeViewItem item && item.Tag is Guid id)
                _session.Select(_session.Project.Find(id));
        };
        ComponentList.SelectionChanged += (_, _) =>
        {
            if (_refreshing) return;
            if (ComponentList.SelectedItem is ListBoxItem item && item.Tag is Guid id)
                _session.Select(_session.Project.Find(id));
        };
        ClassifyAllButton.Click += (_, _) => RunCommand("auto classify");

        RedetectButton.Click += (_, _) => RedetectBlueprint();
        ThresholdSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != nameof(Slider.Value)) return;
            ThresholdLabel.Text = ThresholdSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        };
        ThresholdSlider.PointerReleased += (_, _) => ApplyThreshold();
        CalibrateButton.Click += (_, _) => Calibrate();
        ApplyCropButton.Click += (_, _) => ApplyCrop();
        CropViewBox.SelectionChanged += (_, _) => LoadCropFields();
        ApplyOverlayButton.Click += (_, _) => ApplyOverlays();
    }

    private void RefreshUi()
    {
        _refreshing = true;
        try
        {
            Viewport.Project = _session.Project;
            Viewport.SceneVersion = _session.SceneVersion;
            Viewport.EditMode = _session.EditMode;
            Viewport.BrushRadius = (float)BrushRadiusSlider.Value;
            Viewport.BrushStrength = (float)BrushStrengthSlider.Value;
            Viewport.PushIn = PushInBox.IsChecked == true;
            MoldPanel.IsVisible = _session.EditMode == EditMode.Mold;
            Viewport.RequestRedraw();

            var dirty = _session.IsDirty ? "*" : "";
            Title = $"BeamNG Mod Studio — {_session.Project.Name}{dirty}";
            UndoButton.IsEnabled = _session.CanUndo;
            RedoButton.IsEnabled = _session.CanRedo;
            EmptyHint.IsVisible = false;
            QuickStartCard.IsVisible = false;
            if (_session.Project.Objects.Count > 0) _quickStartDismissed = false;
            BeginnerHint.IsVisible = false;
            ProfileCountLabel.Text = _session.Project.Profiles.Count == 0
                ? "No saved profiles."
                : $"{_session.Project.Profiles.Count} saved profile(s).";
            HideRoofBox.IsChecked = _session.Project.HideRoof;
            HalfCarBox.IsChecked = _session.Project.HalfCarCutaway;
            GuidesBox.IsChecked = _session.Project.ShowErgonomicGuides;
            PokeBox.IsChecked = _session.Project.ShowPokeHighlights;
            SnapBox.IsChecked = _session.Project.SnapToGrid;
            GuideScaleSlider.Value = _session.Project.GuideScale;
            if (!Viewport.MeasureMode)
                MeasureLabel.Text = SizeReadout();
            RefreshPokeCheck();
            SymmetryBox.IsChecked = _session.Project.SymmetryX;
            CutawaySlider.Value = _session.Project.Cutaway;
            OverlayMaster.IsChecked = _session.Project.ShowBlueprint;

            var selected = _session.Selected;
            var verts = _session.Project.Objects.Sum(o => o.Mesh.Vertices.Count);
            var faces = _session.Project.Objects.Sum(o => o.Mesh.Faces.Count);
            StatusText.Text = !string.IsNullOrWhiteSpace(_fixtureHint)
                ? _fixtureHint + "  ·  " + GpuStatus()
                : ModeBox.SelectedIndex <= 0
                ? SimpleStatus() + "  ·  " + GpuStatus()
                : $"{_session.EditMode} mode  ·  {_session.Project.Objects.Count} objects  ·  {verts} verts  ·  {faces} faces  ·  {(selected == null ? "no selection" : selected.Name)}  ·  meters, +X left, -Y forward, +Z up  ·  {GpuStatus()}";

            RebuildTree();
            RebuildComponentList();
            BuildInspector(InspectorHost, ModeBox.SelectedIndex);
            BuildInspector(FullInspectorHost, 2);
            RefreshConsole();
            RefreshBlueprintPreview();
            LoadCropFields();
            RefreshInteriorViewer();
            UpdateFixtureChrome();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RebuildTree()
    {
        HierarchyTree.Items.Clear();
        var items = new Dictionary<Guid, TreeViewItem>();
        foreach (var obj in _session.Project.Objects)
        {
            var item = new TreeViewItem
            {
                Header = (obj.Visible ? "" : "(hidden) ") + obj.Name,
                Tag = obj.Id,
                IsExpanded = true
            };
            items[obj.Id] = item;
        }
        foreach (var obj in _session.Project.Objects)
        {
            var item = items[obj.Id];
            if (obj.ParentId is Guid parent && items.TryGetValue(parent, out var parentItem))
                parentItem.Items.Add(item);
            else
                HierarchyTree.Items.Add(item);
            if (obj.Selected)
                HierarchyTree.SelectedItem = item;
        }
    }

    private void RebuildComponentList()
    {
        ComponentList.Items.Clear();
        foreach (var obj in _session.Project.Objects)
        {
            var item = new ListBoxItem
            {
                Content = $"{obj.Name}  ·  {CategoryNames.Display(obj.Category)}",
                Tag = obj.Id
            };
            ComponentList.Items.Add(item);
            if (obj.Selected) ComponentList.SelectedItem = item;
        }
    }

    private void BuildInspector(StackPanel host, int mode)
    {
        var beginner = mode <= 0;
        var expert = mode >= 2;
        host.Children.Clear();
        var obj = _session.Selected;
        if (obj == null)
        {
            host.Children.Add(new TextBlock { Text = "Select an object to edit its properties.", Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            return;
        }

        host.Children.Add(Field("Name", obj.Name, text =>
        {
            _session.Edit("Rename", () => obj.Name = text);
        }));

        var category = new ComboBox
        {
            ItemsSource = Enum.GetValues<ComponentCategory>().Select(CategoryNames.Display).ToArray(),
            SelectedIndex = (int)obj.Category,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        category.SelectionChanged += (_, _) =>
        {
            if (_refreshing || category.SelectedIndex < 0) return;
            var chosen = (ComponentCategory)category.SelectedIndex;
            if (chosen == obj.Category) return;
            _session.Edit("Category", () =>
            {
                obj.Category = chosen;
                obj.CategoryManuallySet = true;
                obj.Properties = ComponentPropertyFactory.Replace(chosen, obj.Properties);
                obj.ClassificationReason = "Set manually.";
            });
        };
        host.Children.Add(Labeled("Category", category));

        var classify = new Button { Content = "Auto-classify Selected", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        classify.Click += (_, _) => AutoClassifySelected();
        host.Children.Add(classify);
        if (!string.IsNullOrWhiteSpace(obj.ClassificationReason))
            host.Children.Add(new TextBlock { Text = obj.ClassificationReason, Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });

        var material = new ComboBox
        {
            ItemsSource = Enum.GetNames<StructuralMaterial>(),
            SelectedItem = obj.Material.ToString(),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        material.SelectionChanged += (_, _) =>
        {
            if (_refreshing || material.SelectedItem is not string name) return;
            if (!Enum.TryParse<StructuralMaterial>(name, out var parsed) || parsed == obj.Material) return;
            _session.Edit("Material", () => obj.Material = parsed);
        };
        host.Children.Add(Labeled("Material", material));
        AddAppearanceEditors(host, obj);

        if (!beginner)
        {
            var bounds = SceneGraph.WorldBounds(_session.Project, obj);
            if (!bounds.IsEmpty)
            {
                host.Children.Add(new TextBlock
                {
                    Text = $"Size  X {bounds.Size.X:0.###} m   Y {bounds.Size.Y:0.###} m   Z {bounds.Size.Z:0.###} m",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                });
            }
            host.Children.Add(new TextBlock
            {
                Text = $"Mesh  {obj.Mesh.Vertices.Count} vertices, {obj.Mesh.Edges.Count} edges, {obj.Mesh.Faces.Count} faces",
                Classes = { "muted" }
            });

            host.Children.Add(new TextBlock { Text = "Transform", Classes = { "header" } });
            host.Children.Add(VectorEditor("Translation", obj.Transform.Translation, v => obj.Transform.Translation = v));
            host.Children.Add(VectorEditor("Rotation", obj.Transform.RotationDegrees, v => obj.Transform.RotationDegrees = v));
            host.Children.Add(VectorEditor("Scale", obj.Transform.Scale, v => obj.Transform.Scale = v));

            host.Children.Add(new TextBlock { Text = CategoryNames.Display(obj.Category) + " properties", Classes = { "header" } });
            AddPropertyEditors(host, obj);
        }

        if (expert)
            AddPhysicsPreview(host, obj);
    }

    private void AddPropertyEditors(StackPanel host, SceneObject obj)
    {
        foreach (var prop in obj.Properties.GetType().GetProperties())
        {
            if (!prop.CanRead || !prop.CanWrite) continue;
            var unit = prop.GetCustomAttributes(typeof(UnitAttribute), false).OfType<UnitAttribute>().FirstOrDefault()?.Unit;
            var label = SplitName(prop.Name) + (unit == null ? "" : $" ({unit})");
            var value = prop.GetValue(obj.Properties);
            if (prop.PropertyType == typeof(string))
            {
                host.Children.Add(Field(label, value as string ?? "", text =>
                {
                    _session.Edit("Property", () => prop.SetValue(obj.Properties, text));
                }));
            }
            else if (prop.PropertyType == typeof(bool))
            {
                var box = new CheckBox { Content = label, IsChecked = value is true };
                box.IsCheckedChanged += (_, _) =>
                {
                    if (_refreshing) return;
                    _session.Edit("Property", () => prop.SetValue(obj.Properties, box.IsChecked == true));
                };
                host.Children.Add(box);
            }
            else if (prop.PropertyType.IsEnum)
            {
                var names = Enum.GetNames(prop.PropertyType);
                var combo = new ComboBox { ItemsSource = names, SelectedItem = value?.ToString(), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                combo.SelectionChanged += (_, _) =>
                {
                    if (_refreshing || combo.SelectedItem is not string name) return;
                    var parsed = Enum.Parse(prop.PropertyType, name);
                    _session.Edit("Property", () => prop.SetValue(obj.Properties, parsed));
                };
                host.Children.Add(Labeled(label, combo));
            }
            else if (prop.PropertyType == typeof(double) || prop.PropertyType == typeof(int) || prop.PropertyType == typeof(float))
            {
                host.Children.Add(Field(label, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0", text =>
                {
                    if (prop.PropertyType == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
                        _session.Edit("Property", () => prop.SetValue(obj.Properties, i));
                    else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    {
                        object boxed = prop.PropertyType == typeof(float) ? (float)d : d;
                        _session.Edit("Property", () => prop.SetValue(obj.Properties, boxed));
                    }
                    else _session.Log($"Could not read a number for {label}.");
                }));
            }
        }
    }

    private void AddPhysicsPreview(StackPanel host, SceneObject obj)
    {
        host.Children.Add(new TextBlock { Text = "Physics baseline preview", Classes = { "header" } });
        var eraBox = new ComboBox
        {
            ItemsSource = Enum.GetNames<SafetyEra>(),
            SelectedItem = _session.Project.SafetyEra,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        eraBox.SelectionChanged += (_, _) =>
        {
            if (_refreshing || eraBox.SelectedItem is not string name) return;
            _session.Edit("Safety era", () => _session.Project.SafetyEra = name);
        };
        host.Children.Add(Labeled("Safety era", eraBox));

        if (!MaterialPhysics.TryParseMaterial(obj.Material.ToString(), out var material))
            material = JBeamMaterial.MildSteel;
        if (!MaterialPhysics.TryParseEra(_session.Project.SafetyEra, out var era))
            era = SafetyEra.Modern;
        obj.Mesh.RecalculateAll();
        var length = obj.Mesh.AverageEdgeLength();
        var volume = obj.Mesh.Vertices.Count == 0 ? 0.001 : obj.Mesh.BoundingVolume() / Math.Max(1, obj.Mesh.Vertices.Count);
        var baseline = MaterialPhysics.Compute(material, era, length, volume);
        host.Children.Add(new TextBlock
        {
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Text = $"nodeWeight {baseline.NodeWeight:0.###} kg\nbeamSpring {baseline.BeamSpring:0} N/m\nbeamDamp {baseline.BeamDamp:0.###}\nbeamDeform {baseline.BeamDeform:0} N\nbeamStrength {baseline.BeamStrength:0} N\nAverage edge {length:0.###} m"
        });
        var calc = new Button { Content = "Build JBeam foundation counts", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        calc.Click += (_, _) =>
        {
            var verts = obj.Mesh.Vertices.Select(v => (v.Position.X, v.Position.Y, v.Position.Z)).ToList();
            obj.Mesh.RecalculateEdges();
            var edges = obj.Mesh.Edges.Select(e => (e.A, e.B)).ToList();
            var tris = obj.Mesh.Triangulate().ToList();
            var doc = MaterialPhysics.FromMesh(obj.Name, verts, edges, tris, material, era);
            _session.Log($"JBeam foundation for {obj.Name}: {doc.Nodes.Count} nodes, {doc.Beams.Count} beams, {doc.Triangles.Count} triangles. Use Generate JBeam for the full vehicle.");
        };
        host.Children.Add(calc);
    }

    private Control VectorEditor(string label, System.Numerics.Vector3 value, Action<System.Numerics.Vector3> apply)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        var boxes = new TextBox[3];
        var values = new[] { value.X, value.Y, value.Z };
        for (var i = 0; i < 3; i++)
        {
            boxes[i] = new TextBox { Text = values[i].ToString("0.###", CultureInfo.InvariantCulture), Margin = new Avalonia.Thickness(1) };
            Grid.SetColumn(boxes[i], i);
            grid.Children.Add(boxes[i]);
        }
        void Commit()
        {
            if (!TryF(boxes[0].Text, out var x) || !TryF(boxes[1].Text, out var y) || !TryF(boxes[2].Text, out var z)) return;
            _session.Edit(label, () => apply(new System.Numerics.Vector3(x, y, z)));
        }
        foreach (var box in boxes)
            box.LostFocus += (_, _) => Commit();
        return Labeled(label, grid);
    }

    private Control Field(string label, string value, Action<string> apply)
    {
        var box = new TextBox { Text = value };
        box.LostFocus += (_, _) =>
        {
            if (_refreshing) return;
            if ((box.Text ?? "") == value) return;
            apply(box.Text ?? "");
        };
        return Labeled(label, box);
    }

    private static Control Labeled(string label, Control control)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock { Text = label, Classes = { "muted" } });
        panel.Children.Add(control);
        return panel;
    }

    private void RefreshConsole()
    {
        ConsoleList.Items.Clear();
        foreach (var line in _session.LogLines)
            ConsoleList.Items.Add(new TextBlock { Text = line, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        if (ConsoleList.ItemCount > 0)
            ConsoleList.ScrollIntoView(ConsoleList.ItemCount - 1);
    }

    private void RunCommand(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var trimmed = text.Trim();
        if (trimmed.Equals("measure", StringComparison.OrdinalIgnoreCase))
        {
            MeasureBox.IsChecked = true;
            _session.Log("Ruler on. Click two points on the mesh.");
            return;
        }
        if (trimmed.Equals("poke check", StringComparison.OrdinalIgnoreCase))
        {
            PokeBox.IsChecked = true;
            return;
        }
        if (TryRunPhaseCommand(trimmed))
            return;
        _session.Log("> " + trimmed);
        var result = _session.Commands.Execute(text);
        _session.Log(result.Message);
        if (result.Success && (text.TrimStart().StartsWith("create", StringComparison.OrdinalIgnoreCase)
            || text.TrimStart().StartsWith("loft", StringComparison.OrdinalIgnoreCase)
            || text.TrimStart().StartsWith("sweep", StringComparison.OrdinalIgnoreCase)
            || text.TrimStart().StartsWith("cabin", StringComparison.OrdinalIgnoreCase)))
            Viewport.FrameAll();
        CommandBox.Text = "";
        SuggestionList.IsVisible = false;
        SuggestionList.Height = 0;
    }

    private void UpdateSuggestions()
    {
        var text = CommandBox.Text ?? "";
        SuggestionList.Items.Clear();
        if (string.IsNullOrWhiteSpace(text))
        {
            SuggestionList.IsVisible = false;
            SuggestionList.Height = 0;
            return;
        }
        foreach (var s in CommandParser.Suggest(text))
            SuggestionList.Items.Add(s);
        SuggestionList.IsVisible = SuggestionList.ItemCount > 0;
        SuggestionList.Height = SuggestionList.IsVisible ? 90 : 0;
    }

    private void OnCommandKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            RunCommand(CommandBox.Text ?? "");
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CommandBox.Text = "";
            e.Handled = true;
        }
    }

    private void ExtrudeSketch()
    {
        if (!Sketch.Closed)
        {
            _session.Log("Close the loop before extruding.");
            return;
        }
        if (!TryF(DepthBox.Text, out var depth) || !TryF(BevelBox.Text, out var bevel))
        {
            _session.Log("Depth and bevel must be numbers in meters.");
            return;
        }
        var axis = AxisBox.SelectedIndex switch
        {
            0 => ExtrudeAxis.X,
            1 => ExtrudeAxis.Y,
            _ => ExtrudeAxis.Z
        };
        _session.Edit("Extrude profile", () =>
        {
            var mesh = ProfileExtruder.Extrude(Sketch.Points, new ProfileExtrudeOptions
            {
                Depth = depth,
                Bevel = bevel,
                Axis = axis,
                Cap = true,
                SitOnGround = true
            });
            var obj = _session.AddMesh("Profile", mesh);
            _session.Log($"Extruded a {axis}-axis profile into {obj.Name} with {mesh.Vertices.Count} editable vertices.");
        });
        Viewport.FrameAll();
    }

    private void AutoClassifySelected()
    {
        var obj = _session.Selected;
        if (obj == null) { _session.Log("Select an object first."); return; }
        _session.Edit("Auto-classify", () =>
        {
            var vehicle = SceneGraph.VehicleBounds(_session.Project);
            var item = new ClassifyItem
            {
                Name = obj.Name,
                Bounds = ToBounds(SceneGraph.WorldBounds(_session.Project, obj))
            };
            var result = AutoClassifier.ClassifyOne(item, ToBounds(vehicle));
            obj.Category = result.Category;
            obj.CategoryManuallySet = false;
            obj.Properties = ComponentPropertyFactory.Replace(result.Category, obj.Properties);
            obj.Properties.Side = result.Side;
            obj.Material = ComponentPropertyFactory.DefaultMaterial(result.Category);
            obj.ClassificationReason = result.Reason;
            _session.Log($"{obj.Name}: {CategoryNames.Display(result.Category)}. {result.Reason}");
        });
    }

    private void OnObjectPicked(Guid? id)
    {
        Dispatcher.UIThread.Post(() => _session.Select(id == null ? null : _session.Project.Find(id.Value)));
    }

    private void OnVertexPicked(Guid id, int index, bool additive)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var obj = _session.Project.Find(id);
            if (obj == null || index < 0 || index >= obj.Mesh.Vertices.Count) return;
            _session.Project.SelectOnly(id);
            if (!additive)
                obj.Mesh.SelectAllVertices(false);
            obj.Mesh.Vertices[index].Selected = additive ? !obj.Mesh.Vertices[index].Selected : true;
            _session.Touch();
        });
    }

    private void SetView(CameraView view)
    {
        Viewport.Camera.View = view;
        Viewport.RequestRedraw();
        _session.Log(view + " view.");
    }

    private void SetShading(ShadingMode mode)
    {
        Viewport.Shading = mode;
        Viewport.RequestRedraw();
        _session.Log(mode + " shading.");
    }

    private async Task NewAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        _quickStartDismissed = false;
        _lastPokeCount = -1;
        _session.NewProject();
    }

    private async Task OpenAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open project",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("BeamNG Mod Studio project") { Patterns = new[] { "*.bmsproj" } } }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path == null) return;
        try
        {
            var project = ProjectFile.Load(path);
            _session.LoadProject(project, path, false);
            _session.Log("Opened " + path);
            LeaveMapStudio();
            HideHome();
            Viewport.FrameAll();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowMessage(this, "Open failed", ex.Message);
        }
    }

    private async Task<bool> SaveAsync(bool saveAs)
    {
        var path = _session.FilePath;
        if (saveAs || string.IsNullOrWhiteSpace(path))
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save project",
                SuggestedFileName = _session.Project.Name + ".bmsproj",
                DefaultExtension = "bmsproj",
                FileTypeChoices = new[] { new FilePickerFileType("BeamNG Mod Studio project") { Patterns = new[] { "*.bmsproj" } } }
            });
            path = file?.TryGetLocalPath();
            if (path == null) return false;
        }
        try
        {
            if (!path.EndsWith(".bmsproj", StringComparison.OrdinalIgnoreCase))
                path += ".bmsproj";
            ProjectFile.Save(_session.Project, path);
            _session.MarkSaved(path);
            _session.Log("Saved " + path);
            return true;
        }
        catch (Exception ex)
        {
            await Dialogs.ShowMessage(this, "Save failed", ex.Message);
            return false;
        }
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!_session.IsDirty) return true;
        return await Dialogs.Confirm(this, "Unsaved changes", "The current project has unsaved changes. Continue and discard them?");
    }

    private async Task ImportModelAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import 3D model",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("3D model") { Patterns = new[] { "*.obj", "*.glb", "*.gltf", "*.fbx", "*.dae", "*.blend", "*.zip" } } }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path == null) return;
        await ImportModelPathAsync(path);
    }

    private async Task ImportModelPathAsync(string path)
    {
        var options = await Dialogs.AskImport(this, path);
        if (options == null) return;
        try
        {
            var model = ModelLoader.Load(path, options);
            _session.Edit("Import model", () =>
            {
                var added = SceneGraph.AddImported(_session.Project, model);
                if (added.Count > 0) _session.Project.SelectOnly(added[0].Id);
            });
            _session.Log(model.Log);
            RunCommand("auto classify");
            Viewport.FrameAll();
        }
        catch (Exception ex)
        {
            _session.Log("Import failed: " + ex.Message);
            await Dialogs.ShowMessage(this, "Import failed", ex.Message);
        }
    }

    private async Task ExportObjAsync()
    {
        if (_session.Project.Objects.All(o => o.Mesh.Faces.Count == 0))
        {
            await Dialogs.ShowMessage(this, "Export OBJ", "There is no mesh to export.");
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export OBJ",
            SuggestedFileName = _session.Project.Name + ".obj",
            DefaultExtension = "obj",
            FileTypeChoices = new[] { new FilePickerFileType("Wavefront OBJ") { Patterns = new[] { "*.obj" } } }
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        try
        {
            var items = _session.Project.Objects
                .Where(o => o.Mesh.Faces.Count > 0 && SceneGraph.IsEffectivelyVisible(_session.Project, o))
                .Select(o => (o.Name, o.Mesh, SceneGraph.WorldMatrix(_session.Project, o)));
            ObjIO.Export(path, items);
            _session.Log("Exported OBJ to " + path);
        }
        catch (Exception ex)
        {
            await Dialogs.ShowMessage(this, "Export failed", ex.Message);
        }
    }

    private async Task OpenBlueprintWizardAsync()
    {
        var wizard = new BlueprintWizardWindow(_session);
        await wizard.ShowDialog(this);
        if (!wizard.Built) return;
        EnterBuiltCar("Your car is ready. Left-drag to mold the shape, then Export to BeamNG.");
    }

    private async Task OpenBlenderWizardAsync()
    {
        var wizard = new BlenderWizardWindow(_session);
        await wizard.ShowDialog(this);
        if (!wizard.Built) return;
        EnterBuiltCar("Your model is ready. Left-drag to mold the shape, then Export to BeamNG.");
    }

    private async Task OpenFreeLibraryAsync()
    {
        var wizard = new FreeCarLibraryWindow(_session);
        await wizard.ShowDialog(this);
        if (!wizard.LoadedCar) return;
        EnterBuiltCar("Artist car loaded. Mold, paint, swap fixtures, then Export to BeamNG.");
    }

    private async Task OpenBeamNGImportAsync()
    {
        var wizard = new BeamNGCarImportWindow(_session, _session.Settings.BeamNGInstallFolder);
        await wizard.ShowDialog(this);
        if (!wizard.LoadedCar) return;
        EnterBuiltCar("Your BeamNG car is in the studio. The game files were not changed.");
    }

    private async Task LoadInteriorPhotoAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Interior reference photo",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Photo") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg" } } }
        });
        var path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path == null) return;
        _session.Edit("Interior reference", () =>
        {
            _session.Project.Specs.InteriorPhotos.Add(new ReferencePhoto
            {
                Title = Path.GetFileName(path),
                LocalPath = path,
                ImageBytes = File.ReadAllBytes(path)
            });
            _session.Project.ShowInteriorReference = true;
        });
        _session.Log("Loaded interior reference " + Path.GetFileName(path));
    }

    private void RefreshInteriorViewer()
    {
        InteriorViewerHost.Children.Clear();
        var photos = _session.Project.Specs.InteriorPhotos;
        InteriorViewer.IsVisible = _session.Project.ShowInteriorReference;
        if (photos.Count == 0)
        {
            InteriorViewerHost.Children.Add(new TextBlock
            {
                Text = "No interior photo yet. Lookup Public Specs or load a photo from disk. The viewer works offline.",
                Classes = { "muted" },
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            });
            return;
        }
        foreach (var photo in photos)
        {
            if (photo.ImageBytes.Length == 0) continue;
            try
            {
                using var ms = new MemoryStream(photo.ImageBytes);
                InteriorViewerHost.Children.Add(new Image { Source = new Bitmap(ms), Stretch = Avalonia.Media.Stretch.Uniform, MaxHeight = 160 });
                InteriorViewerHost.Children.Add(new TextBlock { Text = photo.Title, Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            }
            catch
            {
                InteriorViewerHost.Children.Add(new TextBlock { Text = "Could not display " + photo.Title, Classes = { "muted" } });
            }
        }
    }

    private async Task ImportBlueprintAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import blueprint sheet",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Blueprint image") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg" } } }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path == null) return;
        try
        {
            var sheet = BlueprintImporter.Load(path, (float)ThresholdSlider.Value);
            _session.Edit("Import blueprint", () =>
            {
                _session.Project.Blueprint = sheet;
                _session.Project.ShowBlueprint = true;
            });
            _session.Log($"Imported blueprint {sheet.SourceFileName}: {sheet.SourceWidth}×{sheet.SourceHeight}. Enter millimeter dimensions and apply calibration.");
            WorkspaceTabs.SelectedIndex = 1;
            RefreshBlueprintPreview();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowMessage(this, "Blueprint import failed", ex.Message);
        }
    }

    private void RefreshBlueprintPreview()
    {
        var sheet = _session.Project.Blueprint;
        if (sheet == null)
        {
            BlueprintPreview.Source = null;
            CalibrationNote.Text = "No blueprint loaded.";
            return;
        }
        var view = sheet.Find(SelectedCropKind()) ?? sheet.Views.FirstOrDefault();
        if (view == null || view.ProcessedPng.Length == 0) return;
        using var ms = new MemoryStream(view.ProcessedPng);
        BlueprintPreview.Source = new Bitmap(ms);
        CalibrationNote.Text = string.IsNullOrWhiteSpace(sheet.CalibrationNote)
            ? "Not calibrated yet."
            : sheet.CalibrationNote;
        LengthMmBox.Text = sheet.LengthMm.ToString("0.###", CultureInfo.InvariantCulture);
        WidthMmBox.Text = sheet.WidthMm.ToString("0.###", CultureInfo.InvariantCulture);
        HeightMmBox.Text = sheet.HeightMm.ToString("0.###", CultureInfo.InvariantCulture);
        WheelbaseMmBox.Text = sheet.WheelbaseMm.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private void RedetectBlueprint()
    {
        var sheet = _session.Project.Blueprint;
        if (sheet == null) { _session.Log("Import a blueprint sheet first."); return; }
        _session.Edit("Re-detect blueprint", () => BlueprintImporter.Redetect(sheet));
        _session.Log("Re-detected the four blueprint views.");
    }

    private void ApplyThreshold()
    {
        var sheet = _session.Project.Blueprint;
        if (sheet == null) return;
        _session.Edit("Watermark threshold", () =>
        {
            sheet.WatermarkThreshold = (float)ThresholdSlider.Value;
            BlueprintImporter.Reprocess(sheet);
        });
        _session.Log($"Watermark threshold set to {sheet.WatermarkThreshold:0.00}.");
    }

    private void Calibrate()
    {
        var sheet = _session.Project.Blueprint;
        if (sheet == null) { _session.Log("Import a blueprint sheet first."); return; }
        if (!TryD(LengthMmBox.Text, out var length) || !TryD(WidthMmBox.Text, out var width) ||
            !TryD(HeightMmBox.Text, out var height) || !TryD(WheelbaseMmBox.Text, out var wheelbase))
        {
            _session.Log("Calibration values must be numbers in millimeters.");
            return;
        }
        try
        {
            _session.Edit("Calibrate blueprint", () =>
            {
                sheet.LengthMm = length;
                sheet.WidthMm = width;
                sheet.HeightMm = height;
                sheet.WheelbaseMm = wheelbase;
                BlueprintImporter.ApplyCalibration(sheet);
            });
            _session.Log(sheet.CalibrationNote);
            Viewport.FrameAll();
        }
        catch (Exception ex)
        {
            _session.Log(ex.Message);
        }
    }

    private void LoadCropFields()
    {
        var view = _session.Project.Blueprint?.Find(SelectedCropKind());
        if (view == null) return;
        CropX.Text = view.X.ToString(CultureInfo.InvariantCulture);
        CropY.Text = view.Y.ToString(CultureInfo.InvariantCulture);
        CropW.Text = view.Width.ToString(CultureInfo.InvariantCulture);
        CropH.Text = view.Height.ToString(CultureInfo.InvariantCulture);
        FlipU.IsChecked = view.FlipU;
        FlipV.IsChecked = view.FlipV;
    }

    private void ApplyCrop()
    {
        var sheet = _session.Project.Blueprint;
        var view = sheet?.Find(SelectedCropKind());
        if (sheet == null || view == null) { _session.Log("Import a blueprint sheet first."); return; }
        if (!int.TryParse(CropX.Text, out var x) || !int.TryParse(CropY.Text, out var y) ||
            !int.TryParse(CropW.Text, out var w) || !int.TryParse(CropH.Text, out var h))
        {
            _session.Log("Crop bounds must be whole pixels.");
            return;
        }
        _session.Edit("Edit crop", () =>
        {
            view.X = x; view.Y = y; view.Width = w; view.Height = h;
            BlueprintImporter.ClampCrop(view, sheet.SourceWidth, sheet.SourceHeight);
            BlueprintImporter.Reprocess(sheet);
            if (sheet.LengthMm > 0 && sheet.WidthMm > 0 && sheet.HeightMm > 0)
                BlueprintImporter.ApplyCalibration(sheet);
        });
        _session.Log($"Updated {view.Kind} crop to {view.X},{view.Y} {view.Width}×{view.Height}.");
    }

    private void ApplyOverlays()
    {
        var sheet = _session.Project.Blueprint;
        if (sheet == null) { _session.Log("Import a blueprint sheet first."); return; }
        _session.Edit("Blueprint overlays", () =>
        {
            _session.Project.ShowBlueprint = OverlayMaster.IsChecked == true;
            SetVisible(sheet, BlueprintViewKind.Side, ShowSide.IsChecked == true);
            SetVisible(sheet, BlueprintViewKind.Front, ShowFront.IsChecked == true);
            SetVisible(sheet, BlueprintViewKind.Top, ShowTop.IsChecked == true);
            SetVisible(sheet, BlueprintViewKind.Rear, ShowRear.IsChecked == true);
            var view = sheet.Find(SelectedCropKind());
            if (view != null)
            {
                view.FlipU = FlipU.IsChecked == true;
                view.FlipV = FlipV.IsChecked == true;
            }
        });
        _session.Log("Blueprint overlay options applied.");
    }

    private static void SetVisible(BlueprintSheet sheet, BlueprintViewKind kind, bool visible)
    {
        var view = sheet.Find(kind);
        if (view != null) view.Visible = visible;
    }

    private BlueprintViewKind SelectedCropKind() => CropViewBox.SelectedIndex switch
    {
        1 => BlueprintViewKind.Front,
        2 => BlueprintViewKind.Top,
        3 => BlueprintViewKind.Rear,
        _ => BlueprintViewKind.Side
    };

    private async Task RenameAsync()
    {
        if (_session.Selected == null) return;
        var name = await Dialogs.AskText(this, "Rename", _session.Selected.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        RunCommand("rename " + name);
    }

    private async Task ShowSettingsAsync()
    {
        var seconds = await Dialogs.AskText(this, "Autosave interval (seconds)", _session.Settings.AutosaveSeconds.ToString(CultureInfo.InvariantCulture));
        if (seconds == null) return;
        if (!int.TryParse(seconds, out var value))
        {
            await Dialogs.ShowMessage(this, "Settings", "Enter a whole number of seconds.");
            return;
        }
        _session.Settings.AutosaveSeconds = Math.Clamp(value, 10, 600);
        _session.Settings.Save();
        _session.Recovery.Start(() => _session.Project, () => _session.FilePath, () => _session.IsDirty, TimeSpan.FromSeconds(_session.Settings.AutosaveSeconds));
        _session.Log($"Autosave interval set to {_session.Settings.AutosaveSeconds} seconds.");
    }

    private async Task OfferRecoveryAsync()
    {
        var slots = _session.Recovery.List();
        if (slots.Count == 0) return;
        var slot = slots[0];
        var restore = await Dialogs.Confirm(this, "Recover autosave",
            $"An autosave of '{slot.ProjectName}' from {slot.SavedUtc.ToLocalTime():g} was found. Restore it?");
        if (!restore)
        {
            _session.Recovery.Discard(slot);
            return;
        }
        try
        {
            var project = _session.Recovery.Load(slot);
            _session.LoadProject(project, slot.OriginalPath, true);
            _session.Log("Restored autosave.");
            Viewport.FrameAll();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowMessage(this, "Recovery failed", ex.Message);
        }
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.Data.GetFiles()?.ToList();
        if (files == null || files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path == null) return;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".obj" or ".glb" or ".gltf" or ".fbx" or ".dae" or ".blend" or ".zip")
        {
            HideHome();
            var wizard = new ArtistImportWindow(_session);
            var shown = wizard.ShowDialog(this);
            await wizard.ConvertAsync(path);
            await shown;
            if (wizard.Built)
            {
                SnapshotLatticeRest();
                EnterBuiltCar("Artist car converted. Open in Blender if you want to inspect the .blend, then Export to BeamNG.");
            }
        }
        else if (ext is ".png" or ".jpg" or ".jpeg")
        {
            try
            {
                var sheet = BlueprintImporter.Load(path, (float)ThresholdSlider.Value);
                _session.Edit("Import blueprint", () => _session.Project.Blueprint = sheet);
                _session.Log("Imported dropped blueprint " + Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                _session.Log(ex.Message);
            }
        }
        else if (ext == ".bmsproj")
        {
            try
            {
                _session.LoadProject(ProjectFile.Load(path), path, false);
                _session.Log("Opened dropped project.");
            }
            catch (Exception ex)
            {
                _session.Log(ex.Message);
            }
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.S)
        {
            _ = SaveAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.O)
        {
            _ = OpenAsync();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.N)
        {
            _ = NewAsync();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Z)
        {
            _session.Undo();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Y)
        {
            _session.Redo();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && CommandBox.IsFocused == false)
        {
            if (_session.Selected != null) RunCommand("delete");
            e.Handled = true;
        }
        else if (e.Key == Key.F)
        {
            Viewport.FrameSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && (_armedFixture != null || _dragFixture != null || Viewport.FixturePlaceMode))
        {
            CancelFixturePlacement();
            e.Handled = true;
        }
        else if (_session.EditMode == EditMode.Mold && CommandBox.IsFocused == false && e.Key is Key.OemOpenBrackets or Key.Oem4)
        {
            NudgeBrush(-0.05f);
            e.Handled = true;
        }
        else if (_session.EditMode == EditMode.Mold && CommandBox.IsFocused == false && e.Key is Key.OemCloseBrackets or Key.Oem6)
        {
            NudgeBrush(0.05f);
            e.Handled = true;
        }
    }

    private void SetBrush(SculptBrush brush)
    {
        Viewport.Brush = brush;
        _session.EditMode = EditMode.Mold;
        _session.Log(brush + " brush.");
        RefreshUi();
    }

    private void NudgeBrush(float delta)
    {
        Viewport.NudgeBrushRadius(delta);
        _refreshing = true;
        BrushRadiusSlider.Value = Viewport.BrushRadius;
        _refreshing = false;
        BrushRadiusLabel.Text = $"Brush radius {Viewport.BrushRadius:0.00} m";
    }

    private static BoundsInfo ToBounds(BMS.Geometry.Aabb box)
    {
        if (box.IsEmpty) return default;
        return new BoundsInfo(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);
    }

    private static bool TryF(string? text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool TryD(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static string SplitName(string name)
    {
        var chars = new List<char>();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i])) chars.Add(' ');
            chars.Add(name[i]);
        }
        return new string(chars.ToArray());
    }

    private void ApplyModeLayout()
    {
        var beginner = ModeBox.SelectedIndex <= 0;
        BeginnerHint.IsVisible = false;
        AdvancedCreateFields.IsVisible = !beginner;
        AdvancedShapePanel.IsVisible = !beginner;
        BeginnerShapePanel.IsVisible = beginner;
        AdvancedBlueprintPanel.IsVisible = !beginner;
        AdvancedCropPanel.IsVisible = !beginner;
        ViewSection.IsExpanded = !beginner;
        _consoleVisible = !beginner;
        ConsoleList.IsVisible = _consoleVisible;
        ConsoleList.Height = _consoleVisible ? 90 : 0;
    }

    private void ShowTutorial(int step)
    {
        _tutorialStep = Math.Clamp(step, 0, TutorialSteps.Length - 1);
        var item = TutorialSteps[_tutorialStep];
        TutorialOverlay.IsVisible = true;
        TutorialStepLabel.Text = $"Step {_tutorialStep + 1} of {TutorialSteps.Length}";
        TutorialTitle.Text = item.Title;
        TutorialBody.Text = item.Body;
        TutorialBack.IsEnabled = _tutorialStep > 0;
        var last = _tutorialStep == TutorialSteps.Length - 1;
        TutorialNext.IsVisible = !last;
        TutorialStart.IsVisible = last;
    }

    private void FinishTutorial()
    {
        TutorialOverlay.IsVisible = false;
        _session.Settings.HasCompletedTutorial = true;
        _session.Settings.Save();
        _session.Log("Tutorial finished. Choose a start card.");
        ShowHome();
    }

    private void SaveProfile()
    {
        if (Sketch.Points.Count < 2)
        {
            _session.Log("Draw at least two points before saving a profile.");
            return;
        }
        if (!TryF(StationBox.Text, out var station)) station = 0f;
        var open = OpenPathBox.IsChecked == true;
        if (!open && !Sketch.Closed)
        {
            _session.Log("Close the loop before saving a section profile, or mark it as an open path.");
            return;
        }
        var plane = ProfilePlaneBox.SelectedIndex switch
        {
            1 => ProfilePlane.Side,
            2 => ProfilePlane.Top,
            _ => ProfilePlane.CrossSection
        };
        _session.Edit("Save profile", () =>
        {
            _session.Project.Profiles.Add(new ProfileCurve
            {
                Name = SceneGraph.UniqueName(_session.Project, open ? "Path" : "Profile"),
                Plane = plane,
                Station = station,
                Closed = !open,
                Points = Sketch.Points.ToList()
            });
        });
        _session.Log($"Saved {(open ? "open path" : "profile")} at station {station:0.###} m.");
    }

    private void SetProjectFlag(Action apply)
    {
        if (_refreshing) return;
        apply();
        Viewport.RequestRedraw();
    }

    private string SizeReadout()
    {
        var selected = _session.Selected;
        if (selected == null) return "Select an object to read its size.";
        var bounds = SceneGraph.WorldBounds(_session.Project, selected);
        if (bounds.IsEmpty) return selected.Name + " has no size yet.";
        return $"{selected.Name}: {bounds.Size.X:0.###} × {bounds.Size.Y:0.###} × {bounds.Size.Z:0.###} m   ({bounds.Size.X * 1000f:0} × {bounds.Size.Y * 1000f:0} × {bounds.Size.Z * 1000f:0} mm)";
    }

    private void RefreshPokeCheck()
    {
        if (!_session.Project.ShowPokeHighlights)
        {
            Viewport.SetPokeVertices(Array.Empty<(Guid, int)>());
            _lastPokeCount = -1;
            return;
        }
        var body = _session.Project.Objects.FirstOrDefault(o => o.Category == ComponentCategory.BodyShell && o.Mesh.Faces.Count > 0);
        if (body == null)
        {
            Viewport.SetPokeVertices(Array.Empty<(Guid, int)>());
            if (_lastPokeCount != 0)
            {
                _session.Log("Poke-through check needs a BodyShell mesh.");
                _lastPokeCount = 0;
            }
            return;
        }
        var hits = new List<(Guid, int)>();
        var bodyWorld = SceneGraph.WorldMatrix(_session.Project, body);
        foreach (var obj in _session.Project.Objects)
        {
            if (!IsInterior(obj) || obj.Mesh.Vertices.Count == 0) continue;
            var world = SceneGraph.WorldMatrix(_session.Project, obj);
            foreach (var index in InteriorTools.PokingVertices(obj.Mesh, world, body.Mesh, bodyWorld))
                hits.Add((obj.Id, index));
        }
        Viewport.SetPokeVertices(hits);
        if (hits.Count != _lastPokeCount)
        {
            _lastPokeCount = hits.Count;
            _session.Log(hits.Count == 0
                ? "Poke-through: no interior vertices sit outside the body shell."
                : $"Poke-through: {hits.Count} interior vertex(es) sit outside the body shell.");
        }
    }

    private static bool IsInterior(SceneObject obj) =>
        obj.Category is ComponentCategory.Seat or ComponentCategory.Dashboard or ComponentCategory.SteeringWheel
        || obj.Name.Contains("Cabin", StringComparison.OrdinalIgnoreCase)
        || obj.Name.Contains("Interior", StringComparison.OrdinalIgnoreCase);

    private void AddAppearanceEditors(StackPanel host, SceneObject obj)
    {
        host.Children.Add(new TextBlock { Text = "Color & finish", Classes = { "header" } });
        var swatches = new WrapPanel();
        foreach (var hex in new[] { "#cfd5dc", "#3d6ea8", "#b33a3a", "#2f2f32", "#d8c7a1", "#f2f2f2" })
        {
            var paint = hex;
            var button = new Button
            {
                Width = 28,
                Height = 22,
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(paint))
            };
            ToolTip.SetTip(button, "Paint " + paint);
            button.Click += (_, _) => RunCommand("paint " + paint);
            swatches.Children.Add(button);
        }
        host.Children.Add(swatches);
        host.Children.Add(Field("Paint color", string.IsNullOrWhiteSpace(obj.BaseColor) ? "#cfd5dc" : obj.BaseColor, text => RunCommand("paint " + text)));
        host.Children.Add(Field("Gloss 0-1", obj.Gloss.ToString("0.00", CultureInfo.InvariantCulture), text =>
        {
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                RunCommand("gloss " + value.ToString(CultureInfo.InvariantCulture));
        }));
        host.Children.Add(Field("Metallic 0-1", obj.Metallic.ToString("0.00", CultureInfo.InvariantCulture), text =>
        {
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                RunCommand("metallic " + value.ToString(CultureInfo.InvariantCulture));
        }));
        if (obj.Category == ComponentCategory.Window)
            host.Children.Add(new TextBlock { Text = "Window parts render as transparent glass.", Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
    }

    private static readonly (string Title, string Body)[] TutorialSteps =
    {
        ("Welcome — pick a start row",
            "After this walkthrough, Home shows six choices: Automation Style, Upload a Blueprint, Upload from Blender, Start From Scratch, Create a Map, and Aircraft Creation. Every shape is generated on this computer."),
        ("Upload a Blueprint",
            "Choose a 4-view blueprint or a car photo. Local Hunyuan3D and headless Blender 4.5 build the car, including glass, interior, lights, and wheels."),
        ("Look around and mold",
            "Right-drag turns the view. Scroll zooms. On a built car, left-drag molds the shape. Use 3D, Front, Side, and Top in the top bar when you want a fixed view."),
        ("The easy paths",
            "Automation Style walks you through one step at a time. Upload from Blender reads a 3D file and names the parts. Start From Scratch is the full modeling studio."),
        ("Export and save",
            "Export to BeamNG writes a car zip. Create a Map can export a map zip. Save keeps a .bmsproj project you can open later from Mods.")
    };
}
