// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using BMS.Blueprint;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;

namespace BMS.App;

public sealed class BlueprintHy3dResult
{
    public ImportedModel Model { get; set; } = new();
    public CarRigMeta Rig { get; set; } = new();
    public string OutputFolder { get; set; } = "";
    public string BlendPath { get; set; } = "";
    public string GlbPath { get; set; } = "";
    public string DaePath { get; set; } = "";
    public string MaterialsPath { get; set; } = "";
    public string Mode { get; set; } = "photo";
}

/// <summary>
/// Upload Blueprint / Photo path: bootstrap, preprocess views, Hunyuan3D shape, headless Blender post.
/// Failures surface to the caller. The old voxel/SDF builder is never used.
/// </summary>
public static class BlueprintHy3dPipeline
{
    public const string CacheKey = LocalAiBootstrapper.CacheKey;
    public const bool UsesLegacyVoxelBuilder = false;

    public static string ResolveMode(string imagePath, string sourceMode)
    {
        if (sourceMode == "blueprint") return "blueprint";
        if (sourceMode == "photo") return "photo";
        return BlueprintMorphAnalyzer.DetectIsFourViewBlueprint(imagePath) ? "blueprint" : "photo";
    }

    public static string CacheFolder(string imagePath, string mode, string? carName = null)
    {
        var hash = HashImage(imagePath, mode, carName);
        return Path.Combine(LocalAiBootstrapper.CacheRoot(), hash);
    }

    public static bool TryLoadCache(string imagePath, string mode, out BlueprintHy3dResult result, string? carName = null)
    {
        result = new BlueprintHy3dResult();
        var folder = CacheFolder(imagePath, mode, carName);
        var glb = Path.Combine(folder, "car_final.glb");
        var meta = Path.Combine(folder, "car_rig_meta.json");
        if (!File.Exists(glb) || !File.Exists(meta)) return false;
        result = LoadOutputs(folder, mode);
        return true;
    }

