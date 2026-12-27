// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO.Compression;
using System.Numerics;
using BMS.App;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;

namespace BMS.Tests;

public class BlenderArtistCarTests
{
    [Fact]
    public void BlenderEngine_AcceptsLtsVersionsAndBuildsBackgroundArgs()
    {
        Assert.True(BlenderEngineService.IsSupportedVersion("4.2.0"));
        Assert.True(BlenderEngineService.IsSupportedVersion("4.5.18"));
        Assert.False(BlenderEngineService.IsSupportedVersion("4.1.1"));
        Assert.False(BlenderEngineService.IsSupportedVersion("3.6.0"));
        Assert.Equal("a30713554b8fe83e92114d7792a75cbc5204333b6edd886852c82195572a6c34", BlenderEngineService.PortableSha256);
        Assert.Contains("blender-4.5.18-windows-x64.zip", BlenderEngineService.PortableUrl);

        var args = BlenderEngineService.BackgroundArgs("convert.py", ["--input", "car.glb", "--out", "job"]);
        Assert.Equal("--background", args[0]);
        Assert.Contains("--factory-startup", args);
        Assert.Contains("--python-exit-code", args);
        Assert.Contains("1", args);
        Assert.Contains("--python", args);
        Assert.Contains("convert.py", args);
        Assert.Contains("--", args);
        Assert.Equal("job", args[^1]);
        Assert.Equal("--input", args[^4]);
    }

    [Fact]
    public void BlenderEngine_ExtractsArtistConvertAndShowroomScripts()
    {
        var convert = BlenderEngineService.ExtractScript("bng_convert_artist_car.py");
        var render = BlenderEngineService.ExtractScript("bng_render_showroom.py");
        var lattice = BlenderEngineService.ExtractScript("bng_lattice_export.py");
        var convertText = File.ReadAllText(convert);
        Assert.Contains("BMS_CONVERT_OK", convertText);
        Assert.Contains("no voxel remesh", convertText);
        Assert.Contains("car_rig_meta.json", convertText);
        Assert.Contains("car_beamng.dae", convertText);
        Assert.Contains("InteriorCabin", convertText);
        Assert.DoesNotContain("voxel_remesh", convertText);
        Assert.Contains("BMS_RENDER_OK", File.ReadAllText(render));
        Assert.Contains("BLENDER_EEVEE_NEXT", File.ReadAllText(render));
        Assert.Contains("LATTICE", File.ReadAllText(lattice));
        Assert.Contains("BMS_LATTICE_OK", File.ReadAllText(lattice));
    }

    [Fact]
    public void CarRigMeta_ParsesConverterJsonAndFillsWheelbase()
    {
        var meta = CarRigMeta.Parse("""
            {
              "length": 4.62,
              "width": 1.84,
              "height": 1.41,
              "wheelbase": 0.4,
              "frontTrack": 1.56,
              "rearTrack": 1.54,
              "wheelRadius": 0.33,
              "wheelWidth": 0.225,
              "wheels": [
                {"corner":"FL","x":0.78,"y":-1.35,"z":0.33,"radius":0.33},
                {"corner":"FR","x":-0.78,"y":-1.35,"z":0.33,"radius":0.33},
                {"corner":"RL","x":0.77,"y":1.35,"z":0.33,"radius":0.33},
                {"corner":"RR","x":-0.77,"y":1.35,"z":0.33,"radius":0.33}
              ],
              "parts": { "body": ["Body"], "glass": ["Windshield"], "interior": ["InteriorCabin"], "light": ["Headlight"], "wheel": ["WheelFL"] }
            }
            """);
        Assert.InRange(meta.Length, 4.61f, 4.63f);
        Assert.InRange(meta.Wheelbase, 4.62f * 0.58f - 0.01f, 4.62f * 0.58f + 0.01f);
        Assert.Equal(4, meta.Wheels.Count);
        Assert.Contains("Windshield", meta.Parts.Glass);
        Assert.Contains("InteriorCabin", meta.Parts.Interior);
        var roundTrip = CarRigMeta.Parse(meta.ToJson());
        Assert.Equal(meta.FrontTrack, roundTrip.FrontTrack);
    }

