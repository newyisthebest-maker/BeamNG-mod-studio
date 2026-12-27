// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;
using BMS.Viewport;

namespace BMS.App;

public partial class MainWindow
{
    private bool _homeReady;
    private bool _commandsOpen;
    private bool _automation;
    private bool _mapStudio;
    private bool _aircraft;
    private bool _builtCar;
    private string _builtCarHint = "Your car is ready.";
    private int _aircraftStep;
    private int _automationStep;
    private string _bodyStyle = "Sedan";
    private EditableMesh? _shapeBase;
    private float _shapeLength = 1f;
    private float _shapeWidth = 1f;
    private float _shapeRoof = 1f;
    private float _shapeHood;
    private float _shapeFlare;
    private float _shapeStance;
    private float _shapeOverhang;
    private readonly Dictionary<Guid, EditableMesh> _latticeRest = new();
    private Aabb _latticeBounds = Aabb.Empty;
    private Vector3[]? _latticeCage;
    private bool _spoiler;
    private bool _sportBumpers;
    private float _wheelScale = 1f;
    private string _interiorStyle = "Street";
    private bool _rightHandDrive;
    private string _interiorColor = "#2A2D32";

    private static readonly string[] AutomationSteps =
    {
        "1. Pick Body",
        "2. Mold Body Shape",
        "3. Paint & Trim",
        "4. Engine & Drivetrain",
        "5. Interior",
        "6. Crash Materials & Export"
    };

    private void WireHome()
    {
        HomeButton.Click += (_, _) =>
        {
            LeaveMapStudio();
            _automation = false;
            _aircraft = false;
            _builtCar = false;
            _scratchStudio = false;
            ShowHome();
        };
        HomeBlueprint.Click += async (_, _) =>
        {
            HideHome();
            await OpenBlueprintWizardAsync();
        };
        HomeArtist.Click += async (_, _) =>
        {
            HideHome();
            await OpenArtistImportAsync();
        };
        HomeBlender.Click += async (_, _) =>
        {
            HideHome();
            await OpenArtistImportAsync();
        };
        HomeAutomation.Click += (_, _) =>
        {
            _aircraft = false;
            _builtCar = false;
            _scratchStudio = false;
            StartAutomation();
        };
        HomeScratch.Click += async (_, _) =>
        {
            if (!await ConfirmDiscardAsync()) return;
            HideHome();
            LeaveMapStudio();
            _automation = false;
            _aircraft = false;
            _builtCar = false;
            _scratchStudio = true;
            _fixturePanel = true;
            _session.NewProject();
            WorkspaceTabs.SelectedIndex = 0;
            ApplySimpleChrome();
            BuildScratchStudio();
            _session.Log("Car studio. Place a starter body, mold it, then drag fixtures onto the car.");
        };
        HomeOpenProject.Click += async (_, _) =>
        {
            await OpenAsync();
            if (_session.FilePath != null) HideHome();
        };
        HomeMapCreator.Click += async (_, _) => await StartMapCreatorAsync();
        HomeAircraft.Click += (_, _) => StartAircraft();
        HomeSettingsButton.Click += (_, _) => ShowSettingsOverlay();
        SettingsButton.Click += (_, _) => ShowSettingsOverlay();
        SettingsClose.Click += (_, _) =>
        {
            _session.Settings.IncludeMechanicalMeshes = SettingsIncludeMechanical.IsChecked == true;
            _session.Settings.Save();
            SettingsOverlay.IsVisible = false;
        };
        SettingsIncludeMechanical.IsCheckedChanged += (_, _) =>
        {
            _session.Settings.IncludeMechanicalMeshes = SettingsIncludeMechanical.IsChecked == true;
            _session.Settings.Save();
        };
        SettingsSimple.Click += (_, _) => SetMode(0);
        SettingsAdvanced.Click += (_, _) => SetMode(1);
        SettingsExpert.Click += (_, _) => SetMode(2);
        SettingsBrowseMods.Click += async (_, _) =>
        {
            await BrowseModsAsync();
            SettingsModsPath.Text = _session.Project.BeamNGModsFolder;
        };
        SettingsBrowseBeamNG.Click += async (_, _) => await BrowseBeamNGInstallAsync();
        ModsBrowseBeamNG.Click += async (_, _) =>
        {
            ModsOverlay.IsVisible = false;
            await BrowseBeamNGInstallAsync();
        };
        SettingsReplayTutorial.Click += (_, _) =>
        {
            SettingsOverlay.IsVisible = false;
            ShowHome();
            ShowTutorial(0);
        };
        ModsButton.Click += (_, _) => ModsOverlay.IsVisible = true;
        ModsClose.Click += (_, _) => ModsOverlay.IsVisible = false;
        ModsOpenProject.Click += async (_, _) =>
        {
            ModsOverlay.IsVisible = false;
            await OpenAsync();
            if (_session.FilePath != null) HideHome();
        };
        ModsOpenFolder.Click += (_, _) => OpenModsFolder();
        ModsFromBeamNG.Click += async (_, _) =>
        {
            ModsOverlay.IsVisible = false;
            await OpenBeamNGImportAsync();
        };
        ModsFreeLibrary.Click += async (_, _) =>
        {
            ModsOverlay.IsVisible = false;
            await OpenFreeLibraryAsync();
        };
        TopView3D.Click += (_, _) => SetView(CameraView.Perspective);
        TopViewFront.Click += (_, _) => SetView(CameraView.Front);
        TopViewSide.Click += (_, _) => SetView(CameraView.Side);
        TopViewTop.Click += (_, _) => SetView(CameraView.Top);
        TopExportButton.Click += (_, _) =>
        {
            if (_mapStudio) _ = ExportMapAsync(false);
            else _ = ExportModAsync(false, false, skipWizard: ModeBox.SelectedIndex <= 0);
        };
        CommandsToggle.Click += (_, _) =>
        {
            _commandsOpen = !_commandsOpen;
            ApplySimpleChrome();
        };
        AutomationBack.Click += (_, _) => SetAutomationStep(_automationStep - 1);
        AutomationNext.Click += (_, _) => SetAutomationStep(_automationStep + 1);
        _homeReady = true;
        ApplySimpleChrome();
        BuildMapCreator();
    }

    private void ShowHome()
    {
        HomeHub.IsVisible = true;
        TopBar.IsVisible = false;
        TutorialOverlay.IsVisible = false;
        SettingsOverlay.IsVisible = false;
        ModsOverlay.IsVisible = false;
    }

