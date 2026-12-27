// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;
using BMS.Map;

namespace BMS.App;

public partial class MainWindow
{
    private bool _phaseUiReady;
    private string _crashFocus = "all";
    private readonly List<string> _crashReport = new();

    private void WirePhases()
    {
        OpenJBeamTab.Click += (_, _) => WorkspaceTabs.SelectedIndex = 2;
        OpenCrashTab.Click += (_, _) => WorkspaceTabs.SelectedIndex = 3;
        OpenExportTab.Click += (_, _) => WorkspaceTabs.SelectedIndex = 4;
        OpenEngineTab.Click += (_, _) => WorkspaceTabs.SelectedIndex = 5;
        OpenAircraftTab.Click += (_, _) => WorkspaceTabs.SelectedIndex = 6;
        OpenMapTab.Click += (_, _) =>
        {
            _mapStudio = true;
            _automation = false;
            WorkspaceTabs.SelectedIndex = 7;
            EnsureTerrain();
            ApplySimpleChrome();
            BuildMapCreator();
            Viewport.FrameMap();
        };
        WorkspaceTabs.SelectionChanged += (_, _) =>
        {
            if (WorkspaceTabs.SelectedIndex != 7 && _mapStudio && ModeBox.SelectedIndex > 0)
                LeaveMapStudio();
            Viewport.TerrainSculptMode = (WorkspaceTabs.SelectedIndex == 7 || _mapStudio) && _session.Project.ShowTerrain;
            PlaceViewport(WorkspaceTabs.SelectedIndex == 7 || _mapStudio);
            RefreshPhasePanels();
        };
        Viewport.JBeamNodePicked += id => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _session.Project.SelectedJBeamNode = id;
            _session.Log("Selected JBeam node " + id);
            RefreshPhasePanels();
        });
        Viewport.JBeamBeamPicked += (a, b) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _session.Project.SelectedJBeamBeam = a + "|" + b;
            _session.Log("Selected JBeam beam " + a + " – " + b);
            RefreshPhasePanels();
        });
        Viewport.TerrainStrokeStarted += () => _session.BeginEdit("Terrain stroke");
        Viewport.TerrainStrokeFinished += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _session.CommitEdit();
            _session.Log("Sculpted the terrain.");
        });
        Viewport.TerrainClicked += point => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Viewport.PropClickMode) PlacePendingProp(point);
            else AddRoadPoint(point);
        });
        _phaseUiReady = true;
        RefreshPhasePanels();
    }

    private void RefreshPhasePanels()
    {
        if (!_phaseUiReady) return;
        Viewport.TerrainSculptMode = (WorkspaceTabs.SelectedIndex == 7 || _mapStudio) && _session.Project.ShowTerrain;
        BuildJBeamPanel();
        BuildCrashPanel();
        BuildExportPanel();
        BuildEnginePanel();
        BuildAircraftPanel();
        BuildMapPanel();
    }

    private bool TryRunPhaseCommand(string text)
    {
        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return false;
        var head = tokens[0].ToLowerInvariant();
        if (head == "help" || head == "?")
        {
            _session.Log("> " + text);
            _session.Log(CommandHelp());
            CommandBox.Text = "";
            return true;
        }
        if (head == "generate" && tokens.Length >= 2 && tokens[1].Equals("jbeam", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            GenerateJBeam(null);
            CommandBox.Text = "";
            return true;
        }
        if (head == "validate" && tokens.Length >= 2 && tokens[1].Equals("jbeam", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            ValidateJBeam();
            CommandBox.Text = "";
            return true;
        }
        if (head == "export" && tokens.Length >= 2 && tokens[1].Equals("mod", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            _ = ExportModAsync(install: false, launch: false);
            CommandBox.Text = "";
            return true;
        }
        if (head == "toggle" && tokens.Length >= 2 && tokens[1].Equals("jbeam", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            _session.Project.ShowJBeam = !_session.Project.ShowJBeam;
            _session.Log(_session.Project.ShowJBeam ? "JBeam overlay on." : "JBeam overlay off.");
            Viewport.RequestRedraw();
            CommandBox.Text = "";
            return true;
        }
        if (head == "create" && tokens.Length >= 2 && tokens[1].Equals("terrain", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            EnsureTerrain();
            CommandBox.Text = "";
            return true;
        }
        if (head == "set" && tokens.Length >= 3 && tokens[1].Equals("engine", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            _session.Edit("Set engine", () =>
            {
                _session.Project.Mechanical.EngineLayout = tokens[2];
                if (tokens.Length >= 4 && double.TryParse(tokens[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var hp))
                    _session.Project.Mechanical.TargetHorsepower = hp;
                _session.Project.Specs.EngineLayout = tokens[2];
                _session.Project.Specs.Horsepower = _session.Project.Mechanical.TargetHorsepower;
            });
            _session.Log($"Engine set to {_session.Project.Mechanical.EngineLayout}, {_session.Project.Mechanical.TargetHorsepower:0} hp.");
            CommandBox.Text = "";
            return true;
        }
        if (head == "set" && tokens.Length >= 3 && tokens[1].Equals("material", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            var name = string.Join(" ", tokens.Skip(2));
            if (!MaterialPhysics.TryParseMaterial(name, out var material) && !CategoryNames.TryParseMaterial(name, out _))
            {
                _session.Log("Unknown material. Try mild steel, aluminum, carbon fiber, or plastic.");
                return true;
            }
            _session.Edit("Set material", () =>
            {
                _session.Project.Realism.ChassisMaterial = material.ToString();
                _session.Project.Specs.ChassisMaterial = material.ToString();
                if (_session.Selected != null && CategoryNames.TryParseMaterial(name, out var structural))
                    _session.Selected.Material = structural;
            });
            _session.Log("Chassis material set to " + material + ".");
            CommandBox.Text = "";
            return true;
        }
        if (head == "set" && tokens.Length >= 3 && tokens[1].Equals("safety", StringComparison.OrdinalIgnoreCase))
        {
            _session.Log("> " + text);
            if (!MaterialPhysics.TryParseEra(tokens[2], out var era))
            {
                _session.Log("Safety era must be classic, nineties, modern, or race.");
                return true;
            }
            _session.Edit("Set safety", () =>
            {
                _session.Project.SafetyEra = era.ToString();
                _session.Project.Realism.SafetyEra = era.ToString();
            });
            _session.Log("Safety era set to " + era + ".");
            CommandBox.Text = "";
            return true;
        }
        return false;
    }

    private static string CommandHelp() =>
        BMS.ScriptingAI.CommandParser.HelpText() +
        "\nPhase 4–6: generate jbeam, validate jbeam, export mod, set engine <layout> <hp>, set material <material>, set safety <classic|nineties|modern|race>, create terrain, toggle jbeam.";

    private void BuildJBeamPanel()
    {
        JBeamHost.Children.Clear();
        JBeamHost.Children.Add(Header("Automatic JBeam"));
        JBeamHost.Children.Add(Muted("Generation reads the current meshes, bounds, wheelbase, track, and classifications. Nothing here is a premade vehicle skeleton."));
        JBeamHost.Children.Add(Row(
            ActionButton("Generate JBeam", () => GenerateJBeam(null), accent: true),
            ActionButton("Validate JBeam", ValidateJBeam),
            ActionButton("Auto-Fix", AutoFixJBeam),
            ActionButton("Toggle Overlay", () =>
            {
                _session.Project.ShowJBeam = !_session.Project.ShowJBeam;
                Viewport.RequestRedraw();
            })));
        JBeamHost.Children.Add(ChipRow("generate jbeam", "validate jbeam", "toggle jbeam"));

        var section = new ComboBox
        {
            ItemsSource = new[] { "FrontCrumple", "EngineBay", "Firewall", "Floorpan", "Pillars", "Roof", "RearCrumple", "Suspension" },
            SelectedIndex = 0,
            Width = 180
        };
        JBeamHost.Children.Add(Row(section, ActionButton("Regenerate Section", () => GenerateJBeam(section.SelectedItem as string))));

        var vehicle = _session.Project.JBeam;
        if (vehicle == null)
        {
            JBeamHost.Children.Add(Muted("No JBeam yet. Generate it after the body exists."));
            return;
        }

        JBeamHost.Children.Add(Muted($"{vehicle.Nodes.Count} nodes, {vehicle.Beams.Count} beams, {vehicle.Triangles.Count} triangles. CoG {vehicle.CogX:0.000}, {vehicle.CogY:0.000}, {vehicle.CogZ:0.000} m."));
        foreach (var note in vehicle.Diagnostics)
            JBeamHost.Children.Add(Muted(note.Level + ": " + note.Message));

        var node = vehicle.FindNode(_session.Project.SelectedJBeamNode);
        if (node != null)
        {
            JBeamHost.Children.Add(Header("Node " + node.Id));
            JBeamHost.Children.Add(NumberApply("X", node.X, v => EditNode(node, n => n.X = v)));
            JBeamHost.Children.Add(NumberApply("Y", node.Y, v => EditNode(node, n => n.Y = v)));
            JBeamHost.Children.Add(NumberApply("Z", node.Z, v => EditNode(node, n => n.Z = v)));
            JBeamHost.Children.Add(NumberApply("Weight kg", node.NodeWeight, v => EditNode(node, n => n.NodeWeight = v)));
        }

        var beam = FindSelectedBeam();
        if (beam != null)
        {
            JBeamHost.Children.Add(Header("Beam " + beam.IdA + " – " + beam.IdB));
            JBeamHost.Children.Add(NumberApply("Spring", beam.BeamSpring, v => EditBeam(beam, b => b.BeamSpring = v)));
            JBeamHost.Children.Add(NumberApply("Damp", beam.BeamDamp, v => EditBeam(beam, b => b.BeamDamp = v)));
            JBeamHost.Children.Add(NumberApply("Deform", beam.BeamDeform, v => EditBeam(beam, b => b.BeamDeform = v)));
            JBeamHost.Children.Add(NumberApply("Strength", beam.BeamStrength, v => EditBeam(beam, b => b.BeamStrength = v)));
        }

        if (ModeBox.SelectedIndex >= 2)
        {
            JBeamHost.Children.Add(Header("Expert raw JBeam"));
            var raw = new TextBox { Text = vehicle.BodyJBeam, AcceptsReturn = true, Height = 180, TextWrapping = Avalonia.Media.TextWrapping.NoWrap };
            JBeamHost.Children.Add(raw);
            JBeamHost.Children.Add(ActionButton("Apply Body JBeam Text", () =>
            {
                _session.Edit("Edit JBeam text", () =>
                {
                    vehicle.BodyJBeam = raw.Text ?? "";
                    vehicle.ExpertTextEdited = true;
                });
                _session.Log("Stored the edited body JBeam text. Export writes this text.");
            }));
        }
    }

    private void BuildCrashPanel()
    {
        CrashHost.Children.Clear();
        CrashHost.Children.Add(Header("Crash Test & Tuning Lab"));
        CrashHost.Children.Add(Muted("These cards run a static structural check on the generated JBeam. They do not fake a crash. Export the mod and run the impact in BeamNG.drive."));
        CrashHost.Children.Add(Row(
            ActionButton("Frontal Wall", () => RunCrashCard("frontal")),
            ActionButton("Side Impact", () => RunCrashCard("side")),
            ActionButton("Rear Impact", () => RunCrashCard("rear")),
            ActionButton("Rollover", () => RunCrashCard("rollover")),
            ActionButton("Suspension / Handling", () => RunCrashCard("handling"))));
        CrashHost.Children.Add(ActionButton("Run Static Structural Analyzer", () => RunCrashCard("all"), accent: true));
        CrashHost.Children.Add(ActionButton("Export & Launch BeamNG.drive", () => _ = ExportModAsync(install: true, launch: true), accent: true));
        CrashHost.Children.Add(ChipRow("generate jbeam", "validate jbeam", "export mod"));
        foreach (var line in _crashReport)
            CrashHost.Children.Add(Muted(line));
    }

    private void BuildExportPanel()
    {
        ExportHost.Children.Clear();
        ExportHost.Children.Add(Header("BeamNG Mod Exporter"));
        ExportHost.Children.Add(Muted("Writes Collada 1.4.1, JBeam parts, materials, and a .zip. Install copies that zip into the BeamNG mods folder."));
        ExportHost.Children.Add(Row(
            ActionButton("Crash & Material Realism Wizard", () => _ = OpenRealismAsync()),
            ActionButton("Export Mod Zip", () => _ = ExportModAsync(false, false), accent: true),
            ActionButton("Install Directly to BeamNG Mods Folder", () => _ = ExportModAsync(true, false)),
            ActionButton("Browse Mods Folder", () => _ = BrowseModsAsync()),
            ActionButton("Browse BeamNG.drive.exe", () => _ = BrowseExeAsync())));
        var mods = BeamNGLocator.FindModsFolder(_session.Project.BeamNGModsFolder);
        var exe = BeamNGLocator.FindExecutable(_session.Project.BeamNGExecutable);
        ExportHost.Children.Add(Muted(mods == null ? "BeamNG mods folder was not found. Browse to it before installing." : "Mods folder: " + mods));
        ExportHost.Children.Add(Muted(exe == null ? "BeamNG.drive.exe was not found. Browse to it before launching." : "Executable: " + exe));
        ExportHost.Children.Add(ChipRow("export mod", "validate jbeam"));
    }

    private void BuildEnginePanel()
    {
        EngineHost.Children.Clear();
        var setup = _session.Project.Mechanical;
        EngineHost.Children.Add(Header("Engine & Mechanical Studio"));
        EngineHost.Children.Add(Muted("Curves are calculated from displacement, boost, redline, and target horsepower. Applying writes real powertrain and suspension values into the next JBeam generation."));
        EngineHost.Children.Add(Choice("Layout", new[] { "Inline", "V", "Flat", "Rotary", "Electric" }, setup.EngineLayout, v => setup.EngineLayout = v));
        EngineHost.Children.Add(NumberApply("Cylinders", setup.Cylinders, v => setup.Cylinders = Math.Max(1, (int)v)));
        EngineHost.Children.Add(NumberApply("Displacement L", setup.DisplacementL, v => setup.DisplacementL = v));
        EngineHost.Children.Add(NumberApply("Bore mm", setup.BoreMm, v => setup.BoreMm = v));
        EngineHost.Children.Add(NumberApply("Stroke mm", setup.StrokeMm, v => setup.StrokeMm = v));
        EngineHost.Children.Add(NumberApply("Compression", setup.Compression, v => setup.Compression = v));
        EngineHost.Children.Add(Choice("Aspiration", new[] { "NA", "Turbo", "Supercharger" }, setup.Aspiration, v => setup.Aspiration = v));
        EngineHost.Children.Add(NumberApply("Boost PSI", setup.BoostPsi, v => setup.BoostPsi = v));
        EngineHost.Children.Add(NumberApply("Redline RPM", setup.RedlineRpm, v => setup.RedlineRpm = v));
        EngineHost.Children.Add(NumberApply("Target hp", setup.TargetHorsepower, v => setup.TargetHorsepower = v));
        var graph = new CurveGraph { Setup = setup, Height = 180 };
        EngineHost.Children.Add(graph);
        EngineHost.Children.Add(Muted($"Calculated peak {MechanicalCurves.PeakHorsepower(setup):0} hp."));
        EngineHost.Children.Add(Choice("Transmission", new[] { "Manual", "Automatic", "DCT", "CVT" }, setup.TransmissionKind, v => setup.TransmissionKind = v));
        EngineHost.Children.Add(NumberApply("Gear count", setup.GearCount, v => setup.GearCount = Math.Clamp((int)v, 1, 10)));
        EngineHost.Children.Add(NumberApply("Final drive", setup.FinalDrive, v => setup.FinalDrive = v));
        EngineHost.Children.Add(NumberApply("Shift time", setup.ShiftTime, v => setup.ShiftTime = v));
        EngineHost.Children.Add(Choice("Suspension", new[] { "DoubleWishbone", "MacPherson", "SolidAxle" }, setup.SuspensionKind, v => setup.SuspensionKind = v));
        EngineHost.Children.Add(NumberApply("Spring rate", setup.SpringRate, v => setup.SpringRate = v));
        EngineHost.Children.Add(NumberApply("Damping", setup.Damping, v => setup.Damping = v));
        EngineHost.Children.Add(NumberApply("Ride height", setup.RideHeight, v => setup.RideHeight = v));
        EngineHost.Children.Add(NumberApply("Travel", setup.Travel, v => setup.Travel = v));
        EngineHost.Children.Add(Row(
            ActionButton("Write Into Active Vehicle", () =>
            {
                _session.Project.Specs.Horsepower = setup.TargetHorsepower;
                _session.Project.Specs.EngineLayout = setup.EngineLayout;
                _session.Project.Specs.Transmission = setup.TransmissionKind;
                GenerateJBeam(null);
            }, accent: true),
            ActionButton("Export Mechanical Mod Zip", () => _ = ExportMechanicalAsync())));
        EngineHost.Children.Add(ChipRow("set engine inline 200", "generate jbeam"));
    }

    private void BuildAircraftPanel()
    {
        AircraftHost.Children.Clear();
        AircraftHost.Children.Add(Header("Aircraft & Specialized Creator"));
        AircraftHost.Children.Add(Muted("Classify the selected mesh, then generate JBeam. Wings and control surfaces write aerodynamic triangles. Props, rotors, and jets write thrusters. Hitches and arms write couplers."));
        foreach (var category in new[]
                 {
                     ComponentCategory.Wing, ComponentCategory.ControlSurface, ComponentCategory.Propeller, ComponentCategory.Rotor,
                     ComponentCategory.JetThruster, ComponentCategory.LandingGear, ComponentCategory.Cockpit, ComponentCategory.TrailerHitch, ComponentCategory.HeavyArm
                 })
        {
            var captured = category;
            AircraftHost.Children.Add(ActionButton("Classify as " + CategoryNames.Display(captured), () => ClassifySelected(captured)));
        }
        AircraftHost.Children.Add(ActionButton("Generate Specialized JBeam", () => GenerateJBeam(null), accent: true));
        AircraftHost.Children.Add(ChipRow("generate jbeam", "classify wing"));
    }

    private void BuildMapPanel()
    {
        BuildMapCreator();
    }

    private void GenerateJBeam(string? section)
    {
        try
        {
            if (_session.Project.Objects.Count == 0)
            {
                _session.Log("Add or import a mesh before generating JBeam.");
                return;
            }
            _session.BeginEdit(section == null ? "Generate JBeam" : "Regenerate " + section);
            var request = StudioExport.BuildRequest(_session.Project, section);
            var vehicle = section == null ? JBeamGenerator.Generate(request) : JBeamGenerator.RegenerateSection(request, section);
            _session.Project.JBeam = vehicle;
            // Keep the node-beam overlay off unless the user turns it on. Showing it after every
            // blueprint build covered the car in a colored line cage.
            _session.CommitEdit();
            var errors = vehicle.Diagnostics.Count(d => d.Level == DiagnosticLevel.Error);
            _session.Log($"Generated JBeam for {vehicle.ModId}: {vehicle.Nodes.Count} nodes, {vehicle.Beams.Count} beams, {errors} error(s).");
            Viewport.RequestRedraw();
            RefreshPhasePanels();
        }
        catch (Exception ex)
        {
            _session.CancelEdit();
            _session.Log(ex.Message);
        }
    }

    private void ValidateJBeam()
    {
        if (_session.Project.JBeam == null)
        {
            _session.Log("Generate JBeam before validating.");
            return;
        }
        _session.Project.JBeam.Diagnostics = JBeamValidator.Validate(_session.Project.JBeam);
        foreach (var note in _session.Project.JBeam.Diagnostics)
            _session.Log(note.Level + ": " + note.Message);
        RefreshPhasePanels();
    }

    private void AutoFixJBeam()
    {
        if (_session.Project.JBeam == null)
        {
            _session.Log("Generate JBeam before auto-fix.");
            return;
        }
        _session.Edit("Auto-fix JBeam", () =>
        {
            var fixes = JBeamValidator.AutoFix(_session.Project.JBeam);
            var request = StudioExport.BuildRequest(_session.Project);
            JBeamWriter.WriteAll(_session.Project.JBeam, request);
            _session.Log($"Applied {fixes} safe JBeam fix(es).");
        });
        RefreshPhasePanels();
    }

    private void RunCrashCard(string focus)
    {
        _crashFocus = focus;
        _crashReport.Clear();
        if (_session.Project.JBeam == null)
        {
            _crashReport.Add("Generate JBeam before running the lab.");
            RefreshPhasePanels();
            return;
        }
        _crashReport.Add(focus switch
        {
            "frontal" => "Frontal wall card: check front crumple softness against the cabin, then crash the exported car into a wall in BeamNG.drive.",
            "side" => "Side impact card: check pillar and floor bracing, then run a side impact in BeamNG.drive.",
            "rear" => "Rear impact card: check the rear crumple zone, then run a rear impact in BeamNG.drive.",
            "rollover" => "Rollover card: check roof and pillar strength, then roll the car in BeamNG.drive.",
            "handling" => "Handling card: check suspension spring and weight balance, then drive the car in BeamNG.drive.",
            _ => "Static structural analyzer. No impact is simulated here."
        });
        foreach (var finding in StructuralAnalyzer.Analyze(_session.Project.JBeam, focus))
            _crashReport.Add($"{finding.Severity}: {finding.Title}. {finding.Detail} {finding.Suggestion}");
        foreach (var line in _crashReport) _session.Log(line);
        RefreshPhasePanels();
    }

    private async Task OpenRealismAsync()
    {
        var wizard = new RealismWizardWindow(_session.Project.Realism);
        await wizard.ShowDialog(this);
        if (!wizard.Accepted) return;
        _session.Edit("Realism", () =>
        {
            _session.Project.SafetyEra = _session.Project.Realism.SafetyEra;
            _session.Project.Specs.CurbWeightKg = _session.Project.Realism.CurbWeightKg;
            _session.Project.Specs.ChassisMaterial = _session.Project.Realism.ChassisMaterial;
        });
        _session.Log("Realism values stored. Generate JBeam to apply them.");
        RefreshPhasePanels();
    }

    private async Task ExportModAsync(bool install, bool launch, bool skipWizard = false)
    {
        if (_session.Project.Objects.Count == 0)
        {
            _session.Log("Add a mesh before exporting a mod.");
            return;
        }
        if (!skipWizard)
        {
            var wizard = new RealismWizardWindow(_session.Project.Realism);
            await wizard.ShowDialog(this);
            if (!wizard.Accepted) return;
        }

        await RefreshArtistDaeAsync();
        GenerateJBeam(null);
        var vehicle = _session.Project.JBeam;
        if (vehicle == null) return;
        vehicle.Diagnostics = JBeamValidator.Validate(vehicle);
        if (vehicle.Diagnostics.Any(d => d.Level == DiagnosticLevel.Error))
        {
            var fix = await Dialogs.Confirm(this, "JBeam errors", "Validation found errors. Apply the safe auto-fix and continue?");
            if (!fix) return;
            AutoFixJBeam();
            vehicle = _session.Project.JBeam;
            if (vehicle == null) return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export BeamNG mod",
            SuggestedFileName = vehicle.ModId + ".zip",
            FileTypeChoices = new[] { new FilePickerFileType("BeamNG mod zip") { Patterns = new[] { "*.zip" } } }
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;

        var dae = DaeExporter.Export(StudioExport.BuildDaeMeshes(_session.Project), vehicle.ModId);
        var artistDae = _session.Project.ArtistDaePath;
        if (!string.IsNullOrWhiteSpace(artistDae) && File.Exists(artistDae))
            dae = File.ReadAllText(artistDae);
        var materials = StudioExport.MaterialsJson(_session.Project, vehicle);
        var artistMaterials = _session.Project.ArtistMaterialsPath;
        if (!string.IsNullOrWhiteSpace(artistMaterials) && File.Exists(artistMaterials))
        {
            var packed = File.ReadAllText(artistMaterials);
            if (packed.Contains("\"mapTo\"", StringComparison.Ordinal))
                materials = packed;
        }
        ModPackager.WriteVehicleZip(new ModPackageRequest
        {
            Vehicle = vehicle,
            DaeXml = dae,
            MaterialsJson = materials,
            OutputZipPath = path
        });
        _session.Log("Wrote " + path);

        if (install || launch)
        {
            var mods = BeamNGLocator.FindModsFolder(_session.Project.BeamNGModsFolder);
            if (mods == null)
            {
                await BrowseModsAsync();
                mods = BeamNGLocator.FindModsFolder(_session.Project.BeamNGModsFolder);
            }
            if (mods == null)
            {
                _session.Log("No BeamNG mods folder is available, so the zip was saved but not installed.");
            }
            else
            {
                var installed = ModPackager.InstallZip(path, mods);
                _session.Log("Installed " + installed);
            }
        }

        if (launch)
        {
            var exe = BeamNGLocator.FindExecutable(_session.Project.BeamNGExecutable);
            if (exe == null)
            {
                await BrowseExeAsync();
                exe = BeamNGLocator.FindExecutable(_session.Project.BeamNGExecutable);
            }
            if (exe == null)
            {
                _session.Log("BeamNG.drive.exe was not found. The mod zip is ready; launch the game yourself.");
                return;
            }
            Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
            _session.Log("Launched " + exe);
        }
    }

    private async Task ExportMechanicalAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export mechanical mod",
            SuggestedFileName = "bms_powertrain.zip",
            FileTypeChoices = new[] { new FilePickerFileType("BeamNG mod zip") { Patterns = new[] { "*.zip" } } }
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        var id = JBeamGenerator.Sanitize(_session.Project.Name) + "_mech";
        var jbeam = JBeamWriter.WriteMechanicalStandalone(_session.Project.Mechanical, id, _session.Project.Specs.Drivetrain);
        ModPackager.WriteMechanicalZip(id, jbeam, path);
        _session.Log("Wrote mechanical mod " + path);
    }

    private async Task ExportMapAsync(bool install = false)
    {
        EnsureTerrain();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export BeamNG map",
            SuggestedFileName = MapExporter.Sanitize(_session.Project.Map.MapId) + ".zip",
            FileTypeChoices = new[] { new FilePickerFileType("BeamNG map zip") { Patterns = new[] { "*.zip" } } }
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        MapExporter.ExportZip(_session.Project.Map, path);
        _session.Log("Wrote map " + path);
        if (!install) return;
        var mods = BeamNGLocator.FindModsFolder(_session.Project.BeamNGModsFolder);
        if (mods == null)
        {
            await BrowseModsAsync();
            mods = BeamNGLocator.FindModsFolder(_session.Project.BeamNGModsFolder);
        }
        if (mods == null)
        {
            _session.Log("No BeamNG mods folder is available, so the map zip was saved but not installed.");
            return;
        }
        var installed = ModPackager.InstallZip(path, mods);
        _session.Log("Installed map " + installed);
    }

    private async Task BrowseModsAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "BeamNG mods folder", AllowMultiple = false });
        var path = folders.Count == 0 ? null : folders[0].TryGetLocalPath();
        if (path == null) return;
        _session.Project.BeamNGModsFolder = path;
        _session.Log("Mods folder set to " + path);
        RefreshPhasePanels();
    }

    private async Task BrowseExeAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "BeamNG.drive.exe",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("BeamNG.drive") { Patterns = new[] { "*.exe" } } }
        });
        var path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path == null) return;
        _session.Project.BeamNGExecutable = path;
        _session.Log("BeamNG executable set to " + path);
        RefreshPhasePanels();
    }

    private void EnsureTerrain()
    {
        _session.Project.Map.EnsureGrid();
        _session.Project.ShowTerrain = true;
        Viewport.TerrainSculptMode = true;
        Viewport.RequestRedraw();
        _session.Log("Terrain is live. Use Raise, Lower, Smooth, or Flatten, then left-drag on the heightfield.");
        RefreshPhasePanels();
    }

    private void SetTerrainBrush(TerrainBrush brush)
    {
        EnsureTerrain();
        Viewport.TerrainBrush = brush;
        Viewport.RoadClickMode = false;
        _session.Log("Terrain brush: " + brush);
    }

    private MapRoad? _activeRoad;

    private void AddRoadPoint(System.Numerics.Vector3 point)
    {
        _activeRoad ??= new MapRoad { Name = "Road " + (_session.Project.Map.Roads.Count + 1), Width = _roadWidth };
        _activeRoad.Points.Add(point);
        if (!_session.Project.Map.Roads.Contains(_activeRoad))
            _session.Project.Map.Roads.Add(_activeRoad);
        _session.Log($"Road point {_activeRoad.Points.Count} at {point.X:0.00}, {point.Y:0.00}.");
        Viewport.RequestRedraw();
    }

    private void FinishRoad()
    {
        if (_activeRoad == null || _activeRoad.Points.Count < 2)
        {
            _session.Log("Click at least two terrain points before finishing a road.");
            return;
        }
        _session.Log("Finished " + _activeRoad.Name + ".");
        _activeRoad = null;
        Viewport.RoadClickMode = false;
        Viewport.RequestRedraw();
        if (_mapStudio) BuildMapCreator();
    }

    private async Task PlacePropAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Place structure",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("3D model") { Patterns = new[] { "*.obj", "*.glb", "*.gltf" } } }
        });
        var path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path == null) return;
        EnsureTerrain();
        var options = ImportOptions.ForExtension(path);
        var imported = Path.GetExtension(path).Equals(".obj", StringComparison.OrdinalIgnoreCase)
            ? ObjIO.Import(path, options)
            : GltfImport.Import(path, options);
        var mesh = imported.Objects.FirstOrDefault()?.Mesh;
        if (mesh == null || mesh.Faces.Count == 0)
        {
            _session.Log("That file did not contain a mesh.");
            return;
        }
        _pendingPropKind = "";
        Viewport.PropClickMode = true;
        Viewport.RoadClickMode = false;
        _importedPropMesh = mesh;
        _importedPropName = Path.GetFileNameWithoutExtension(path);
        _importedPropPath = path;
        _session.Log("Click the terrain to place " + Path.GetFileName(path) + ".");
        RefreshPhasePanels();
    }

    private BMS.Geometry.EditableMesh? _importedPropMesh;
    private string _importedPropName = "";
    private string _importedPropPath = "";

    private void ClassifySelected(ComponentCategory category)
    {
        var selected = _session.Selected;
        if (selected == null)
        {
            _session.Log("Select a mesh first.");
            return;
        }
        _session.Edit("Classify", () =>
        {
            selected.Category = category;
            selected.CategoryManuallySet = true;
            selected.Properties = ComponentPropertyFactory.Replace(category, selected.Properties);
            selected.ClassificationReason = "Classified in the Aircraft & Specialized workspace.";
        });
        _session.Log(selected.Name + " classified as " + CategoryNames.Display(category) + ".");
    }

    private void EditNode(JBeamNode node, Action<JBeamNode> edit)
    {
        _session.Edit("Edit JBeam node", () =>
        {
            edit(node);
            node.CustomEdited = true;
            if (_session.Project.JBeam != null)
            {
                var request = StudioExport.BuildRequest(_session.Project);
                JBeamWriter.WriteAll(_session.Project.JBeam, request);
                _session.Project.JBeam.Diagnostics = JBeamValidator.Validate(_session.Project.JBeam);
            }
        });
        Viewport.RequestRedraw();
    }

    private void EditBeam(JBeamBeam beam, Action<JBeamBeam> edit)
    {
        _session.Edit("Edit JBeam beam", () =>
        {
            edit(beam);
            beam.CustomEdited = true;
            if (_session.Project.JBeam != null)
            {
                var request = StudioExport.BuildRequest(_session.Project);
                JBeamWriter.WriteAll(_session.Project.JBeam, request);
            }
        });
        Viewport.RequestRedraw();
    }

    private JBeamBeam? FindSelectedBeam()
    {
        var vehicle = _session.Project.JBeam;
        var key = _session.Project.SelectedJBeamBeam;
        if (vehicle == null || string.IsNullOrWhiteSpace(key) || !key.Contains('|')) return null;
        var parts = key.Split('|');
        return vehicle.Beams.FirstOrDefault(b => b.IdA == parts[0] && b.IdB == parts[1] || b.IdA == parts[1] && b.IdB == parts[0]);
    }

    private static TextBlock Header(string text) => new() { Text = text, Classes = { "header" } };
    private static TextBlock Muted(string text) => new() { Text = text, Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    private static StackPanel Row(params Control[] controls)
    {
        var row = new WrapPanel();
        foreach (var control in controls) row.Children.Add(control);
        var host = new StackPanel();
        host.Children.Add(row);
        return host;
    }

    private Button ActionButton(string text, Action action, bool accent = false)
    {
        var button = new Button { Content = text };
        if (accent) button.Classes.Add("accent");
        button.Click += (_, _) => action();
        return button;
    }

    private WrapPanel ChipRow(params string[] commands)
    {
        var row = new WrapPanel();
        foreach (var command in commands)
        {
            var captured = command;
            var button = new Button { Content = captured };
            button.Click += (_, _) => RunCommand(captured);
            row.Children.Add(button);
        }
        return row;
    }

    private Control NumberApply(string label, double value, Action<double> apply)
    {
        var box = new TextBox { Text = value.ToString("0.###", CultureInfo.InvariantCulture), Width = 120 };
        var button = new Button { Content = "Apply " + label };
        button.Click += (_, _) =>
        {
            if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                _session.Log(label + " must be a number.");
                return;
            }
            apply(parsed);
            RefreshPhasePanels();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(box);
        row.Children.Add(button);
        return row;
    }

    private Control Choice(string label, string[] items, string selected, Action<string> apply)
    {
        var combo = new ComboBox { ItemsSource = items, SelectedItem = items.Contains(selected) ? selected : items[0], Width = 180 };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string value) apply(value);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(combo);
        return row;
    }
}