    [Fact]
    public void SmoothLattice_IdentityKeepsVerticesAndWidthStaysSmooth()
    {
        var mesh = Box(1.8f, 4.4f, 1.4f);
        var before = mesh.Vertices.Select(v => v.Position).ToArray();
        mesh.RecalculateBounds();
        SmoothLatticeMold.Apply(mesh, mesh.Bounds, new LatticeControls());
        for (var i = 0; i < before.Length; i++)
            Assert.True(Vector3.Distance(before[i], mesh.Vertices[i].Position) < 1e-4f);

        var wide = Box(1.8f, 4.4f, 1.4f);
        wide.RecalculateBounds();
        var rest = wide.Bounds;
        SmoothLatticeMold.Apply(wide, rest, new LatticeControls { Width = 1.15f, Length = 1.08f, Roof = 0.92f, Hood = 0.04f });
        wide.RecalculateBounds();
        Assert.True(wide.Bounds.Size.X > rest.Size.X * 1.08f);
        Assert.True(wide.Bounds.Size.Y > rest.Size.Y * 1.04f);
        Assert.True(wide.Bounds.Size.Z < rest.Size.Z);
        Assert.Equal(before.Length, wide.Vertices.Count);
        Assert.Equal(6, wide.Faces.Count);
    }

    [Fact]
    public void ArtistMeasure_ReadsNamedWheelsAndZipObjLoads()
    {
        var model = new ImportedModel();
        model.Objects.Add(NamedBox("Body", 1.8f, 4.5f, 1.2f, new Vector3(0f, 0f, 0.7f)));
        model.Objects.Add(NamedBox("WheelFL", 0.22f, 0.64f, 0.64f, new Vector3(0.78f, -1.32f, 0.32f)));
        model.Objects.Add(NamedBox("WheelFR", 0.22f, 0.64f, 0.64f, new Vector3(-0.78f, -1.32f, 0.32f)));
        model.Objects.Add(NamedBox("WheelRL", 0.22f, 0.64f, 0.64f, new Vector3(0.78f, 1.32f, 0.32f)));
        model.Objects.Add(NamedBox("WheelRR", 0.22f, 0.64f, 0.64f, new Vector3(-0.78f, 1.32f, 0.32f)));
        model.Objects.Add(NamedBox("Windshield", 1.4f, 0.08f, 0.5f, new Vector3(0f, -0.6f, 1.15f)));
        var rig = ArtistCarConverter.Measure(model);
        Assert.InRange(rig.Wheelbase, 2.5f, 2.8f);
        Assert.InRange(rig.FrontTrack, 1.4f, 1.7f);
        Assert.Equal(4, rig.Wheels.Count);
        Assert.Contains("Windshield", rig.Parts.Glass);
        Assert.Contains(rig.Wheels, w => w.Corner == "FL");

        var dir = Path.Combine(Path.GetTempPath(), "bms-artist-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var obj = Path.Combine(dir, "car.obj");
        File.WriteAllText(obj, """
            v -0.9 -2.2 0
            v 0.9 -2.2 0
            v 0.9 2.2 0
            v -0.9 2.2 0
            v -0.9 -2.2 1.3
            v 0.9 -2.2 1.3
            v 0.9 2.2 1.3
            v -0.9 2.2 1.3
            f 1 2 3 4
            f 5 8 7 6
            f 1 5 6 2
            f 2 6 7 3
            f 3 7 8 4
            f 4 8 5 1
            """);
        var zip = dir + ".zip";
        ZipFile.CreateFromDirectory(dir, zip);
        var loaded = ModelLoader.Load(zip, new ImportOptions { AlignToBeamNG = false, UpAxis = UpAxisPreference.ZUp });
        Assert.NotEmpty(loaded.Objects);
        Assert.True(loaded.Objects.Sum(o => o.Mesh.Faces.Count) >= 6);
    }

    [Fact]
    public void ArtistRig_FeedsJbeamWheelbaseAndWritesPlayableZip()
    {
        var project = new BmsProject { Name = "Artist Car" };
        var body = new SceneObject
        {
            Name = "Body",
            Mesh = Box(1.8f, 4.6f, 1.35f).Also(m => Translate(m, new Vector3(0f, 0f, 0.7f))),
            Category = ComponentCategory.BodyShell,
            BaseColor = "#C5CDD6"
        };
        project.Objects.Add(body);
        foreach (var (name, x, y) in new[] { ("WheelFL", 0.78f, -1.32f), ("WheelFR", -0.78f, -1.32f), ("WheelRL", 0.78f, 1.32f), ("WheelRR", -0.78f, 1.32f) })
        {
            project.Objects.Add(new SceneObject
            {
                Name = name,
                Mesh = Box(0.22f, 0.64f, 0.64f).Also(m => Translate(m, new Vector3(x, y, 0.32f))),
                Category = ComponentCategory.Wheel,
                BaseColor = "#1A1A1A"
            });
        }
        project.Specs.WheelbaseMm = 2640;
        project.Specs.TrackWidthMm = 1560;
        project.Specs.CarModelName = "bms_artist_car";
        project.Realism.ChassisMaterial = "Aluminum";
        project.Realism.CurbWeightKg = 1380;

        var request = StudioExport.BuildRequest(project);
        Assert.InRange(request.WheelbaseM, 2.639, 2.641);
        Assert.InRange(request.TrackM, 1.559, 1.561);
        var vehicle = JBeamGenerator.Generate(request);
        Assert.True(vehicle.Wheels.Count >= 4);
        Assert.InRange(vehicle.Wheels.Max(w => w.Y) - vehicle.Wheels.Min(w => w.Y), 2.4, 2.9);
        Assert.Equal(JBeamMaterial.Aluminum, vehicle.Material);

        var zip = Path.Combine(Path.GetTempPath(), "bms-artist-" + Guid.NewGuid().ToString("N") + ".zip");
        ModPackager.WriteVehicleZip(new ModPackageRequest
        {
            Vehicle = vehicle,
            DaeXml = DaeExporter.Export(StudioExport.BuildDaeMeshes(project), vehicle.ModId),
            MaterialsJson = StudioExport.MaterialsJson(project, vehicle),
            OutputZipPath = zip
        });
        using var archive = ZipFile.OpenRead(zip);
        Assert.Contains(archive.Entries, e => e.FullName.EndsWith(".jbeam"));
        Assert.Contains(archive.Entries, e => e.FullName.EndsWith(".dae"));
        Assert.Contains(archive.Entries, e => e.FullName.EndsWith("main.materials.json"));
        var dae = new StreamReader(archive.Entries.First(e => e.FullName.EndsWith(".dae")).Open()).ReadToEnd();
        Assert.Contains("COLLADA", dae);
        Assert.Contains("1.4.1", dae);
    }

    private static EditableMesh Box(float sx, float sy, float sz)
    {
        var mesh = new EditableMesh();
        var hx = sx * 0.5f;
        var hy = sy * 0.5f;
        var hz = sz * 0.5f;
        var start = mesh.Vertices.Count;
        foreach (var z in new[] { -hz, hz })
        foreach (var y in new[] { -hy, hy })
        foreach (var x in new[] { -hx, hx })
            mesh.AddVertex(new Vector3(x, y, z));
        int[][] faces = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]];
        foreach (var face in faces) mesh.AddFace(face.Select(i => i + start).ToArray());
        mesh.RecalculateAll();
        return mesh;
    }

    private static ImportedObject NamedBox(string name, float sx, float sy, float sz, Vector3 center)
    {
        var mesh = Box(sx, sy, sz);
        Translate(mesh, center);
        return new ImportedObject { Name = name, Mesh = mesh };
    }

    private static void Translate(EditableMesh mesh, Vector3 delta)
    {
        foreach (var vertex in mesh.Vertices)
            vertex.Position += delta;
        mesh.RecalculateAll();
    }
}

internal static class MeshTestExtensions
{
    public static EditableMesh Also(this EditableMesh mesh, Action<EditableMesh> edit)
    {
        edit(mesh);
        return mesh;
    }
}
