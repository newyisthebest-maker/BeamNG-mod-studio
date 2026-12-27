// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.App;
using BMS.Blueprint;
using BMS.Geometry;

namespace BMS.Tests;

public class BlueprintHy3dPipelineTests
{
    [Fact]
    public void Bootstrapper_UsesToolsRootCudaTorchAndShapeOnlyPackages()
    {
        Assert.Equal("v26_hy3d_logged", LocalAiBootstrapper.CacheKey);
        Assert.Equal("v26_hy3d_logged", BlueprintHy3dPipeline.CacheKey);
        Assert.False(BlueprintHy3dPipeline.UsesLegacyVoxelBuilder);
        Assert.Contains("python-3.11.9-embed-amd64.zip", LocalAiBootstrapper.EmbedPythonUrl);
        Assert.Contains("cu128", LocalAiBootstrapper.TorchIndexUrl);
        Assert.Contains("torch torchvision", LocalAiBootstrapper.TorchInstallArgs());
        Assert.Contains("BeamNGModStudio", LocalAiBootstrapper.ToolsRoot());
        Assert.EndsWith(Path.Combine("BeamNGModStudio", "tools"), LocalAiBootstrapper.ToolsRoot().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        Assert.Contains("v26_hy3d_logged", LocalAiBootstrapper.CacheRoot());
        Assert.DoesNotContain("local3d", LocalAiBootstrapper.CacheRoot());

        foreach (var package in new[]
                 {
                     "diffusers==0.31.0", "transformers==4.46.3", "einops", "omegaconf", "trimesh", "scikit-image",
                     "opencv-python-headless", "huggingface-hub==0.26.5", "hf_transfer", "hf_xet", "accelerate", "onnxruntime", "rembg", "pillow", "numpy"
                 })
            Assert.Contains(package, LocalAiBootstrapper.ShapePackages);
        Assert.Equal("4.46.3", LocalAiBootstrapper.TransformersVersion);
        Assert.Equal("0.31.0", LocalAiBootstrapper.DiffusersVersion);
        Assert.Equal("0.26.5", LocalAiBootstrapper.HuggingFaceHubVersion);
        Assert.Contains("transformers==4.46.3", LocalAiBootstrapper.ShapePackageInstallArgs());
        Assert.Contains("diffusers==0.31.0", LocalAiBootstrapper.ShapePackageInstallArgs());
        Assert.Contains("huggingface-hub==0.26.5", LocalAiBootstrapper.ShapePackageInstallArgs());
        Assert.DoesNotContain("transformers==5", LocalAiBootstrapper.ShapePackageInstallArgs());

        foreach (var banned in LocalAiBootstrapper.ForbiddenPackages)
        {
            Assert.DoesNotContain(banned, LocalAiBootstrapper.ShapePackages);
            Assert.DoesNotContain(banned, LocalAiBootstrapper.ShapePackageInstallArgs());
        }
        Assert.Contains("diso", LocalAiBootstrapper.ForbiddenPackages);
        Assert.Contains("custom_rasterizer", LocalAiBootstrapper.ForbiddenPackages);
        Assert.Contains("differentiable_renderer", LocalAiBootstrapper.ForbiddenPackages);
        Assert.Contains("Tencent-Hunyuan/Hunyuan3D-2", LocalAiBootstrapper.HunyuanZipUrl);
    }

    [Fact]
    public void Bootstrapper_ExtractsHunyuanAndBlenderScripts()
    {
        LocalAiBootstrapper.ExtractScripts();
        var preprocess = File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "preprocess_views.py"));
        var shape = File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "gen_shape.py"));
        var post = File.ReadAllText(Path.Combine(LocalAiBootstrapper.ScriptRoot(), "bng_post.py"));

        Assert.Contains("views_meta.json", preprocess);
        Assert.Contains("front.png", preprocess);
        Assert.Contains("left.png", preprocess);
        Assert.Contains("back.png", preprocess);
        Assert.Contains("right.png", preprocess);
        Assert.Contains("top.png", preprocess);
        Assert.Contains("BMS_PREPROCESS_OK", preprocess);

        Assert.Contains("Hunyuan3D-2mv", shape);
        Assert.Contains("hunyuan3d-dit-v2-mv-turbo", shape);
        Assert.Contains("variant=\"fp16\"", shape);
        Assert.Contains("enable_flashvdm(mc_algo=\"mc\", replace_vae=False)", shape);
        Assert.DoesNotContain("enable_model_cpu_offload()", shape);
        var vaeCall = shape[shape.IndexOf("ShapeVAE.from_pretrained(", StringComparison.Ordinal)..];
        vaeCall = vaeCall[..vaeCall.IndexOf(')')];
        Assert.DoesNotContain("local_files_only=True", vaeCall);
        Assert.Contains("steps = 20 if multi else 5", shape);
        Assert.Contains("octree = 320 if multi else 380", shape);
        Assert.Contains("octree_resolution=256", shape);
        Assert.Contains("num_inference_steps=steps", shape);
        Assert.Contains("hunyuan3d-dit-v2-mini-turbo", shape);
        Assert.Contains("hunyuan3d-vae-v2-0-turbo", shape);
        Assert.Contains("model.fp16.safetensors", shape);
        Assert.Contains("raw_ai", shape);
        Assert.Contains("PEAK_VRAM_MB", shape);
        Assert.Contains("\"front\", \"left\", \"back\", \"right\"", shape);
        Assert.DoesNotContain("snapshot_download", shape);

        Assert.Contains("car_project.blend", post);
        Assert.Contains("car_final.glb", post);
        Assert.Contains("car_beamng.dae", post);
        Assert.Contains("main.materials.json", post);
        Assert.Contains("car_rig_meta.json", post);
        Assert.Contains("WEIGHTED_NORMAL", post);
        Assert.Contains("COLLADA", post);
        Assert.Contains("1.4.1", post);
        Assert.Contains("BMS_POST_OK", post);
        Assert.Contains("normals_make_consistent(inside=False)", post);
        Assert.Contains("recalc_face_normals", post);
        Assert.Contains("tire_radius * 1.1", post);
        Assert.Contains("spoke vertex outside the rim barrel", post);
        Assert.Contains("blend_method = \"OPAQUE\"", post);
        Assert.Contains("ground_on_tires", post);
        Assert.Contains("_Drill", post);
        Assert.Contains("0.75, 0.22, 1.0", post);
        Assert.Contains("open_wheel_clearance", post);
        Assert.Contains("[27, 59, 111]", post);
        Assert.DoesNotContain("blade.rotation_euler[0] = angle", post);
        Assert.DoesNotContain("DIFFERENCE", post);
        Assert.DoesNotContain("delete_blob_wheels", post);
        Assert.DoesNotContain("cut_arches", post);
        Assert.Contains("voxel_size = 0.014", post);
        Assert.Contains("revolve_profile", post);
        Assert.DoesNotContain("add_cube(\"Windshield\"", post);
        foreach (var script in new[] { "preprocess_views.py", "gen_shape.py", "bng_post.py" })
        {
            var compile = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "python3",
                Arguments = "-m py_compile \"" + Path.Combine(LocalAiBootstrapper.ScriptRoot(), script) + "\"",
                RedirectStandardError = true,
                UseShellExecute = false
            });
            Assert.NotNull(compile);
            compile!.WaitForExit(15000);
            Assert.Equal(0, compile.ExitCode);
        }
    }

    [Fact]
    public void Wizard_WiresUploadDirectlyToHunyuanBlenderAndNeverFallsBack()
    {
        var root = RepoRoot();
        var wizard = File.ReadAllText(Path.Combine(root, "src", "BMS.App", "BlueprintWizardWindow.cs"));
        var pipeline = File.ReadAllText(Path.Combine(root, "src", "BMS.App", "BlueprintHy3dPipeline.cs"));
        var bootstrap = File.ReadAllText(Path.Combine(root, "src", "BMS.Blueprint", "LocalAiBootstrapper.cs"));

        Assert.Contains("BlueprintHy3dPipeline.GenerateAsync", wizard);
        Assert.Contains("BLUEPRINT CREATOR", wizard);
        Assert.Contains("DROP BLUEPRINT IMAGE", wizard);
        Assert.Contains("IMPORT BLUEPRINT", wizard);
        Assert.Contains("GENERATE BEAMNG MOD", wizard);
        Assert.Contains("UPLOADED BLUEPRINT", wizard);
        Assert.Contains("e.g. Hirochi Apex GT (2026)", wizard);
        Assert.Contains("hirochi_apex_gt_example.png", wizard);
        Assert.Contains("avares://BeamNGModStudio/Assets/hirochi_apex_gt_example.png", wizard);
        Assert.DoesNotContain("BlueprintExampleView", wizard);
        Assert.True(File.Exists(Path.Combine(root, "src", "BMS.App", "Assets", "hirochi_apex_gt_example.png")));
        Assert.Contains("AvaloniaResource Include=\"Assets\\hirochi_apex_gt_example.png\"", File.ReadAllText(Path.Combine(root, "src", "BMS.App", "BMS.App.csproj")));
        Assert.Contains("carName", wizard);
        Assert.Contains("string? carName", pipeline);
        Assert.Contains("LocalAiBootstrapper", pipeline);
        Assert.Contains("preprocess_views.py", pipeline);
        Assert.Contains("gen_shape.py", pipeline);
        Assert.Contains("bng_post.py", pipeline);
        Assert.Contains("car_final.glb", pipeline);
        Assert.Contains("GroundTires", pipeline);
        Assert.Contains("WorldPoint", pipeline);
        Assert.Contains("CacheKey", pipeline);
        Assert.Contains("LocalAiBootstrapper.CacheRoot()", pipeline);
        Assert.Equal("v26_hy3d_logged", BlueprintHy3dPipeline.CacheKey);
        Assert.Contains("Detected ", pipeline);
        Assert.Contains("fetching studio reference angles", pipeline);
        Assert.Contains("Generating high-detail 3D model on GPU...", pipeline);
        Assert.Contains("Smoothing body panels, dark glass & 10-spoke alloy wheels in Blender...", pipeline);
        Assert.Contains("WikimediaCarPhotos", pipeline);
        Assert.Contains("prepare_refs.py", pipeline);
        Assert.DoesNotContain("BlueprintRebuild.Build", wizard);
        Assert.DoesNotContain("Local3DAIEngine.GenerateAsync", wizard);
        Assert.DoesNotContain("TripoSR", wizard);
        Assert.DoesNotContain("Show Log", wizard);
        Assert.DoesNotContain("BlueprintRebuild", pipeline);
        Assert.DoesNotContain("Local3DAIEngine", pipeline);
        var shapeScript = File.ReadAllText(Path.Combine(root, "src", "BMS.Geometry", "Scripts", "gen_shape.py"));
        Assert.DoesNotContain("enable_model_cpu_offload()", shapeScript);
        var vaeFromPretrained = shapeScript[shapeScript.IndexOf("ShapeVAE.from_pretrained(", StringComparison.Ordinal)..];
        vaeFromPretrained = vaeFromPretrained[..vaeFromPretrained.IndexOf(')')];
        Assert.DoesNotContain("local_files_only=True", vaeFromPretrained);
        Assert.Contains("transformers==4.46.3", bootstrap);
        Assert.Contains("diffusers==0.31.0", bootstrap);
        Assert.Contains("huggingface-hub==0.26.5", bootstrap);
        Assert.Contains("transformers.__version__ == '4.46.3'", bootstrap);
        Assert.Contains("BlenderEngineService.EnsureBlenderAsync", bootstrap);
        Assert.Contains("import site", bootstrap);
        Assert.Contains("get-pip.py", bootstrap);
        Assert.Contains("ParallelHttpDownloader.DownloadAsync", bootstrap);
        Assert.Contains("model.fp16.safetensors", bootstrap);
        Assert.DoesNotContain("snapshot_download", bootstrap);
        Assert.DoesNotContain("model.fp16.ckpt", bootstrap);
    }

    [Fact]
    public void CacheFolder_UsesV20KeyAndIgnoresOlderVoxelCaches()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bms-hy3d-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var image = Path.Combine(dir, "sheet.png");
        File.WriteAllBytes(image, [1, 2, 3, 4, 5]);
        var folder = BlueprintHy3dPipeline.CacheFolder(image, "blueprint");
        Assert.Contains("v26_hy3d_logged", folder);
        Assert.DoesNotContain("v19", folder);
        Assert.DoesNotContain("v20_hy3d_blender", folder);
        Assert.DoesNotContain("v21_hy3d_blender", folder);
        Assert.DoesNotContain("v22_hy3d_blender", folder);
        Assert.DoesNotContain("v23_hy3d_blender", folder);
        Assert.False(BlueprintHy3dPipeline.TryLoadCache(image, "blueprint", out _));

        var legacy = Path.Combine(LocalAiBootstrapper.ToolsRoot(), "cache", "v19_voxel", Path.GetFileName(folder));
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "car_final.glb"), "old");
        File.WriteAllText(Path.Combine(legacy, "car_rig_meta.json"), "{}");
        Assert.False(BlueprintHy3dPipeline.TryLoadCache(image, "blueprint", out _));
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