    private void HideHome()
    {
        HomeHub.IsVisible = false;
        TopBar.IsVisible = true;
        ApplySimpleChrome();
    }

    private void ShowSettingsOverlay()
    {
        SettingsModsPath.Text = BeamNGLocator.FindModsFolder(_session.Project.BeamNGModsFolder) ?? _session.Project.BeamNGModsFolder;
        SettingsBeamNGPath.Text = BeamNGVehicleCatalog.BestVehiclesFolder(_session.Settings.BeamNGInstallFolder) ?? _session.Settings.BeamNGInstallFolder ?? "";
        SettingsIncludeMechanical.IsChecked = _session.Settings.IncludeMechanicalMeshes;
        SettingsOverlay.IsVisible = true;
        ModsOverlay.IsVisible = false;
    }

    private void SetMode(int index)
    {
        ModeBox.SelectedIndex = index;
        SettingsOverlay.IsVisible = false;
        ApplySimpleChrome();
    }

    private void OpenModsFolder()
    {
        var mods = BeamNGLocator.FindModsFolder(_session.Project.BeamNGModsFolder);
        if (mods == null)
        {
            _session.Log("BeamNG mods folder was not found. Choose it in Settings.");
            ShowSettingsOverlay();
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = mods, UseShellExecute = true });
        ModsOverlay.IsVisible = false;
    }

    private void StartAircraft()
    {
        HideHome();
        LeaveMapStudio();
        _automation = false;
        _aircraft = true;
        _builtCar = false;
        WorkspaceTabs.SelectedIndex = 0;
        ApplySimpleChrome();
        BuildAircraftGuide();
        _session.Log("Aircraft Creation: pick an airframe, mold it, then add wings and thrusters.");
    }

    private void ApplySimpleChrome()
    {
        if (!_homeReady) return;
        var simple = ModeBox.SelectedIndex <= 0;
        AdvancedFileButtons.IsVisible = !simple;
        AdvancedToolsBar.IsVisible = !simple;
        TutorialButton.IsVisible = !simple;
        SettingsButton.IsVisible = !simple;
        LicenseButton.IsVisible = !simple;
        CommandsToggle.IsVisible = !simple;
        CommandDock.IsVisible = !simple || _commandsOpen;
        DesignerRight.IsVisible = !simple && !_automation && !_mapStudio && !_aircraft && !_builtCar && !_scratchStudio;
        DesignerLeft.IsVisible = !_mapStudio;
        AutomationBar.IsVisible = false;
        AutomationHost.IsVisible = _automation || _aircraft || _builtCar || _scratchStudio;
        BeginnerHint.IsVisible = false;
        var guided = _automation || _mapStudio || _aircraft || _builtCar || _scratchStudio;
        CreateSection.IsVisible = !guided;
        ShapeSection.IsVisible = !guided;
        ViewSection.IsVisible = !guided && !simple;
        QuickStartCard.IsVisible = false;
        ViewportToolbar.IsVisible = !simple || InCarStudio;
        RendererLabel.IsVisible = !simple;
        ViewportLegendText.Text = InCarStudio
            ? "Drag a fixture onto the car  ·  Right-drag to rotate  ·  Scroll to zoom"
            : simple
            ? "Left-drag to mold  ·  Right-drag to rotate  ·  Scroll to zoom"
            : "Right-drag: Orbit  |  Scroll: Zoom  |  Shift+Right-drag: Pan  |  Click: Select";
        TopExportButton.Content = _mapStudio ? "EXPORT MAP" : "EXPORT TO BEAMNG";
        WorkspaceTitle.Text = _mapStudio ? "CREATE A MAP" : _automation ? "AUTOMATION STYLE" : _aircraft ? "AIRCRAFT CREATION" : (_builtCar || _scratchStudio) ? "CAR STUDIO" : "BEAMNG MOD STUDIO";
        WorkspaceTabs.Classes.Set("clean", simple);
        HideSimpleTabStrip(simple);
        HideScratchCadTools(simple);
        if (_aircraft) BuildAircraftGuide();
        else if (_builtCar) BuildReadyCard();
        else if (_scratchStudio) BuildScratchStudio();
        ShowCarStudioChrome();

        var showAllTabs = !simple;
        TabBlueprint.IsVisible = showAllTabs;
        TabJBeam.IsVisible = showAllTabs;
        TabCrash.IsVisible = showAllTabs;
        TabExport.IsVisible = showAllTabs;
        TabEngine.IsVisible = showAllTabs;
        TabInspector.IsVisible = showAllTabs;
        TabAircraft.IsVisible = showAllTabs || (!_mapStudio && WorkspaceTabs.SelectedIndex == 6);
        TabMap.IsVisible = showAllTabs || _mapStudio;
        TabDesigner.IsVisible = !_mapStudio;
        if (_mapStudio)
            WorkspaceTabs.SelectedIndex = 7;
        else if (simple && WorkspaceTabs.SelectedIndex is not (0 or 6))
            WorkspaceTabs.SelectedIndex = 0;
        PlaceViewport(_mapStudio || WorkspaceTabs.SelectedIndex == 7);
    }

    private void HideSimpleTabStrip(bool hide)
    {
        foreach (var strip in WorkspaceTabs.GetVisualDescendants().OfType<TabStrip>())
            strip.IsVisible = !hide;
    }

    private void HideScratchCadTools(bool simple)
    {
        var hide = simple;
        ObjectModeButton.IsVisible = !hide;
        VertexModeButton.IsVisible = !hide;
        SaveProfileButton.IsVisible = !hide;
        LoftButton.IsVisible = !hide;
        SweepButton.IsVisible = !hide;
        ClearProfilesButton.IsVisible = !hide;
        ProfileCountLabel.IsVisible = !hide;
        CutBoxButton.IsVisible = !hide;
        CutCylinderButton.IsVisible = !hide;
        CutPlaneButton.IsVisible = !hide;
        CabinThicknessBox.IsVisible = !hide;
        CabinOffsetButton.IsVisible = !hide;
    }

    private void EnterBuiltCar(string hint)
    {
        HideHome();
        LeaveMapStudio();
        _automation = false;
        _aircraft = false;
        _builtCar = true;
        _builtCarHint = hint;
        WorkspaceTabs.SelectedIndex = 0;
        GenerateJBeam(null);
        _session.Project.ShowJBeam = false;
        _session.Project.ShowBlueprint = false;
        _session.EditMode = EditMode.Object;
        Viewport.FixturePlaceMode = false;
        Viewport.ShowAxes = false;
        Viewport.ShowGrid = false;
        _fixturePanel = true;
        var body = BodyObject();
        if (body != null) _session.Project.SelectOnly(body.Id);
        Viewport.FrameAll();
        RefreshUi();
        ApplySimpleChrome();
        _session.Log(hint);
    }

    private void BuildReadyCard()
    {
        if (!_homeReady || !_builtCar) return;
        AutomationHost.Children.Clear();
        AutomationHost.IsVisible = true;
        AutomationHost.Children.Add(new TextBlock
        {
            Text = "CAR STUDIO",
            FontSize = 18,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White
        });
        AutomationHost.Children.Add(MutedText(_builtCarHint));
        AutomationHost.Children.Add(MutedText("MOLD shapes the body. FIXTURES lets you drag lights, wheels, and trim onto the car. PAINT sets the color."));
        var export = new Button
        {
            Content = "EXPORT TO BEAMNG",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        export.Click += (_, _) => _ = ExportModAsync(false, false, skipWizard: true);
        AutomationHost.Children.Add(export);
    }

    private string SimpleStatus()
    {
        if (!string.IsNullOrWhiteSpace(_fixtureHint)) return _fixtureHint;
        if (_mapStudio) return "Map Creator. Left-drag to shape the ground. Right-drag turns the view.";
        if (_automation) return "Automation Style. Follow the step on the left, then click Next Step.";
        if (_aircraft) return "Aircraft Creation. Pick an airframe, mold it, then export.";
        if (_builtCar) return "Your car is ready. Mold the shape if you want, then Export to BeamNG.";
        return "Start From Scratch. Draw a shape or pick a starter body.";
    }

    private string GpuStatus()
    {
        var renderer = Viewport.RendererName ?? "";
        if (string.IsNullOrWhiteSpace(renderer)) renderer = "CPU Software";
        return "GPU: " + renderer + " | " + Viewport.FramesPerSecond + " FPS";
    }

    private void StartAutomation()
    {
        HideHome();
        LeaveMapStudio();
        _automation = true;
        _builtCar = false;
        _scratchStudio = false;
        _fixturePanel = true;
        _automationStep = 0;
        ModeBox.SelectedIndex = 0;
        WorkspaceTabs.SelectedIndex = 0;
        _session.NewProject();
        ApplySimpleChrome();
        BuildAutomationStep();
        _session.Log("Automation Style: pick a body, then mold it with the mouse.");
    }

    private void SetAutomationStep(int step)
    {
        _automationStep = Math.Clamp(step, 0, AutomationSteps.Length - 1);
        if (_automationStep == 1)
            EnterMoldStep();
        if (_automationStep == 2 || _automationStep == 3)
            _shapeBase = BodyObject()?.Mesh.Clone();
        if (_automationStep == 5)
            ApplyAutomationExportDefaults();
        ApplySimpleChrome();
        BuildAutomationStep();
    }

    private void BuildAutomationStep()
    {
        AutomationStepLabel.Text = AutomationSteps[_automationStep] + "    " + (_automationStep + 1) + " of 6";
        AutomationBack.IsEnabled = _automationStep > 0;
        AutomationNext.IsVisible = _automationStep < AutomationSteps.Length - 1;
        AutomationHost.Children.Clear();
        AutomationHost.Children.Add(new TextBlock
        {
            Text = AutomationSteps[_automationStep],
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White
        });
        switch (_automationStep)
        {
            case 0: BuildPickBody(); break;
            case 1: BuildMoldStep(); break;
            case 2: BuildPaintStep(); break;
            case 3: BuildEngineStep(); break;
            case 4: BuildInteriorStep(); break;
            default: BuildExportStep(); break;
        }
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var back = new Button { Content = "← BACK", IsEnabled = _automationStep > 0 };
        back.Click += (_, _) => SetAutomationStep(_automationStep - 1);
        nav.Children.Add(back);
        if (_automationStep < AutomationSteps.Length - 1)
        {
            var next = new Button { Content = "NEXT STEP →", Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Stretch };
            next.Click += (_, _) => SetAutomationStep(_automationStep + 1);
            nav.Children.Add(next);
        }
        AutomationHost.Children.Add(nav);
    }

    private string _pickBodyTab = "";

    private void BuildPickBody()
    {
        var beamngReady = BeamNGVehicleCatalog.IsDetected(_session.Settings.BeamNGInstallFolder);
        if (string.IsNullOrWhiteSpace(_pickBodyTab))
            _pickBodyTab = beamngReady ? "MY BEAMNG CARS" : "BUILT-IN CARS";

        var tabs = new WrapPanel();
        if (beamngReady)
            tabs.Children.Add(PickTab("MY BEAMNG CARS"));
        tabs.Children.Add(PickTab("BUILT-IN CARS"));
        tabs.Children.Add(PickTab("FREE 3D CAR LIBRARY"));
        AutomationHost.Children.Add(tabs);

        if (_pickBodyTab == "MY BEAMNG CARS" && beamngReady)
        {
            AutomationHost.Children.Add(MutedText("Your installed BeamNG.drive cars, read-only from the real game folder."));
            var open = new Button { Content = "OPEN MY BEAMNG CARS", HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "big", "accent" } };
            open.Click += async (_, _) => await OpenBeamNGImportAsync();
            AutomationHost.Children.Add(open);
            var browse = new Button { Content = "CHOOSE BEAMNG.DRIVE FOLDER", HorizontalAlignment = HorizontalAlignment.Stretch };
            browse.Click += async (_, _) => await BrowseBeamNGInstallAsync();
            AutomationHost.Children.Add(browse);
            _ = FillBeamNGThumbnailsAsync();
            return;
        }

        if (_pickBodyTab == "FREE 3D CAR LIBRARY")
        {
            AutomationHost.Children.Add(MutedText("Search the free artist cars, or paste a direct .glb URL."));
            var library = new Button { Content = "FREE 3D CAR LIBRARY", HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "big", "accent" } };
            library.Click += async (_, _) => await OpenFreeLibraryAsync();
            AutomationHost.Children.Add(library);
            return;
        }

        AutomationHost.Children.Add(MutedText("Pick a real artist car. Paint, glass, wheels, and cabin are already on the model."));
        foreach (var style in new[] { "Coupe", "Sedan", "Muscle", "Hatchback", "SUV", "Pickup Truck", "Supercar", "Van", "Off-Road" })
        {
            var captured = style;
            var button = new Button { Content = captured, HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "big" } };
            if (captured == _bodyStyle) button.Classes.Add("accent");
            button.Click += (_, _) => PlaceStarterBody(captured);
            AutomationHost.Children.Add(button);
        }
    }

    private Button PickTab(string label)
    {
        var button = new Button { Content = label, Classes = { "pill" } };
        if (label == _pickBodyTab) button.Classes.Add("accent");
        button.Click += (_, _) =>
        {
            _pickBodyTab = label;
            BuildAutomationStep();
        };
        return button;
    }

    private async Task BrowseBeamNGInstallAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
        {
            Title = "Choose BeamNG.drive or content/vehicles"
        });
        var path = folders.Count == 0 ? null : folders[0].TryGetLocalPath();
        if (path == null) return;
        _session.Settings.BeamNGInstallFolder = path;
        _session.Settings.Save();
        SettingsBeamNGPath.Text = BeamNGVehicleCatalog.BestVehiclesFolder(path) ?? path;
        BeamNGFixtureIndex.Start(path);
        _session.Log("BeamNG.drive folder set to " + path + ". Game files stay read-only.");
        if (_automation && _automationStep == 0) BuildAutomationStep();
    }

    private void PlaceStarterBody(string style)
    {
        _bodyStyle = style;
        _session.Edit("Pick body", () =>
        {
            _session.Project.Objects.Clear();
            BlueprintTemplateBuilder.BuildStarter(_session.Project, style);
            var body = BodyObject();
            if (body != null) _session.Project.SelectOnly(body.Id);
            _session.Project.Name = style;
            _session.Project.SymmetryX = true;
            _session.Project.Specs.CarModelName = "bms_" + style.Replace(" ", "_").ToLowerInvariant();
        });
        _shapeBase = BodyObject()?.Mesh.Clone();
        SnapshotLatticeRest();
        _shapeLength = _shapeWidth = _shapeRoof = 1f;
        _shapeHood = _shapeFlare = _shapeStance = _shapeOverhang = 0f;
        _latticeCage = null;
        SnapshotPartOrigins();
        Viewport.FrameAll();
        _session.Log(style + " body created with classified wheels, lights, bumpers, and windows.");
        if (_automation) BuildAutomationStep();
        else if (_scratchStudio) BuildScratchStudio();
        ApplySimpleChrome();
    }

    private void EnterMoldStep()
    {
        if (BodyObject() == null)
            PlaceStarterBody(_bodyStyle);
        _session.EditMode = EditMode.Mold;
        _session.Project.SymmetryX = true;
        Viewport.Brush = SculptBrush.Grab;
        var body = BodyObject();
        if (body != null) _session.Project.SelectOnly(body.Id);
        _shapeBase ??= body?.Mesh.Clone();
        if (_latticeRest.Count == 0) SnapshotLatticeRest();
        Viewport.ShowLattice = true;
        RefreshLatticeCage();
        _session.Log("Mold mode is on. Drag the lattice cage or the body. Symmetry X is on.");
    }

    private void BuildMoldStep()
    {
        AutomationHost.Children.Add(MutedText("Smooth lattice molding keeps panel gaps and reflections. Drag a cage point, or use the sliders."));
        AutomationHost.Children.Add(ShapeSlider("Hood Length", 0.85, 1.2, _shapeLength, v => { _shapeLength = (float)v; ApplyShapeSliders(); }));
        AutomationHost.Children.Add(ShapeSlider("Fender Width", 0.85, 1.2, _shapeWidth, v => { _shapeWidth = (float)v; ApplyShapeSliders(); }));
        AutomationHost.Children.Add(ShapeSlider("Roofline", 0.85, 1.2, _shapeRoof, v => { _shapeRoof = (float)v; ApplyShapeSliders(); }));
        AutomationHost.Children.Add(ShapeSlider("Hood Slope", -0.12, 0.12, _shapeHood, v => { _shapeHood = (float)v; ApplyShapeSliders(); }));
        AutomationHost.Children.Add(ShapeSlider("Stance", -0.08, 0.08, _shapeStance, v => { _shapeStance = (float)v; ApplyShapeSliders(); }));
        AutomationHost.Children.Add(ShapeSlider("Overhangs", -0.12, 0.18, _shapeOverhang, v => { _shapeOverhang = (float)v; ApplyShapeSliders(); }));
        AutomationHost.Children.Add(ShapeSlider("Fender Flare", 0, 0.12, _shapeFlare, v => { _shapeFlare = (float)v; ApplyShapeSliders(); }));
        AutomationHost.Children.Add(ShapeSlider("Brush Size", 0.1, 1.5, Viewport.BrushRadius, v =>
        {
            Viewport.BrushRadius = (float)v;
            BrushRadiusSlider.Value = v;
            Viewport.RequestRedraw();
        }));
        var brushes = new WrapPanel();
        brushes.Children.Add(MoldButton("Grab", SculptBrush.Grab));
        brushes.Children.Add(MoldButton("Smooth", SculptBrush.Smooth));
        brushes.Children.Add(MoldButton("Inflate", SculptBrush.Inflate));
        AutomationHost.Children.Add(brushes);
    }

    private void SnapshotLatticeRest()
    {
        _latticeRest.Clear();
        var bounds = Aabb.Empty;
        foreach (var obj in _session.Project.Objects)
        {
            _latticeRest[obj.Id] = obj.Mesh.Clone();
            obj.Mesh.RecalculateBounds();
            bounds = Aabb.Union(bounds, obj.Mesh.Bounds);
        }
        _latticeBounds = bounds;
        _shapeBase = BodyObject()?.Mesh.Clone();
    }

    private LatticeControls CurrentLatticeControls() => new()
    {
        Length = _shapeLength,
        Width = _shapeWidth,
        Roof = _shapeRoof,
        Hood = _shapeHood,
        Stance = _shapeStance,
        Overhang = _shapeOverhang,
        Flare = _shapeFlare
    };

    private void RefreshLatticeCage()
    {
        if (_latticeBounds.IsEmpty) SnapshotLatticeRest();
        var cage = _latticeCage != null
            ? SmoothLatticeMold.FromFlat(_latticeCage)
            : SmoothLatticeMold.BuildCage(_latticeBounds, CurrentLatticeControls());
        _latticeCage = SmoothLatticeMold.Flatten(cage);
        Viewport.LatticePoints = _latticeCage;
        Viewport.RequestRedraw();
    }

    private void ApplyShapeSliders()
    {
        if (_latticeRest.Count == 0) SnapshotLatticeRest();
        if (_latticeBounds.IsEmpty) return;
        _latticeCage = null;
        var cage = SmoothLatticeMold.BuildCage(_latticeBounds, CurrentLatticeControls());
        ApplyLatticeCage(cage);
        _session.Project.LatticeLength = _shapeLength;
        _session.Project.LatticeWidth = _shapeWidth;
        _session.Project.LatticeRoof = _shapeRoof;
        _session.Project.LatticeHood = _shapeHood;
        _session.Project.LatticeOverhang = _shapeOverhang;
    }

    private void ApplyLatticeCage(Vector3[,,] cage)
    {
        foreach (var obj in _session.Project.Objects)
        {
            if (!_latticeRest.TryGetValue(obj.Id, out var rest)) continue;
            obj.Mesh = rest.Clone();
            var wheel = obj.Category is ComponentCategory.Wheel or ComponentCategory.Tire or ComponentCategory.Rim
                || obj.Name.Contains("wheel", StringComparison.OrdinalIgnoreCase)
                || obj.Name.Contains("tire", StringComparison.OrdinalIgnoreCase);
            if (wheel)
            {
                obj.Mesh.RecalculateBounds();
                var center = obj.Mesh.Bounds.Center;
                var moved = SmoothLatticeMold.Evaluate(cage, _latticeBounds, center);
                var delta = moved - center;
                foreach (var vertex in obj.Mesh.Vertices)
                    vertex.Position += delta;
                obj.Mesh.RecalculateAll();
                continue;
            }
            SmoothLatticeMold.ApplyCage(obj.Mesh, _latticeBounds, cage);
        }
        _latticeCage = SmoothLatticeMold.Flatten(cage);
        Viewport.LatticePoints = _latticeCage;
        Viewport.ShowLattice = true;
        Viewport.RequestRedraw();
    }

    private void BuildPaintStep()
    {
        AutomationHost.Children.Add(MutedText("Pick a paint color, then set the finish, glass tint, and wheels."));
        var swatches = new WrapPanel();
        foreach (var hex in new[] { "#cfd5dc", "#3d6ea8", "#b33a3a", "#2f2f32", "#d8c7a1", "#f2f2f2", "#1f6b3a", "#d67a1f" })
        {
            var paint = hex;
            var button = new Button { Width = 36, Height = 28, Background = new SolidColorBrush(Color.Parse(paint)) };
            button.Click += (_, _) => PaintBody(paint);
            swatches.Children.Add(button);
        }
        AutomationHost.Children.Add(swatches);
        if (ModeBox.SelectedIndex > 0)
        {
            var colorBox = new TextBox { Text = BodyObject()?.BaseColor ?? "#cfd5dc", Watermark = "#3d6ea8" };
            var applyColor = new Button { Content = "Apply Paint Color" };
            applyColor.Click += (_, _) => PaintBody(colorBox.Text ?? "#cfd5dc");
            AutomationHost.Children.Add(colorBox);
            AutomationHost.Children.Add(applyColor);
            AutomationHost.Children.Add(ShapeSlider("Metallic", 0, 1, BodyObject()?.Metallic ?? 0.05, v => SetFinish((float)v, null)));
            AutomationHost.Children.Add(ShapeSlider("Gloss", 0, 1, BodyObject()?.Gloss ?? 0.35, v => SetFinish(null, (float)v)));
            AutomationHost.Children.Add(ShapeSlider("Window Tint", 0, 0.8, 0.15, v => TintWindows((float)v)));
            AutomationHost.Children.Add(ShapeSlider("Wheel Size", 0.8, 1.3, _wheelScale, v => ScaleWheels((float)v)));
        }
        var spoiler = new CheckBox { Content = "Spoiler", IsChecked = _spoiler };
        spoiler.IsCheckedChanged += (_, _) =>
        {
            if (spoiler.IsChecked == true == _spoiler) return;
            ToggleSpoiler(spoiler.IsChecked == true);
        };
        var sport = new CheckBox { Content = "Sport Bumpers", IsChecked = _sportBumpers };
        sport.IsCheckedChanged += (_, _) =>
        {
            if (sport.IsChecked == true == _sportBumpers) return;
            ToggleSportBumpers(sport.IsChecked == true);
        };
        AutomationHost.Children.Add(spoiler);
        AutomationHost.Children.Add(sport);
    }

    private void BuildEngineStep()
    {
        AutomationHost.Children.Add(MutedText("These choices are written into the JBeam powertrain when you export."));
        AutomationHost.Children.Add(ChoiceRow("Drivetrain", new[] { "AWD", "RWD", "FWD" }, _session.Project.Specs.Drivetrain, v => _session.Project.Specs.Drivetrain = v));
        AutomationHost.Children.Add(ChoiceRow("Engine", new[] { "I4 Turbo", "Boxer-4 Turbo", "V6", "V8", "V10", "Electric" }, EngineLabel(), ApplyEngineChoice));
        AutomationHost.Children.Add(ShapeSlider("Target Horsepower", 80, 800, _session.Project.Mechanical.TargetHorsepower, v =>
        {
            _session.Project.Mechanical.TargetHorsepower = v;
            _session.Project.Specs.Horsepower = v;
        }));
        AutomationHost.Children.Add(ChoiceRow("Transmission", new[] { "Manual", "Automatic", "DCT" }, _session.Project.Mechanical.TransmissionKind, v =>
        {
            _session.Project.Mechanical.TransmissionKind = v;
            _session.Project.Specs.Transmission = v;
        }));
        if (ModeBox.SelectedIndex > 0)
        {
            AutomationHost.Children.Add(new CurveGraph { Setup = _session.Project.Mechanical, Height = 160 });
            AutomationHost.Children.Add(MutedText($"Calculated peak {MechanicalCurves.PeakHorsepower(_session.Project.Mechanical):0} hp."));
        }
    }

    private void BuildInteriorStep()
    {
        AutomationHost.Children.Add(ChoiceRow("Style", new[] { "Street", "Sport", "Classic", "Race" }, _interiorStyle, v => _interiorStyle = v));
        AutomationHost.Children.Add(ChoiceRow("Drive", new[] { "LHD", "RHD" }, _rightHandDrive ? "RHD" : "LHD", v => _rightHandDrive = v == "RHD"));
        var color = new TextBox { Text = _interiorColor };
        AutomationHost.Children.Add(new TextBlock { Text = "Interior Color", Classes = { "muted" } });
        AutomationHost.Children.Add(color);
        var build = new Button { Content = "Build Fitted Interior", Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        build.Click += (_, _) =>
        {
            _interiorColor = string.IsNullOrWhiteSpace(color.Text) ? "#2A2D32" : color.Text!;
            BuildFittedInterior();
        };
        var cutaway = new Button { Content = "Cutaway View", HorizontalAlignment = HorizontalAlignment.Stretch };
        cutaway.Click += (_, _) =>
        {
            _session.Project.HalfCarCutaway = !_session.Project.HalfCarCutaway;
            HalfCarBox.IsChecked = _session.Project.HalfCarCutaway;
            Viewport.RequestRedraw();
        };
        AutomationHost.Children.Add(build);
        AutomationHost.Children.Add(cutaway);
    }

    private void BuildExportStep()
    {
        if (ModeBox.SelectedIndex <= 0)
        {
            AutomationHost.Children.Add(ChoiceRow("Material", new[] { "Steel", "Aluminum", "Carbon Fiber" }, MaterialLabel(), v =>
            {
                var material = v == "Aluminum" ? "Aluminum" : v == "Carbon Fiber" ? "CarbonFiber" : "MildSteel";
                _session.Project.Realism.ChassisMaterial = material;
                _session.Project.Specs.ChassisMaterial = material;
            }));
        }
        else
        {
            AutomationHost.Children.Add(ChoiceRow("Chassis Material", new[] { "MildSteel", "HighStrengthSteel", "Aluminum", "CarbonFiber", "HeavyTubeSteel" }, _session.Project.Realism.ChassisMaterial, v =>
            {
                _session.Project.Realism.ChassisMaterial = v;
                _session.Project.Specs.ChassisMaterial = v;
            }));
            AutomationHost.Children.Add(ChoiceRow("Safety Era", new[] { "Classic", "Modern", "RaceRollCage" }, _session.Project.Realism.SafetyEra, v =>
            {
                _session.Project.Realism.SafetyEra = v;
                _session.Project.SafetyEra = v;
            }));
            AutomationHost.Children.Add(ShapeSlider("Curb Weight kg", 800, 2800, _session.Project.Realism.CurbWeightKg, v =>
            {
                _session.Project.Realism.CurbWeightKg = v;
                _session.Project.Specs.CurbWeightKg = v;
            }));
        }
        var export = new Button
        {
            Content = "EXPORT TO BEAMNG",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        export.Click += (_, _) => _ = ExportAutomationAsync(false, false);
        var install = new Button { Content = "Install to BeamNG Mods Folder", HorizontalAlignment = HorizontalAlignment.Stretch };
        install.Click += (_, _) => _ = ExportAutomationAsync(true, false);
        var launch = new Button { Content = "Launch BeamNG", HorizontalAlignment = HorizontalAlignment.Stretch };
        launch.Click += (_, _) => _ = ExportAutomationAsync(true, true);
        AutomationHost.Children.Add(export);
        AutomationHost.Children.Add(install);
        AutomationHost.Children.Add(launch);
    }

    private async Task ExportAutomationAsync(bool install, bool launch)
    {
        ApplyAutomationExportDefaults();
        GenerateJBeam(null);
        await ExportModAsync(install, launch, skipWizard: true);
    }

    private void ApplyAutomationExportDefaults()
    {
        if (_session.Project.Realism.CurbWeightKg < 200)
            _session.Project.Realism.CurbWeightKg = 1400;
        _session.Project.Specs.Drivetrain = string.IsNullOrWhiteSpace(_session.Project.Specs.Drivetrain) ? "AWD" : _session.Project.Specs.Drivetrain;
    }

    private void BuildFittedInterior()
    {
        var body = BodyObject();
        if (body == null)
        {
            _session.Log("Pick a body before building the interior.");
            return;
        }
        _session.Edit("Fitted interior", () =>
        {
            _session.Project.Objects.RemoveAll(o => o.ClassificationReason == "Fitted by the Automation Style builder.");
            var cabin = ParametricInterior.Measure(body.Mesh);
            var parts = ParametricInterior.Build(body.Mesh, new InteriorRequest
            {
                Cabin = cabin,
                Seating = _interiorStyle == "Race" ? "StrippedRace" : "FourFiveSeat",
                RightHandDrive = _rightHandDrive,
                Style = _interiorStyle == "Race" ? "Race" : _interiorStyle,
                ManualTransmission = _session.Project.Mechanical.TransmissionKind.Contains("Manual", StringComparison.OrdinalIgnoreCase),
                Color = _interiorColor
            });
            foreach (var part in parts)
            {
                if (!CategoryNames.TryParse(part.Category, out var category))
                    category = ComponentCategory.Unclassified;
                _session.Project.Objects.Add(new SceneObject
                {
                    Name = part.Name,
                    Mesh = part.Mesh,
                    Category = category,
                    Material = StructuralMaterial.FiberglassPlastic,
                    BaseColor = part.Color,
                    CategoryManuallySet = true,
                    ClassificationReason = "Fitted by the Automation Style builder.",
                    Properties = ComponentPropertyFactory.Create(category)
                });
            }
            _session.Project.Specs.InteriorColor = _interiorColor;
            _session.Project.Specs.Handedness = _rightHandDrive ? CabinHandedness.RightHandDrive : CabinHandedness.LeftHandDrive;
        });
        SnapshotPartOrigins();
        _session.Log("Built a fitted interior from the current body.");
        Viewport.FrameAll();
    }

    private void ApplyEngineChoice(string choice)
    {
        var setup = _session.Project.Mechanical;
        switch (choice)
        {
            case "I4 Turbo":
                setup.EngineLayout = "Inline"; setup.Cylinders = 4; setup.Aspiration = "Turbo"; setup.BoostPsi = 12; setup.DisplacementL = 2.0; break;
            case "Boxer-4 Turbo":
                setup.EngineLayout = "Flat"; setup.Cylinders = 4; setup.Aspiration = "Turbo"; setup.BoostPsi = 14; setup.DisplacementL = 2.4; break;
            case "V6":
                setup.EngineLayout = "V"; setup.Cylinders = 6; setup.Aspiration = "NA"; setup.BoostPsi = 0; setup.DisplacementL = 3.5; break;
            case "V8":
                setup.EngineLayout = "V"; setup.Cylinders = 8; setup.Aspiration = "NA"; setup.BoostPsi = 0; setup.DisplacementL = 5.0; break;
            case "V10":
                setup.EngineLayout = "V"; setup.Cylinders = 10; setup.Aspiration = "NA"; setup.BoostPsi = 0; setup.DisplacementL = 5.2; break;
            default:
                setup.EngineLayout = "Electric"; setup.Cylinders = 0; setup.Aspiration = "NA"; setup.BoostPsi = 0; break;
        }
        _session.Project.Specs.EngineLayout = choice;
        BuildAutomationStep();
    }

    private string MaterialLabel()
    {
        var material = _session.Project.Realism.ChassisMaterial;
        if (material.Contains("Aluminum", StringComparison.OrdinalIgnoreCase)) return "Aluminum";
        if (material.Contains("Carbon", StringComparison.OrdinalIgnoreCase)) return "Carbon Fiber";
        return "Steel";
    }

    private string EngineLabel()
    {
        var setup = _session.Project.Mechanical;
        if (setup.EngineLayout.Contains("Electric", StringComparison.OrdinalIgnoreCase)) return "Electric";
        if (setup.EngineLayout.Contains("Flat", StringComparison.OrdinalIgnoreCase)) return "Boxer-4 Turbo";
        if (setup.Cylinders >= 10) return "V10";
        if (setup.Cylinders >= 8) return "V8";
        if (setup.Cylinders >= 6) return "V6";
        return "I4 Turbo";
    }

    private void PaintBody(string hex)
    {
        var painted = _session.Project.Objects.Where(IsPaintPart).ToList();
        if (painted.Count == 0)
        {
            var body = BodyObject();
            if (body == null) return;
            painted.Add(body);
        }
        _session.Edit("Paint", () =>
        {
            foreach (var part in painted)
            {
                part.BaseColor = hex;
                part.Surface = "Paint";
                part.Clearcoat = 1f;
            }
        });
        Viewport.RequestRedraw();
    }

    private void SetFinish(float? metallic, float? gloss)
    {
        var painted = _session.Project.Objects.Where(IsPaintPart).ToList();
        if (painted.Count == 0)
        {
            var body = BodyObject();
            if (body != null) painted.Add(body);
        }
        foreach (var part in painted)
        {
            if (metallic is float m) part.Metallic = m;
            if (gloss is float g) part.Gloss = g;
        }
        Viewport.RequestRedraw();
    }

    private static bool IsPaintPart(SceneObject obj) =>
        obj.Surface == "Paint"
        || obj.Category is ComponentCategory.BodyShell or ComponentCategory.Door or ComponentCategory.Hood
            or ComponentCategory.Trunk or ComponentCategory.Bumper or ComponentCategory.Fender;

    private void TintWindows(float tint)
    {
        var shade = (byte)Math.Clamp(180 - tint * 140, 40, 200);
        var hex = $"#{shade:X2}{Math.Min(255, shade + 30):X2}{Math.Min(255, shade + 50):X2}";
        foreach (var window in _session.Project.Objects.Where(o => o.Category == ComponentCategory.Window))
            window.BaseColor = hex;
        Viewport.RequestRedraw();
    }

    private void ScaleWheels(float scale)
    {
        if (Math.Abs(scale - _wheelScale) < 0.001f) return;
        var factor = scale / Math.Max(0.01f, _wheelScale);
        _wheelScale = scale;
        foreach (var wheel in _session.Project.Objects.Where(o => o.Category == ComponentCategory.Wheel))
            MeshModifiers.ScaleVertices(wheel.Mesh, new Vector3(factor, factor, factor), false);
        Viewport.RequestRedraw();
    }

    private void ToggleSpoiler(bool on)
    {
        _spoiler = on;
        _session.Project.Objects.RemoveAll(o => o.FixtureId == "spoiler_street_low" || o.Name == "Spoiler");
        var body = BodyObject();
        if (on && body != null)
        {
            body.Mesh.RecalculateBounds();
            var b = body.Mesh.Bounds;
            var def = FixtureCatalog.Find("spoiler_street_low");
            if (def != null)
                BlueprintTemplateBuilder.PlaceFixture(_session.Project, def, new Vector3(0, b.Max.Y - 0.08f, b.Max.Z - 0.04f), Vector3.UnitZ, false, "Created by the Automation Style builder.");
        }
        Viewport.RequestRedraw();
    }

    private void ToggleSportBumpers(bool on)
    {
        _sportBumpers = on;
        foreach (var bumper in _session.Project.Objects.Where(o => o.Category == ComponentCategory.Bumper))
            MeshModifiers.ScaleVertices(bumper.Mesh, on ? new Vector3(1.05f, 1.25f, 1.15f) : new Vector3(1f / 1.05f, 1f / 1.25f, 1f / 1.15f), false);
        Viewport.RequestRedraw();
    }

    private void BuildAircraftGuide()
    {
        if (!_homeReady || !_aircraft) return;
        AutomationHost.Children.Clear();
        AutomationHost.IsVisible = true;
        var titles = new[] { "1. PICK AIRFRAME TYPE", "2. MOLD SHAPE", "3. WINGS & THRUSTERS", "4. EXPORT TO BEAMNG" };
        _aircraftStep = Math.Clamp(_aircraftStep, 0, titles.Length - 1);
        AutomationHost.Children.Add(new TextBlock
        {
            Text = titles[_aircraftStep],
            FontSize = 18,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White
        });
        if (_aircraftStep == 0)
        {
            AutomationHost.Children.Add(MutedText("Pick a starter airframe. It is generated here, then you can mold it."));
            foreach (var kind in new[] { "Plane", "Jet", "Helicopter" })
            {
                var captured = kind;
                var button = new Button { Content = captured.ToUpperInvariant(), HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "homerow" } };
                button.Click += (_, _) => PlaceAirframe(captured);
                AutomationHost.Children.Add(button);
            }
        }
        else if (_aircraftStep == 1)
        {
            AutomationHost.Children.Add(MutedText("Left-drag on the aircraft to mold the shape · Right-drag to rotate"));
            _session.EditMode = EditMode.Mold;
            Viewport.Brush = SculptBrush.Grab;
        }
        else if (_aircraftStep == 2)
        {
            AutomationHost.Children.Add(MutedText("Add the flying parts, then classify them for BeamNG."));
            var wings = new Button { Content = "ADD WINGS", HorizontalAlignment = HorizontalAlignment.Stretch };
            wings.Click += (_, _) => AddAircraftPart("Wing", ComponentCategory.Wing, PrimitiveFactory.Box(6.4f, 1.1f, 0.12f));
            var thruster = new Button { Content = "ADD THRUSTER", HorizontalAlignment = HorizontalAlignment.Stretch };
            thruster.Click += (_, _) => AddAircraftPart("Jet Thruster", ComponentCategory.JetThruster, PrimitiveFactory.Cylinder(0.28f, 0.9f));
            var prop = new Button { Content = "ADD PROPELLER", HorizontalAlignment = HorizontalAlignment.Stretch };
            prop.Click += (_, _) => AddAircraftPart("Propeller", ComponentCategory.Propeller, PrimitiveFactory.Box(1.6f, 0.08f, 0.18f));
            AutomationHost.Children.Add(wings);
            AutomationHost.Children.Add(thruster);
            AutomationHost.Children.Add(prop);
        }
        else
        {
            var export = new Button { Content = "EXPORT TO BEAMNG", Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Stretch };
            export.Click += (_, _) =>
            {
                GenerateJBeam(null);
                _ = ExportModAsync(false, false, skipWizard: true);
            };
            AutomationHost.Children.Add(export);
        }

        var nav = new StackPanel { Orientation = Orientation.Horizontal };
        var back = new Button { Content = "← BACK" };
        back.Click += (_, _) => { _aircraftStep--; BuildAircraftGuide(); };
        var next = new Button { Content = "NEXT STEP →", Classes = { "accent" } };
        next.Click += (_, _) => { _aircraftStep++; BuildAircraftGuide(); };
        nav.Children.Add(back);
        if (_aircraftStep < 3) nav.Children.Add(next);
        AutomationHost.Children.Add(nav);
    }

    private void PlaceAirframe(string kind)
    {
        _session.Edit("Airframe", () =>
        {
            _session.Project.Objects.Clear();
            var mesh = kind == "Helicopter"
                ? PrimitiveFactory.Cylinder(0.7f, 4.2f)
                : PrimitiveFactory.Box(kind == "Jet" ? 1.3f : 1.6f, kind == "Jet" ? 7.2f : 6.4f, 1.3f);
            var body = new SceneObject
            {
                Name = kind + " Body",
                Mesh = mesh,
                Category = ComponentCategory.BodyShell,
                Material = StructuralMaterial.Aluminum,
                BaseColor = "#C5CDD6",
                CategoryManuallySet = true,
                ClassificationReason = "Created by Aircraft Creation."
            };
            _session.Project.Objects.Add(body);
            _session.Project.SelectOnly(body.Id);
        });
        Viewport.FrameAll();
        _aircraftStep = 1;
        BuildAircraftGuide();
    }

    private void AddAircraftPart(string name, ComponentCategory category, EditableMesh mesh)
    {
        _session.Edit("Add " + name, () =>
        {
            _session.Project.Objects.Add(new SceneObject
            {
                Name = name,
                Mesh = mesh,
                Category = category,
                Material = StructuralMaterial.Aluminum,
                CategoryManuallySet = true,
                ClassificationReason = "Created by Aircraft Creation."
            });
        });
        Viewport.FrameAll();
    }

    private SceneObject? BodyObject() =>
        _session.Project.Objects.Where(o => o.Category == ComponentCategory.BodyShell)
            .OrderByDescending(o => o.Mesh.TriangleCount)
            .FirstOrDefault();

    private Button MoldButton(string label, SculptBrush brush)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) =>
        {
            _session.EditMode = EditMode.Mold;
            Viewport.Brush = brush;
            SetBrush(brush);
        };
        return button;
    }

    private static TextBlock MutedText(string text) => new() { Text = text, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };

    private Control ShapeSlider(string label, double min, double max, double value, Action<double> apply)
    {
        var caption = new TextBlock { Text = $"{label} {value:0.00}", Classes = { "muted" } };
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max) };
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != nameof(Slider.Value)) return;
            caption.Text = $"{label} {slider.Value:0.00}";
            apply(slider.Value);
        };
        var stack = new StackPanel();
        stack.Children.Add(caption);
        stack.Children.Add(slider);
        return stack;
    }

    private Control ChoiceRow(string label, string[] items, string selected, Action<string> apply)
    {
        var row = new WrapPanel();
        row.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White });
        foreach (var item in items)
        {
            var captured = item;
            var button = new Button { Content = captured };
            if (captured == selected) button.Classes.Add("accent");
            button.Click += (_, _) =>
            {
                apply(captured);
                if (_automationStep != 3) BuildAutomationStep();
            };
            row.Children.Add(button);
        }
        return row;
    }

    private async Task FillBeamNGThumbnailsAsync()
    {
        List<BeamNGVehicleZip> cars;
        try
        {
            cars = await Task.Run(() => BeamNGVehicleCatalog.ListInstalledCars(_session.Settings.BeamNGInstallFolder, includeProps: false, readPreview: true));
        }
        catch
        {
            return;
        }
        if (!_automation || _automationStep != 0 || _pickBodyTab != "MY BEAMNG CARS") return;
        var grid = new WrapPanel();
        foreach (var car in cars.Take(12))
        {
            var captured = car;
            var panel = new StackPanel { Width = 132, Margin = new Thickness(4), Spacing = 4 };
            var image = new Image { Height = 72, Stretch = Stretch.Uniform };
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
            panel.Children.Add(image);
            panel.Children.Add(new TextBlock { Text = car.DisplayName, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, FontSize = 11 });
            var load = new Button { Content = "LOAD", HorizontalAlignment = HorizontalAlignment.Stretch };
            load.Click += async (_, _) =>
            {
                try
                {
                    var model = await Task.Run(() => BeamNGStudioLoader.LoadStockCar(captured, _session.Settings.IncludeMechanicalMeshes));
                    BeamNGStudioLoader.ApplyToProject(_session, captured, model);
                    SnapshotLatticeRest();
                    EnterBuiltCar("Your BeamNG car is in the studio. The game files were not changed.");
                }
                catch (Exception ex)
                {
                    _session.Log(ex.Message);
                }
            };
            panel.Children.Add(load);
            grid.Children.Add(panel);
        }
        AutomationHost.Children.Add(grid);
    }
}
