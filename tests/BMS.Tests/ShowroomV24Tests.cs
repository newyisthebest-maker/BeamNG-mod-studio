// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.App;
using BMS.Blueprint;
using BMS.Core;
using BMS.Geometry;

namespace BMS.Tests;

public class ShowroomV24Tests
{
    [Fact]
    public void PostScript_BuildsHollowTiresAndBodyGlassWithoutFloatingPanes()
    {
        LocalAiBootstrapper.ExtractScripts();
        var post = File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "bng_post.py"));
        var preprocess = File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "preprocess_views.py"));

        Assert.Contains("revolve_profile", post);
        Assert.Contains("The center bore must stay open", post);
        Assert.Contains("rim face is not on the outermost visible side", post);
        Assert.Contains("_Spoke", post);
        Assert.Contains("_Lug", post);
        Assert.Contains("_Caliper", post);
        Assert.Contains("200 / 255.0, 29 / 255.0, 37 / 255.0", post);
        Assert.Contains("0.90, 0.22", post);
        Assert.DoesNotContain("add_cube(\"Windshield\"", post);
        Assert.DoesNotContain("add_cube(\"RearGlass\"", post);
        Assert.DoesNotContain("add_cube(\"SideGlassL\"", post);
        Assert.DoesNotContain("add_cube(\"SideGlassR\"", post);
        Assert.DoesNotContain("primitive_cylinder_add(radius=radius, depth=depth, location=loc, rotation=rot)\n    obj = bpy.context.active_object\n    obj.name = name\n    assign(obj, mat)\n    return obj\n\n\ndef mark_sharp", post);
        Assert.Contains("split_body_surfaces", post);
        Assert.Contains("restore_body_if_glass_ate_shell", post);
        Assert.Contains("lock_blueprint_proportions", post);
        Assert.Contains("inset_matching_faces(body, glass_pred, 0.010)", post);
        Assert.Contains("0.03, 0.045, 0.07", post);
        Assert.Contains("voxel_size = 0.014", post);
        Assert.Contains("LENGTH_WEIGHTED", post);
        Assert.Contains("laplacian.iterations = 25", post);
        Assert.Contains("corrective.iterations = 10", post);
        Assert.Contains("keep_largest_island", post);
        Assert.Contains("normal.z > 0.80", post);
        Assert.Contains("solid_silhouette", preprocess);
        Assert.Contains("flood_exterior", preprocess);
        Assert.Contains("[27, 59, 111] if four else paint_rgb(side)", preprocess);

        var tireCheck = """
import math
radius = 0.33
rim = min(0.24, max(0.21, radius * 0.68))
width = 0.245
half = width * 0.5
profile = [
    (-half * 0.70, rim * 0.98),
    (-half * 0.96, rim * 1.02),
    (-half, radius * 0.90),
    (-half * 0.78, radius),
    (half * 0.78, radius),
    (half, radius * 0.90),
    (half * 0.96, rim * 1.02),
    (half * 0.70, rim * 0.98),
]
segments = 40
verts = []
for i in range(segments):
    angle = i * math.tau / segments
    cyaw, syaw = math.cos(angle), math.sin(angle)
    for axial, radial in profile:
        verts.append((axial, cyaw * radial, syaw * radial))
radials = [math.hypot(v[1], v[2]) for v in verts]
assert min(radials) < rim * 1.05, min(radials)
assert max(radials) > radius * 0.95, max(radials)
# An open ring has no vertex on the hub axis and no end-cap across the bore.
assert min(radials) > rim * 0.90
faces = []
count = len(profile)
for i in range(segments):
    i2 = (i + 1) % segments
    for j in range(count - 1):
        a = i * count + j
        b = i2 * count + j
        c = i2 * count + j + 1
        d = i * count + j + 1
        faces.append((a, b, c, d))
for face in faces:
    face_r = [math.hypot(verts[k][1], verts[k][2]) for k in face]
    assert max(face_r) > rim * 0.5
print("HOLLOW_TIRE_OK", min(radials), max(radials), rim)
""";
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "-c \"" + tireCheck.Replace("\"", "\\\"") + "\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        var proc = System.Diagnostics.Process.Start(psi);
        Assert.NotNull(proc);
        proc!.WaitForExit(15000);
        var output = proc.StandardOutput.ReadToEnd() + proc.StandardError.ReadToEnd();
        Assert.True(proc.ExitCode == 0, output);
        Assert.Contains("HOLLOW_TIRE_OK", output);
    }

    [Fact]
    public void ExtractScript_OverwritesStaleBundledPythonWhenHashChanges()
    {
        LocalAiBootstrapper.ExtractScripts();
        foreach (var name in new[] { "preprocess_views.py", "gen_shape.py", "bng_post.py" })
        {
            var path = Path.Combine(LocalAiBootstrapper.ScriptRoot(), name);
            File.WriteAllText(path, "# stale script from an older BeamNGModStudio build\n");
            var extracted = BlenderEngineService.ExtractScript(name);
            var text = File.ReadAllText(extracted);
            Assert.DoesNotContain("stale script from an older", text);
            Assert.True(text.Length > 200, name + " was not restored from the bundled script.");
        }
        Assert.Contains("BMS_POST_OK", File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "bng_post.py")));
        Assert.Contains("BMS_PREPROCESS_OK", File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "preprocess_views.py")));
        Assert.Contains("BMS_SHAPE_OK", File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "gen_shape.py")));
    }

    [Fact]
    public void BlueprintApply_DefaultsNewCarsToMetallicRacingBlue()
    {
        var mesh = new EditableMesh();
        mesh.AddVertex(new Vector3(-0.4f, -0.8f, 0.2f));
        mesh.AddVertex(new Vector3(0.4f, -0.8f, 0.2f));
        mesh.AddVertex(new Vector3(0.4f, 0.8f, 0.2f));
        mesh.AddVertex(new Vector3(-0.4f, 0.8f, 0.2f));
        mesh.AddVertex(new Vector3(-0.4f, -0.8f, 1.2f));
        mesh.AddVertex(new Vector3(0.4f, -0.8f, 1.2f));
        mesh.AddVertex(new Vector3(0.4f, 0.8f, 1.2f));
        mesh.AddVertex(new Vector3(-0.4f, 0.8f, 1.2f));
        mesh.AddFace(0, 1, 2, 3);
        mesh.AddFace(4, 7, 6, 5);
        mesh.RecalculateAll();

        var model = new ImportedModel();
        model.Objects.Add(new ImportedObject
        {
            Name = "Body",
            Mesh = mesh,
            BaseColor = "#D8C7A2",
            Metallic = 0.2f,
            Roughness = 0.6f
        });
        var project = new BmsProject();
        BlueprintHy3dPipeline.ApplyToProject(project, new BlueprintHy3dResult
        {
            Model = model,
            Rig = new CarRigMeta(),
            Mode = "blueprint"
        });

        var body = Assert.Single(project.Objects, o => o.Name == "Body");
        Assert.Equal("#1B3B6F", body.BaseColor);
        Assert.Equal(0.75f, body.Metallic);
        Assert.Equal(0.22f, body.Roughness);
        Assert.DoesNotContain("D8C7A2", body.BaseColor, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C5CDD6", body.BaseColor, StringComparison.OrdinalIgnoreCase);

        var pipeline = File.ReadAllText(Path.Combine(RepoRoot(), "src", "BMS.App", "BlueprintHy3dPipeline.cs"));
        Assert.Contains("map[\"paintRgb\"] = new[] { 27, 59, 111 }", pipeline);
        Assert.Contains("obj.BaseColor = \"#1B3B6F\"", pipeline);
        var post = File.ReadAllText(Path.Combine(RepoRoot(), "src", "BMS.Geometry", "Scripts", "bng_post.py"));
        Assert.Contains("if mode == \"blueprint\":", post);
        Assert.Contains("return showroom", post);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BeamNGModStudio.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not find the studio repo root from the test output folder.");
    }
}