    public static async Task<BlueprintHy3dResult> GenerateAsync(string imagePath, string sourceMode, IProgress<LocalAiProgress>? progress, CancellationToken token, string? carName = null)
    {
        var mode = ResolveMode(imagePath, sourceMode);
        AppRunLogger.Write("pipeline start path=" + imagePath + " mode=" + mode + " carName=" + (carName ?? ""));
        if (TryLoadCache(imagePath, mode, out var cached, carName))
        {
            AppRunLogger.Write("pipeline cache hit " + CacheFolder(imagePath, mode, carName));
            Report(progress, 100, "Loaded the cached Hunyuan3D + Blender car.");
            return cached;
        }

        try
        {
        await LocalAiBootstrapper.EnsureAsync(progress, token, mode);
        LocalAiBootstrapper.ExtractScripts();

        var job = Path.Combine(BlenderEngineService.ToolsRoot(), "jobs", "hy3d-" + Guid.NewGuid().ToString("N"));
        var views = Path.Combine(job, "views");
        Directory.CreateDirectory(views);

        Report(progress, 46, mode == "blueprint"
            ? "Preparing blueprint views and reading the car model name..."
            : "Preparing the photo for Hunyuan3D...");
        var preprocess = Path.Combine(LocalAiBootstrapper.ScriptRoot(), "preprocess_views.py");
        var measure = Measure(imagePath, mode);
        await LocalAiBootstrapper.RunPythonAsync(preprocess,
        [
            "--input", imagePath,
            "--out", views,
            "--mode", mode,
            "--length-mm", measure.LengthMm.ToString("0", CultureInfo.InvariantCulture),
            "--width-mm", measure.WidthMm.ToString("0", CultureInfo.InvariantCulture),
            "--height-mm", measure.HeightMm.ToString("0", CultureInfo.InvariantCulture),
            "--wheelbase-mm", measure.WheelbaseMm.ToString("0", CultureInfo.InvariantCulture),
            "--wheel-radius-mm", measure.WheelRadiusMm.ToString("0", CultureInfo.InvariantCulture),
            "--wheel-width-mm", measure.WheelWidthMm.ToString("0", CultureInfo.InvariantCulture)
        ], progress, token, "Preparing blueprint views");

        var metaPath = Path.Combine(views, "views_meta.json");
        if (!File.Exists(metaPath))
            throw new InvalidOperationException("View prep failed: views_meta.json was not written. Retry the upload.");
        PatchMeta(metaPath, measure, mode);
        if (mode == "blueprint")
            await TryReferenceBoostAsync(imagePath, views, metaPath, progress, token, carName);

        Report(progress, 58, "Generating high-detail 3D model on GPU...");
        var raw = Path.Combine(job, "raw_ai.glb");
        var gen = Path.Combine(LocalAiBootstrapper.ScriptRoot(), "gen_shape.py");
        await LocalAiBootstrapper.RunPythonAsync(gen,
        [
            "--views", views,
            "--out", raw,
            "--weights", LocalAiBootstrapper.WeightsRoot(),
            "--repo", LocalAiBootstrapper.RepoRoot()
        ], progress, token, "Hunyuan3D shape generation");
        if (!File.Exists(raw))
            throw new InvalidOperationException("Hunyuan3D finished without writing raw_ai.glb. Check the RTX GPU driver and retry.");

        Report(progress, 78, "Smoothing body panels, dark glass & 10-spoke alloy wheels in Blender...");
        var blender = BlenderEngineService.FindInstalledBlender()
            ?? await BlenderEngineService.EnsureBlenderAsync(null, token);
        var post = BlenderEngineService.ExtractScript("bng_post.py");
        var blenderProgress = new Progress<BlenderProgress>(update =>
        {
            if (!string.IsNullOrWhiteSpace(update.Line))
                Report(progress, 84, update.Line);
        });
        AppRunLogger.Write("bng_post.py cmd " + blender + " --background --python " + post + " -- --input " + raw + " --meta " + metaPath + " --out " + job);
        var blenderStarted = DateTime.UtcNow;
        string blenderText;
        try
        {
            blenderText = await BlenderEngineService.RunScriptAsync(blender, post, ["--input", raw, "--meta", metaPath, "--out", job], blenderProgress, token);
        }
        catch (Exception ex)
        {
            AppRunLogger.WriteException("bng_post.py", ex);
            throw;
        }
        AppRunLogger.WriteBlock("bng_post.py stdout/stderr", blenderText);
        AppRunLogger.Write("bng_post.py finished in " + (DateTime.UtcNow - blenderStarted).TotalSeconds.ToString("0.00") + "s");

        var glb = Path.Combine(job, "car_final.glb");
        if (!File.Exists(glb))
            throw new InvalidOperationException("Blender post-process finished without writing car_final.glb.");

        var cache = CacheFolder(imagePath, mode, carName);
        Directory.CreateDirectory(cache);
        CopyOutputs(job, cache);
        Report(progress, 96, "Loading the Blender car into the showroom...");
        AppRunLogger.Write("pipeline complete glb=" + Path.Combine(cache, "car_final.glb"));
        return LoadOutputs(cache, mode);
        }
        catch (Exception ex)
        {
            AppRunLogger.WriteException("pipeline", ex);
            throw;
        }
    }

    public static void ApplyToProject(BmsProject project, BlueprintHy3dResult result)
    {
        ArtistCarConverter.ApplyToProject(project, new ArtistConvertResult
        {
            Model = result.Model,
            Rig = result.Rig,
            OutputFolder = result.OutputFolder,
            BlendPath = result.BlendPath,
            DaePath = result.DaePath,
            MaterialsPath = result.MaterialsPath
        });
        project.Name = result.Mode == "blueprint" ? "Blueprint Car" : "Photo 3D Model";
        project.Specs.CarModelName = result.Mode == "blueprint" ? "bms_blueprint_car" : "bms_photo_car";
        foreach (var obj in project.Objects)
            obj.ClassificationReason = "Generated by local Hunyuan3D and headless Blender 4.5.";
        GroundProjectTires(project);
        if (result.Mode == "blueprint")
        {
            foreach (var obj in project.Objects.Where(o => o.Surface == "Paint"))
            {
                obj.BaseColor = "#1B3B6F";
                obj.Metallic = 0.75f;
                obj.Roughness = 0.22f;
                obj.Clearcoat = 1f;
            }
        }
        var body = project.Objects.FirstOrDefault(o => o.Category == ComponentCategory.BodyShell) ?? project.Objects.FirstOrDefault();
        if (body != null) project.SelectOnly(body.Id);
    }

