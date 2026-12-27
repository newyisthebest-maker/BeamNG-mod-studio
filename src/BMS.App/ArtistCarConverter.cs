// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO.Compression;
using System.Numerics;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;

namespace BMS.App;

public sealed class ArtistConvertResult
{
    public ImportedModel Model { get; set; } = new();
    public CarRigMeta Rig { get; set; } = new();
    public string OutputFolder { get; set; } = "";
    public string BlendPath { get; set; } = "";
    public string DaePath { get; set; } = "";
    public string MaterialsPath { get; set; } = "";
}

/// <summary>
/// Turns an artist car into a BeamNG-ready project. Headless Blender does the conversion
/// when it is available. The mesh itself is never voxelized.
/// </summary>
public static class ArtistCarConverter
{
    public static async Task<ArtistConvertResult> ConvertAsync(string sourcePath, IProgress<BlenderProgress>? progress, CancellationToken token)
    {
        var input = PrepareInput(sourcePath);
        var output = Path.Combine(BlenderEngineService.ToolsRoot(), "jobs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);

        string? blender = null;
        try
        {
            blender = await BlenderEngineService.EnsureBlenderAsync(progress, token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            progress?.Report(new BlenderProgress { Percent = 20, Line = "Blender is not available, keeping the artist mesh in the studio. " + ex.Message });
        }

        if (blender != null)
        {
            progress?.Report(new BlenderProgress { Percent = 35, Line = "Converting the artist car in headless Blender..." });
            var script = BlenderEngineService.ExtractScript("bng_convert_artist_car.py");
            await BlenderEngineService.RunScriptAsync(blender, script, ["--input", input, "--out", output], progress, token);
            var metaPath = Path.Combine(output, "car_rig_meta.json");
            var rig = CarRigMeta.Load(metaPath);
            var glb = Path.Combine(output, "car_viewport.glb");
            var model = ModelLoader.Load(glb, ViewportOptions());
            progress?.Report(new BlenderProgress { Percent = 100, Line = "Artist car converted." });
            return new ArtistConvertResult
            {
                Model = model,
                Rig = rig,
                OutputFolder = output,
                BlendPath = Path.Combine(output, "car_project.blend"),
                DaePath = Path.Combine(output, "car_beamng.dae"),
                MaterialsPath = Path.Combine(output, "main.materials.json")
            };
        }

        return ConvertInStudio(input, output, progress);
    }

    public static void ApplyToProject(BmsProject project, ArtistConvertResult result)
    {
        project.Objects.Clear();
        project.WheelHubs.Clear();
        var added = SceneGraph.AddImported(project, result.Model);
        foreach (var obj in added)
        {
            Classify(obj);
            obj.CategoryManuallySet = true;
            obj.ClassificationReason = "Grouped by the artist-car converter.";
        }
        if (added.All(o => o.Category != ComponentCategory.Seat && o.Category != ComponentCategory.Dashboard)
            && result.Rig.Parts.Interior.Count == 0)
            AddCabin(project, result.Rig);

        foreach (var wheel in result.Rig.Wheels)
        {
            project.WheelHubs.Add(new WheelHubMark
            {
                Corner = wheel.Corner,
                X = wheel.X,
                Y = wheel.Y,
                Z = wheel.Z > 0.05f ? wheel.Z : result.Rig.WheelRadius
            });
        }
        project.Specs.WheelbaseMm = result.Rig.Wheelbase * 1000.0;
        project.Specs.TrackWidthMm = Math.Max(result.Rig.FrontTrack, result.Rig.RearTrack) * 1000.0;
        project.Specs.LengthMm = result.Rig.Length * 1000.0;
        project.Specs.WidthMm = result.Rig.Width * 1000.0;
        project.Specs.HeightMm = result.Rig.Height * 1000.0;
        project.Specs.CarModelName = "bms_artist_car";
        project.ArtistBlendPath = result.BlendPath;
        project.ArtistDaePath = result.DaePath;
        project.ArtistMaterialsPath = result.MaterialsPath;
        project.ArtistRigPath = Path.Combine(result.OutputFolder, "car_rig_meta.json");
        project.Name = "Artist Car";
        project.ShowBlueprint = false;
        if (added.Count > 0) project.SelectOnly(added[0].Id);
    }

    public static ImportOptions ViewportOptions() => new()
    {
        // Blender already wrote BeamNG axes into a Y-up GLB. FlipX stays off so +X remains left.
        UpAxis = UpAxisPreference.YUp,
        Scale = ScalePreference.Meters,
        FlipX = false,
        GroundOnZ0 = true,
        AlignLengthToY = true,
        AimNarrowEndToNegativeY = true,
        AlignToBeamNG = true
    };

    private static ArtistConvertResult ConvertInStudio(string input, string output, IProgress<BlenderProgress>? progress)
    {
        progress?.Report(new BlenderProgress { Percent = 45, Line = "Reading the artist mesh without remeshing..." });
        var model = ModelLoader.Load(input, ImportOptions.ForExtension(input));
        var rig = Measure(model);
        var metaPath = Path.Combine(output, "car_rig_meta.json");
        File.WriteAllText(metaPath, rig.ToJson());
        progress?.Report(new BlenderProgress { Percent = 100, Line = "Artist mesh loaded. Blender export will run on Windows." });
        return new ArtistConvertResult
        {
            Model = model,
            Rig = rig,
            OutputFolder = output,
            BlendPath = "",
            DaePath = "",
            MaterialsPath = ""
        };
    }

    public static CarRigMeta Measure(ImportedModel model)
    {
        var box = ModelLoader.MeasureBounds(model);
        var rig = new CarRigMeta
        {
            Length = box.Size.Y,
            Width = box.Size.X,
            Height = box.Size.Z,
            WheelRadius = 0.33f,
            WheelWidth = 0.22f
        };
        foreach (var obj in model.Objects)
        {
            var kind = Kind(obj.Name);
            switch (kind)
            {
                case "glass": rig.Parts.Glass.Add(obj.Name); break;
                case "interior": rig.Parts.Interior.Add(obj.Name); break;
                case "light": rig.Parts.Light.Add(obj.Name); break;
                case "wheel": rig.Parts.Wheel.Add(obj.Name); break;
                default: rig.Parts.Body.Add(obj.Name); break;
            }
            if (kind != "wheel") continue;
            obj.Mesh.RecalculateBounds();
            var c = obj.Mesh.Bounds.Center;
            var radius = MathF.Max(obj.Mesh.Bounds.Size.Z, obj.Mesh.Bounds.Size.Y) * 0.5f;
            rig.Wheels.Add(new CarRigWheel
            {
                Corner = Corner(c, box.Center),
                X = c.X,
                Y = c.Y,
                Z = c.Z,
                Radius = radius
            });
            rig.WheelRadius = radius;
            rig.WheelWidth = MathF.Max(0.12f, obj.Mesh.Bounds.Size.X);
        }
        var front = rig.Wheels.Where(w => w.Corner is "FL" or "FR").ToList();
        var rear = rig.Wheels.Where(w => w.Corner is "RL" or "RR").ToList();
        if (front.Count >= 1 && rear.Count >= 1)
            rig.Wheelbase = MathF.Abs(front.Average(w => w.Y) - rear.Average(w => w.Y));
        else
            rig.Wheelbase = rig.Length * 0.58f;
        if (front.Count >= 2) rig.FrontTrack = MathF.Abs(front[0].X - front[1].X);
        else rig.FrontTrack = rig.Width * 0.82f;
        if (rear.Count >= 2) rig.RearTrack = MathF.Abs(rear[0].X - rear[1].X);
        else rig.RearTrack = rig.FrontTrack;
        return rig;
    }

    private static string PrepareInput(string sourcePath)
    {
        if (!sourcePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return sourcePath;
        var dir = Path.Combine(Path.GetTempPath(), "bms-artist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        ZipFile.ExtractToDirectory(sourcePath, dir);
        var hit = Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories)
            .FirstOrDefault(p => IsModel(p));
        return hit ?? throw new ImportException("The zip does not contain a .glb, .gltf, .fbx, .obj, .blend, or .dae car.");
    }

    private static bool IsModel(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".glb" or ".gltf" or ".fbx" or ".obj" or ".blend" or ".dae";
    }

    private static void Classify(SceneObject obj)
    {
        switch (Kind(obj.Name))
        {
            case "glass":
                obj.Category = ComponentCategory.Window;
                obj.Surface = "Glass";
                obj.BaseColor = "#080B12";
                obj.Metallic = 0.08f;
                obj.Opacity = 1f;
                obj.Roughness = 0.07f;
                obj.Clearcoat = 1f;
                obj.ClearcoatRoughness = 0.04f;
                obj.TwoSided = false;
                break;
            case "interior":
                obj.Category = ComponentCategory.Seat;
                obj.Surface = "Trim";
                obj.BaseColor = "#1A1C20";
                obj.Roughness = 0.7f;
                obj.Opacity = 1f;
                obj.TwoSided = false;
                break;
            case "light":
                obj.Category = obj.Name.Contains("tail", StringComparison.OrdinalIgnoreCase) ? ComponentCategory.Taillight : ComponentCategory.Headlight;
                obj.Surface = "Glass";
                obj.BaseColor = "#E7EEF2";
                obj.Opacity = 0.7f;
                break;
            case "caliper":
                obj.Category = ComponentCategory.Wheel;
                obj.Surface = "Trim";
                obj.BaseColor = "#C81D25";
                obj.Metallic = 0.3f;
                obj.Roughness = 0.28f;
                obj.Opacity = 1f;
                break;
            case "drill":
                obj.Category = ComponentCategory.Wheel;
                obj.Surface = "Trim";
                obj.BaseColor = "#0A0A0B";
                obj.Metallic = 0.2f;
                obj.Roughness = 0.55f;
                obj.Opacity = 1f;
                obj.TwoSided = false;
                break;
            case "rotor":
                obj.Category = ComponentCategory.Wheel;
                obj.Surface = "Chrome";
                obj.BaseColor = "#8A8C90";
                obj.Metallic = 0.85f;
                obj.Roughness = 0.32f;
                obj.Opacity = 1f;
                break;
            case "alloy":
                obj.Category = ComponentCategory.Wheel;
                obj.Surface = "Chrome";
                obj.BaseColor = "#9EA3AA";
                obj.Metallic = 0.90f;
                obj.Roughness = 0.22f;
                obj.Opacity = 1f;
                break;
            case "trim":
                obj.Category = ComponentCategory.BodyShell;
                obj.Surface = "Trim";
                obj.BaseColor = "#14161A";
                obj.Metallic = 0.12f;
                obj.Roughness = 0.42f;
                obj.Opacity = 1f;
                obj.TwoSided = false;
                break;
            case "underbody":
                obj.Category = ComponentCategory.BodyShell;
                obj.Surface = "Trim";
                obj.BaseColor = "#111216";
                obj.Metallic = 0f;
                obj.Roughness = 0.86f;
                obj.Opacity = 1f;
                obj.TwoSided = false;
                break;
            case "wheel":
                obj.Category = ComponentCategory.Wheel;
                obj.Surface = "Rubber";
                obj.BaseColor = "#141416";
                obj.Metallic = 0f;
                obj.Roughness = 0.90f;
                obj.Opacity = 1f;
                obj.TwoSided = false;
                break;
            default:
                obj.Category = ComponentCategory.BodyShell;
                obj.Surface = "Paint";
                obj.Metallic = 0.75f;
                obj.Roughness = 0.22f;
                obj.Clearcoat = 1f;
                obj.ClearcoatRoughness = 0.04f;
                obj.Opacity = 1f;
                obj.TwoSided = false;
                if (string.IsNullOrWhiteSpace(obj.BaseColor)) obj.BaseColor = "#1B3B6F";
                break;
        }
        obj.Properties = ComponentPropertyFactory.Create(obj.Category);
    }

    private static void AddCabin(BmsProject project, CarRigMeta rig)
    {
        var mesh = new EditableMesh();
        var hx = MathF.Max(0.4f, rig.Width * 0.28f);
        var hy = MathF.Max(0.5f, rig.Length * 0.16f);
        var hz = MathF.Max(0.18f, rig.Height * 0.12f);
        var z = MathF.Max(0.35f, rig.WheelRadius + 0.18f);
        AddBox(mesh, hx, hy, hz, 0f, 0.05f, z);
        mesh.RecalculateAll();
        project.Objects.Add(new SceneObject
        {
            Name = "Interior cabin",
            Mesh = mesh,
            Category = ComponentCategory.Seat,
            CategoryManuallySet = true,
            Surface = "Trim",
            BaseColor = "#1A1C20",
            Roughness = 0.7f,
            ClassificationReason = "Exterior-only artist car. A cabin shell sits behind the glass."
        });
    }

    private static void AddBox(EditableMesh mesh, float hx, float hy, float hz, float x, float y, float z)
    {
        var p = new Vector3[8];
        var n = 0;
        for (var iz = -1; iz <= 1; iz += 2)
        for (var iy = -1; iy <= 1; iy += 2)
        for (var ix = -1; ix <= 1; ix += 2)
            p[n++] = new Vector3(x + ix * hx, y + iy * hy, z + iz * hz);
        var start = mesh.Vertices.Count;
        foreach (var v in p) mesh.AddVertex(v);
        int[][] faces = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]];
        foreach (var f in faces) mesh.AddFace(f.Select(i => i + start).ToArray());
    }

    private static string Kind(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("caliper")) return "caliper";
        if (n.Contains("drill")) return "drill";
        if (n.Contains("rotor")) return "rotor";
        if (n.Contains("spoke") || n.Contains("rim") || n.Contains("hub") || n.Contains("lug") || n.Contains("alloy") || n.Contains("lip")) return "alloy";
        if (n.Contains("grille") || n.Contains("intake") || n.Contains("diffuser") || n.Contains("pillar")) return "trim";
        if (n.Contains("underbody") || n.Contains("pan")) return "underbody";
        if (n.Contains("tire") || n.Contains("tyre") || n.Contains("well") || n.Contains("wheel")) return "wheel";
        if (n.Contains("glass") || n.Contains("window") || n.Contains("windshield")) return "glass";
        if (n.Contains("interior") || n.Contains("seat") || n.Contains("dash") || n.Contains("steer")) return "interior";
        if (n.Contains("light") || n.Contains("lamp")) return "light";
        return "body";
    }

    private static string Corner(Vector3 c, Vector3 center)
    {
        var left = c.X >= center.X;
        var front = c.Y <= center.Y;
        if (front && left) return "FL";
        if (front && !left) return "FR";
        if (!front && left) return "RL";
        return "RR";
    }
}