    private static BlueprintHy3dResult LoadOutputs(string folder, string mode)
    {
        var glb = Path.Combine(folder, "car_final.glb");
        var rig = CarRigMeta.Load(Path.Combine(folder, "car_rig_meta.json"));
        var model = ModelLoader.Load(glb, ArtistCarConverter.ViewportOptions());
        foreach (var obj in model.Objects)
        {
            foreach (var vertex in obj.Mesh.Vertices)
                vertex.HasVertexColor = false;
        }
        var drop = GroundTires(model);
        if (MathF.Abs(drop) > 1e-4f)
        {
            foreach (var wheel in rig.Wheels)
                wheel.Z -= drop;
        }
        return new BlueprintHy3dResult
        {
            Model = model,
            Rig = rig,
            OutputFolder = folder,
            BlendPath = Path.Combine(folder, "car_project.blend"),
            GlbPath = glb,
            DaePath = Path.Combine(folder, "car_beamng.dae"),
            MaterialsPath = Path.Combine(folder, "main.materials.json"),
            Mode = mode
        };
    }

    private static async Task TryReferenceBoostAsync(string imagePath, string views, string metaPath, IProgress<LocalAiProgress>? progress, CancellationToken token, string? carName)
    {
        var backup = views + "_blueprint";
        try
        {
            var name = string.IsNullOrWhiteSpace(carName) ? null : carName.Trim();
            if (string.IsNullOrWhiteSpace(name))
                name = CarModelName.FromFilename(imagePath);
            if (string.IsNullOrWhiteSpace(name))
            {
                var caption = await BlueprintCaptionOcr.ReadBannerTextAsync(imagePath, token).ConfigureAwait(false);
                name = CarModelName.FromCaption(caption);
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                AppRunLogger.Write("reference lookup skipped: no car model name from the editor, filename, or banner OCR. Falling back to blueprint views.");
                return;
            }

            AppRunLogger.Write("reference lookup carName=" + name + " source=" + (string.IsNullOrWhiteSpace(carName) ? "filename-or-ocr" : "user-edited"));
            Report(progress, 50, "Detected " + name + " — fetching studio reference angles...");
            var job = Path.GetDirectoryName(views) ?? views;
            var refs = Path.Combine(job, "refs");
            Directory.CreateDirectory(refs);
            int saved;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(9));
                try
                {
                    saved = await WikimediaCarPhotos.DownloadBestAnglesAsync(name, refs, timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    AppRunLogger.Write("reference lookup timed out after 9s. Falling back to blueprint views.");
                    return;
                }
            }
            AppRunLogger.Write("reference photos downloaded=" + saved);
            if (saved < 2)
            {
                AppRunLogger.Write("reference lookup kept " + saved + " photo(s); need 2. Falling back to blueprint views.");
                return;
            }

            CopyViewPngs(views, backup);
            var script = BlenderEngineService.ExtractScript("prepare_refs.py");
            try
            {
                await LocalAiBootstrapper.RunPythonAsync(script, ["--refs", refs, "--views", views], progress, token, "Isolating reference photos").ConfigureAwait(false);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                AppRunLogger.WriteException("prepare_refs.py", ex);
                AppRunLogger.Write("reference background removal failed. Falling back to blueprint views.");
                CopyViewPngs(backup, views);
                return;
            }
            AppRunLogger.Write("reference photos background-removed and written over the blueprint views.");

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                var map = new Dictionary<string, object?>();
                foreach (var prop in doc.RootElement.EnumerateObject())
                    map[prop.Name] = JsonSerializer.Deserialize<object>(prop.Value.GetRawText());
                map["carModelName"] = name;
                map["referenceBoost"] = true;
                File.WriteAllText(metaPath, JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // The reference views are already in place. Metadata is optional.
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppRunLogger.WriteException("reference lookup", ex);
            AppRunLogger.Write("reference lookup failed. Falling back to blueprint views.");
            if (Directory.Exists(backup)) CopyViewPngs(backup, views);
        }
    }

    private static void CopyViewPngs(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var name in new[] { "front.png", "left.png", "back.png", "right.png", "top.png" })
        {
            var src = Path.Combine(from, name);
            if (File.Exists(src)) File.Copy(src, Path.Combine(to, name), overwrite: true);
        }
    }

    private static void CopyOutputs(string from, string to)
    {
        foreach (var name in new[] { "car_final.glb", "car_project.blend", "car_beamng.dae", "main.materials.json", "car_rig_meta.json", "views_meta.json" })
        {
            var src = Path.Combine(from, name);
            if (File.Exists(src)) File.Copy(src, Path.Combine(to, name), overwrite: true);
        }
        var views = Path.Combine(from, "views", "views_meta.json");
        if (File.Exists(views)) File.Copy(views, Path.Combine(to, "views_meta.json"), overwrite: true);
    }

    private static MeasureSet Measure(string imagePath, string mode)
    {
        var set = new MeasureSet();
        if (mode != "blueprint") return set;
        try
        {
            var detail = BlueprintDetailExtractor.Extract(imagePath);
            set.LengthMm = detail.Length * 1000f;
            set.WidthMm = detail.Width * 1000f;
            set.HeightMm = detail.Height * 1000f;
            set.WheelRadiusMm = detail.WheelRadius * 1000f;
            set.WheelWidthMm = detail.WheelWidth * 1000f;
            set.WheelbaseMm = Math.Max(1800f, detail.Length * Math.Abs(detail.RearAxleT - detail.FrontAxleT) * 1000f);
            set.FrontAxleT = detail.FrontAxleT;
            set.RearAxleT = detail.RearAxleT;
            set.PaintHex = detail.PaintHex;
        }
        catch
        {
            // Hunyuan still runs. Blender uses the defaults written by preprocess_views.py.
        }
        return set;
    }

    private static void PatchMeta(string path, MeasureSet measure, string mode)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var map = new Dictionary<string, object?>();
        foreach (var prop in doc.RootElement.EnumerateObject())
            map[prop.Name] = JsonSerializer.Deserialize<object>(prop.Value.GetRawText());
        map["mode"] = mode;
        map["lengthMm"] = measure.LengthMm;
        map["widthMm"] = measure.WidthMm;
        map["heightMm"] = measure.HeightMm;
        map["wheelbaseMm"] = measure.WheelbaseMm;
        map["wheelRadiusMm"] = measure.WheelRadiusMm;
        map["wheelWidthMm"] = measure.WheelWidthMm;
        map["frontAxleT"] = measure.FrontAxleT;
        map["rearAxleT"] = measure.RearAxleT;
        if (mode == "blueprint")
            map["paintRgb"] = new[] { 27, 59, 111 };
        else if (TrySaturatedPaint(measure.PaintHex, out var sampled))
            map["paintRgb"] = sampled;
        File.WriteAllText(path, JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string HashImage(string imagePath, string mode, string? carName = null)
    {
        using var stream = File.OpenRead(imagePath);
        var hash = SHA256.HashData(stream);
        var extra = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(CacheKey + "|" + mode + "|" + (carName ?? "").Trim().ToLowerInvariant()));
        return Convert.ToHexString(hash).ToLowerInvariant() + "-" + Convert.ToHexString(extra)[..8].ToLowerInvariant();
    }

    public static float GroundProjectTires(BmsProject project)
    {
        var tires = project.Objects.Where(o => o.Name.Contains("Tire", StringComparison.OrdinalIgnoreCase) || o.Name.Contains("Tyre", StringComparison.OrdinalIgnoreCase)).ToList();
        var source = tires.Count > 0 ? tires : project.Objects.ToList();
        var minZ = float.PositiveInfinity;
        foreach (var obj in source)
        {
            var world = SceneGraph.WorldMatrix(project, obj);
            foreach (var v in obj.Mesh.Vertices)
                minZ = MathF.Min(minZ, Vector3.Transform(v.Position, world).Z);
        }
        if (!float.IsFinite(minZ) || MathF.Abs(minZ) < 5e-4f) return 0f;
        foreach (var obj in project.Objects)
        {
            if (obj.ParentId != null) continue;
            var t = obj.Transform.Translation;
            obj.Transform.Translation = new Vector3(t.X, t.Y, t.Z - minZ);
        }
        foreach (var hub in project.WheelHubs)
            hub.Z -= minZ;
        return minZ;
    }

    private static float GroundTires(ImportedModel model)
    {
        var tireIndexes = new List<int>();
        for (var i = 0; i < model.Objects.Count; i++)
        {
            var name = model.Objects[i].Name;
            if (name.Contains("Tire", StringComparison.OrdinalIgnoreCase) || name.Contains("Tyre", StringComparison.OrdinalIgnoreCase))
                tireIndexes.Add(i);
        }
        var source = tireIndexes.Count > 0 ? tireIndexes : Enumerable.Range(0, model.Objects.Count).ToList();
        var minZ = float.PositiveInfinity;
        foreach (var index in source)
        {
            foreach (var v in model.Objects[index].Mesh.Vertices)
                minZ = MathF.Min(minZ, WorldPoint(model, index, v.Position).Z);
        }
        if (!float.IsFinite(minZ) || MathF.Abs(minZ) < 1e-4f) return 0f;
        for (var i = 0; i < model.Objects.Count; i++)
        {
            if (model.Objects[i].ParentIndex >= 0) continue;
            var t = model.Objects[i].Transform.Translation;
            model.Objects[i].Transform.Translation = new System.Numerics.Vector3(t.X, t.Y, t.Z - minZ);
        }
        return minZ;
    }

    private static System.Numerics.Vector3 WorldPoint(ImportedModel model, int index, System.Numerics.Vector3 local)
    {
        var point = local;
        var guard = 0;
        while (index >= 0 && index < model.Objects.Count && guard++ < 64)
        {
            point = System.Numerics.Vector3.Transform(point, model.Objects[index].Transform.ToMatrix());
            index = model.Objects[index].ParentIndex;
        }
        return point;
    }

    private static bool TrySaturatedPaint(string? hex, out int[] rgb)
    {
        rgb = [0, 0, 0];
        if (string.IsNullOrWhiteSpace(hex) || hex.Length < 7 || hex[0] != '#') return false;
        var r = Convert.ToInt32(hex.Substring(1, 2), 16);
        var g = Convert.ToInt32(hex.Substring(3, 2), 16);
        var b = Convert.ToInt32(hex.Substring(5, 2), 16);
        var mx = Math.Max(r, Math.Max(g, b));
        var mn = Math.Min(r, Math.Min(g, b));
        var sat = mx == 0 ? 0f : (mx - mn) / (float)mx;
        var lum = (r + g + b) / 3f;
        if (sat < 0.18f || lum < 28f || lum > 190f || mx >= 235) return false;
        rgb = [r, g, b];
        return true;
    }

    private static void Report(IProgress<LocalAiProgress>? progress, int percent, string line) =>
        progress?.Report(new LocalAiProgress { Percent = percent, Line = line });

    private sealed class MeasureSet
    {
        public float LengthMm { get; set; } = 4600;
        public float WidthMm { get; set; } = 1820;
        public float HeightMm { get; set; } = 1460;
        public float WheelbaseMm { get; set; } = 2700;
        public float WheelRadiusMm { get; set; } = 330;
        public float WheelWidthMm { get; set; } = 245;
        public float FrontAxleT { get; set; } = 0.20f;
        public float RearAxleT { get; set; } = 0.78f;
        public string PaintHex { get; set; } = "";
    }
}
