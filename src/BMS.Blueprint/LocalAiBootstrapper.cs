// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using System.IO.Compression;
using BMS.Geometry;

namespace BMS.Blueprint;

public sealed class LocalAiProgress
{
    public string Line { get; set; } = "";
    public int Percent { get; set; } = -1;
}

/// <summary>
/// One-time local setup for Hunyuan3D-2mv Turbo and headless Blender 4.5.
/// Lives under %LOCALAPPDATA%\BeamNGModStudio\tools\. No Visual Studio build tools.
/// </summary>
public static class LocalAiBootstrapper
{
    public const string CacheKey = "v26_hy3d_logged";
    public const string EmbedPythonUrl = "https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip";
    public const string GetPipUrl = "https://bootstrap.pypa.io/get-pip.py";
    public const string HunyuanZipUrl = "https://github.com/Tencent-Hunyuan/Hunyuan3D-2/archive/refs/heads/main.zip";
    public const string TorchIndexUrl = "https://download.pytorch.org/whl/cu128";
    public const string UvZipUrl = "https://github.com/astral-sh/uv/releases/download/0.14.0/uv-x86_64-pc-windows-msvc.zip";
    public const string UvSha256 = "4599e5fcab7f4eb1c1524c2ead0a95f825971b5d32015cdc22477193b4b7e27f";
    public const string ReadyFlagName = "hy3d_ready_v20.flag";

    public const string TransformersVersion = "4.46.3";
    public const string DiffusersVersion = "0.31.0";
    public const string HuggingFaceHubVersion = "0.26.5";

    public static readonly string[] ShapePackages =
    [
        "diffusers==0.31.0",
        "transformers==4.46.3",
        "einops",
        "omegaconf",
        "trimesh",
        "scikit-image",
        "opencv-python-headless",
        "huggingface-hub==0.26.5",
        "hf_transfer",
        "hf_xet",
        "accelerate",
        "onnxruntime",
        "rembg",
        "pillow",
        "numpy",
        "pymeshlab",
        "tqdm",
        "pygltflib"
    ];

    public static readonly string[] ForbiddenPackages =
    [
        "diso",
        "custom_rasterizer",
        "differentiable_renderer"
    ];

    public static string ToolsRoot() => BlenderEngineService.ToolsRoot();
    public static string PythonRoot() => Path.Combine(ToolsRoot(), "python");
    public static string PythonExe() => Path.Combine(PythonRoot(), "python.exe");
    public static string ScriptRoot() => BlenderEngineService.ScriptRoot();
    public static string RepoRoot() => Path.Combine(ToolsRoot(), "Hunyuan3D-2");
    public static string WeightsRoot() => Path.Combine(ToolsRoot(), "weights");
    public static string HfHome() => Path.Combine(ToolsRoot(), "hf");
    public static string UvRoot() => Path.Combine(ToolsRoot(), "uv");
    public static string UvExe() => Path.Combine(UvRoot(), "uv.exe");
    public static string ReadyFlagPath() => Path.Combine(ToolsRoot(), ReadyFlagName);
    public static string CacheRoot() => Path.Combine(ToolsRoot(), "cache", CacheKey);

    public static string ShapePackageInstallArgs() =>
        "-m pip install --upgrade " + string.Join(" ", ShapePackages);

    public static string TorchInstallArgs() =>
        "-m pip install torch torchvision --index-url " + TorchIndexUrl;

    public static string UvTorchInstallArgs() =>
        "pip install --python \"" + PythonExe() + "\" torch torchvision --index-url " + TorchIndexUrl;

    public static bool PythonAlreadyPresent() => File.Exists(PythonExe());
    public static bool UvAlreadyPresent() => File.Exists(UvExe());
    public static bool HunyuanRepoAlreadyPresent() =>
        File.Exists(Path.Combine(RepoRoot(), "hy3dgen", "shapegen", "pipelines.py"));
    public static bool WeightsAlreadyPresent() => WeightsAlreadyPresent("blueprint");
    public static bool WeightsAlreadyPresent(string mode) =>
        WeightDownloadsForMode(mode).All(file => WeightFileReady(file.Dest, file.MinBytes));
    public static bool BlenderAlreadyPresent() => BlenderEngineService.FindInstalledBlender() != null;

    public const long MvDitSafetensorsBytes = 4_930_777_530;
    public const long MiniDitSafetensorsBytes = 3_822_584_202;
    public const long TurboVaeSafetensorsBytes = 407_410_402;

    public static bool IsPhotoMode(string? mode) =>
        string.Equals(mode, "photo", StringComparison.OrdinalIgnoreCase)
        || string.Equals(mode, "single-photo", StringComparison.OrdinalIgnoreCase)
        || string.Equals(mode, "single_photo", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<WeightDownload> WeightDownloadsForMode(string? mode)
    {
        var files = new List<WeightDownload>();
        if (IsPhotoMode(mode))
        {
            files.Add(Weight("Hunyuan3D-2mini", "hunyuan3d-dit-v2-mini-turbo", "model.fp16.safetensors", MiniDitSafetensorsBytes, "Downloading Hunyuan3D-2mini"));
            files.Add(Weight("Hunyuan3D-2mini", "hunyuan3d-dit-v2-mini-turbo", "config.yaml", 200, "Downloading Hunyuan3D-2mini config"));
        }
        else
        {
            files.Add(Weight("Hunyuan3D-2mv", "hunyuan3d-dit-v2-mv-turbo", "model.fp16.safetensors", MvDitSafetensorsBytes, "Downloading Hunyuan3D-2mv"));
            files.Add(Weight("Hunyuan3D-2mv", "hunyuan3d-dit-v2-mv-turbo", "config.yaml", 200, "Downloading Hunyuan3D-2mv config"));
        }

        files.Add(Weight("Hunyuan3D-2", "hunyuan3d-vae-v2-0-turbo", "model.fp16.safetensors", TurboVaeSafetensorsBytes, "Downloading Hunyuan3D turbo VAE"));
        files.Add(Weight("Hunyuan3D-2", "hunyuan3d-vae-v2-0-turbo", "config.yaml", 100, "Downloading Hunyuan3D turbo VAE config"));
        return files;
    }

    public static bool WeightFileReady(string path, long minBytes) =>
        ParallelHttpDownloader.FileLooksComplete(path, minBytes);

    private static WeightDownload Weight(string repo, string subfolder, string fileName, long minBytes, string label)
    {
        var dest = Path.Combine(WeightsRoot(), repo, subfolder, fileName);
        var url = "https://huggingface.co/tencent/" + repo + "/resolve/main/" + subfolder + "/" + fileName;
        return new WeightDownload(label, url, dest, minBytes, repo, subfolder, fileName);
    }

    public static bool IsReady()
    {
        return File.Exists(ReadyFlagPath())
            && File.Exists(PythonExe())
            && Directory.Exists(RepoRoot());
    }

    public static string DetectGpu()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=name,memory.total --format=csv,noheader",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return "No NVIDIA GPU detected";
            var line = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(4000);
            return string.IsNullOrWhiteSpace(line) ? "No NVIDIA GPU detected" : line.Replace(",", "  ·");
        }
        catch
        {
            return "No NVIDIA GPU detected";
        }
    }

    public static void ExtractScripts()
    {
        Directory.CreateDirectory(ScriptRoot());
        BlenderEngineService.ExtractScript("preprocess_views.py");
        BlenderEngineService.ExtractScript("gen_shape.py");
        BlenderEngineService.ExtractScript("prepare_refs.py");
        BlenderEngineService.ExtractScript("bng_post.py");
        AppRunLogger.LogScriptHashes();
    }

    public static Task EnsureAsync(IProgress<LocalAiProgress>? progress, CancellationToken token) =>
        EnsureAsync(progress, token, "blueprint");

    public static async Task EnsureAsync(IProgress<LocalAiProgress>? progress, CancellationToken token, string mode)
    {
        Directory.CreateDirectory(ToolsRoot());
        ExtractScripts();
        Report(progress, 2, "Preparing the local Hunyuan3D and Blender tools...");

        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("Local Hunyuan3D and Blender setup runs on Windows with an NVIDIA RTX GPU.");

        if (IsReady() && await ProbeReadyAsync(token))
        {
            Report(progress, 28, "Local Hunyuan3D tools are already installed.");
            await EnsureShapePackagesAsync(progress, token);
        }
        else
        {
            await EnsurePythonAsync(progress, token);
            await EnsureUvAsync(progress, token);
            await EnsureTorchAsync(progress, token);
            await EnsureShapePackagesAsync(progress, token);
            await EnsureHunyuanRepoAsync(progress, token);
        }

        await EnsureWeightsAsync(progress, token, mode);
        File.WriteAllText(ReadyFlagPath(), CacheKey + "\n");
        Report(progress, 36, "Hunyuan3D shape tools are ready.");

        Report(progress, 38, "Checking Blender 4.5 LTS...");
        var blenderProgress = new Progress<BlenderProgress>(update =>
        {
            var pct = update.Percent < 0 ? 38 : 38 + update.Percent / 20;
            Report(progress, pct, string.IsNullOrWhiteSpace(update.Line) ? "Preparing Blender 4.5 LTS..." : update.Line);
        });
        await BlenderEngineService.EnsureBlenderAsync(blenderProgress, token);
        ExtractScripts();
        Report(progress, 42, "Local Hunyuan3D and Blender 4.5 are ready.");
    }

    public static async Task RunPythonAsync(string script, IEnumerable<string> args, IProgress<LocalAiProgress>? progress, CancellationToken token, string step)
    {
        var python = PythonExe();
        if (!File.Exists(python))
            throw new InvalidOperationException(step + " failed: portable Python 3.11.9 is missing. Retry the upload so setup can run again.");

        var start = new ProcessStartInfo
        {
            FileName = python,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(script);
        start.ArgumentList.Add("--");
        foreach (var item in args)
            start.ArgumentList.Add(item);
        ApplyPythonEnv(start);

        AppRunLogger.Write(step + " cmd " + python + " " + script + " -- " + string.Join(" ", args));
        var started = DateTime.UtcNow;
        try
        {
            await RunProcessAsync(start, progress, token, step);
            AppRunLogger.Write(step + " finished in " + (DateTime.UtcNow - started).TotalSeconds.ToString("0.00") + "s");
        }
        catch (Exception ex)
        {
            AppRunLogger.WriteException(step, ex);
            throw;
        }
    }

    public static void ApplyPythonEnv(ProcessStartInfo start)
    {
        start.Environment["PYTHONUNBUFFERED"] = "1";
        start.Environment["HF_HOME"] = HfHome();
        start.Environment["HUGGINGFACE_HUB_CACHE"] = Path.Combine(HfHome(), "hub");
        start.Environment["HF_HUB_ENABLE_HF_TRANSFER"] = "1";
        start.Environment["HF_XET_HIGH_PERFORMANCE"] = "1";
        start.Environment["HF_HUB_DISABLE_SYMLINKS_WARNING"] = "1";
        start.Environment["HY3DGEN_MODELS"] = WeightsRoot();
        var path = start.Environment.TryGetValue("PYTHONPATH", out var existing) ? existing : "";
        start.Environment["PYTHONPATH"] = string.IsNullOrWhiteSpace(path) ? RepoRoot() : RepoRoot() + Path.PathSeparator + path;
    }

    private static async Task EnsurePythonAsync(IProgress<LocalAiProgress>? progress, CancellationToken token)
    {
        var zip = Path.Combine(ToolsRoot(), "python-3.11.9-embed-amd64.zip");
        if (PythonAlreadyPresent())
        {
            Report(progress, 10, "Embeddable Python 3.11.9 is already installed.");
        }
        else
        {
            if (!ParallelHttpDownloader.FileLooksComplete(zip, 8_000_000))
            {
                Report(progress, 4, "Downloading Embeddable Python 3.11.9...");
                await DownloadAsync(EmbedPythonUrl, zip, progress, token, 4, 10, "Downloading Embeddable Python 3.11.9", 8_000_000);
            }
            else
            {
                Report(progress, 10, "Embeddable Python zip is already downloaded.");
            }
            Report(progress, 11, "Extracting Embeddable Python 3.11.9...");
            if (Directory.Exists(PythonRoot())) Directory.Delete(PythonRoot(), true);
            Directory.CreateDirectory(PythonRoot());
            ZipFile.ExtractToDirectory(zip, PythonRoot(), overwriteFiles: true);
        }

        Report(progress, 12, "Enabling site packages in python311._pth...");
        EnableEmbeddableSite(PythonRoot());

        if (!await PipReadyAsync(token))
        {
            var getPip = Path.Combine(ToolsRoot(), "get-pip.py");
            if (!ParallelHttpDownloader.FileLooksComplete(getPip, 1000))
            {
                Report(progress, 13, "Downloading pip bootstrap...");
                await DownloadAsync(GetPipUrl, getPip, progress, token, 13, 14, "Downloading pip bootstrap", 1000);
            }
            Report(progress, 15, "Installing pip into Embeddable Python...");
            await RunPythonModuleAsync([getPip, "--no-warn-script-location"], progress, token, "Installing pip");
        }
        else
        {
            Report(progress, 15, "pip is already installed.");
        }
    }

    private static async Task EnsureUvAsync(IProgress<LocalAiProgress>? progress, CancellationToken token)
    {
        if (UvAlreadyPresent())
        {
            Report(progress, 16, "uv is already installed.");
            return;
        }

        var zip = Path.Combine(ToolsRoot(), "uv-x86_64-pc-windows-msvc.zip");
        try
        {
            if (!UvZipMatches(zip))
            {
                Report(progress, 15, "Downloading uv...");
                await DownloadAsync(UvZipUrl, zip, progress, token, 15, 16, "Downloading uv", 8_000_000);
            }
            if (!UvZipMatches(zip))
                throw new InvalidOperationException("uv download failed the SHA-256 check.");
            Directory.CreateDirectory(UvRoot());
            ZipFile.ExtractToDirectory(zip, UvRoot(), overwriteFiles: true);
            if (!UvAlreadyPresent())
            {
                var nested = Directory.GetFiles(UvRoot(), "uv.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (nested != null && !nested.Equals(UvExe(), StringComparison.OrdinalIgnoreCase))
                    File.Copy(nested, UvExe(), overwrite: true);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Report(progress, 16, "uv zip was unavailable, installing uv with pip. " + ex.Message);
            await RunPythonModuleAsync(["-m", "pip", "install", "--no-cache-dir", "uv"], progress, token, "Installing uv");
            var scripts = Path.Combine(PythonRoot(), "Scripts", "uv.exe");
            if (File.Exists(scripts))
            {
                Directory.CreateDirectory(UvRoot());
                File.Copy(scripts, UvExe(), overwrite: true);
            }
        }

        if (!UvAlreadyPresent())
            Report(progress, 16, "uv is not available. Package installs will use pip.");
        else
            Report(progress, 16, "uv is ready.");
    }

    private static async Task EnsureTorchAsync(IProgress<LocalAiProgress>? progress, CancellationToken token)
    {
        if (await TorchAlreadyPresentAsync(token))
        {
            Report(progress, 22, "PyTorch CUDA 12.8 is already installed.");
            return;
        }

        Report(progress, 16, "Installing PyTorch CUDA 12.8 for RTX 5060 Ti...");
        try
        {
            await InstallPackagesAsync(["torch", "torchvision"], progress, token, "Installing PyTorch CUDA 12.8", TorchIndexUrl);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Report(progress, 18, "uv PyTorch install failed, falling back to pip. " + ex.Message);
            await RunPythonModuleAsync(TorchInstallArgs().Split(' ', StringSplitOptions.RemoveEmptyEntries), progress, token, "Installing PyTorch CUDA 12.8");
        }
        if (!await TorchAlreadyPresentAsync(token))
            throw new InvalidOperationException("PyTorch CUDA 12.8 did not import after install. Retry the upload.");
        Report(progress, 22, "PyTorch CUDA 12.8 is installed.");
    }

    private static async Task EnsureShapePackagesAsync(IProgress<LocalAiProgress>? progress, CancellationToken token)
    {
        foreach (var banned in ForbiddenPackages)
        {
            if (ShapePackages.Contains(banned, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Shape setup must not install " + banned + ".");
        }

        if (await ShapePackagesAlreadyPresentAsync(token))
        {
            Report(progress, 28, "Hunyuan3D shape packages are already installed.");
            return;
        }

        Report(progress, 23, "Installing Hunyuan3D shape packages...");
        try
        {
            await InstallPackagesAsync(ShapePackages, progress, token, "Installing Hunyuan3D shape packages", indexUrl: null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Report(progress, 25, "uv package install failed, falling back to pip. " + ex.Message);
            var args = new List<string> { "-m", "pip", "install", "--upgrade" };
            args.AddRange(ShapePackages);
            await RunPythonModuleAsync(args, progress, token, "Installing Hunyuan3D shape packages");
        }
        if (!await ShapePackagesAlreadyPresentAsync(token))
            throw new InvalidOperationException("Hunyuan3D needs transformers==4.46.3, diffusers==0.31.0, and huggingface-hub==0.26.5. Retry the upload.");
        Report(progress, 28, "Hunyuan3D shape packages are installed.");
    }

    private static async Task EnsureHunyuanRepoAsync(IProgress<LocalAiProgress>? progress, CancellationToken token)
    {
        var marker = Path.Combine(RepoRoot(), "hy3dgen", "shapegen", "pipelines.py");
        if (HunyuanRepoAlreadyPresent())
        {
            Report(progress, 30, "Hunyuan3D Python sources are already on disk.");
            return;
        }

        var zip = Path.Combine(ToolsRoot(), "Hunyuan3D-2-main.zip");
        if (!ParallelHttpDownloader.FileLooksComplete(zip, 100_000))
        {
            Report(progress, 29, "Downloading Hunyuan3D-2 Python sources...");
            await DownloadAsync(HunyuanZipUrl, zip, progress, token, 29, 31, "Downloading Hunyuan3D-2 Python sources", 100_000);
        }
        else
        {
            Report(progress, 30, "Hunyuan3D-2 source zip is already downloaded.");
        }
        Report(progress, 31, "Extracting Hunyuan3D-2 without CUDA extension builds...");
        var unpack = Path.Combine(ToolsRoot(), "Hunyuan3D-2-unpack");
        if (Directory.Exists(unpack)) Directory.Delete(unpack, true);
        ZipFile.ExtractToDirectory(zip, unpack, overwriteFiles: true);
        var extracted = Directory.GetDirectories(unpack).FirstOrDefault()
            ?? throw new InvalidOperationException("Hunyuan3D-2 zip did not contain the source folder.");
        if (Directory.Exists(RepoRoot())) Directory.Delete(RepoRoot(), true);
        Directory.Move(extracted, RepoRoot());
        Directory.Delete(unpack, true);
        if (!File.Exists(marker))
            throw new InvalidOperationException("Hunyuan3D-2 sources extracted, but hy3dgen/shapegen is missing.");
        Report(progress, 32, "Hunyuan3D-2 sources are ready. CUDA rasterizer builds were skipped.");
    }

    private static async Task EnsureWeightsAsync(IProgress<LocalAiProgress>? progress, CancellationToken token, string mode)
    {
        Directory.CreateDirectory(WeightsRoot());
        Directory.CreateDirectory(HfHome());
        var files = WeightDownloadsForMode(mode);
        if (files.Any(file => file.Url.Contains(".ckpt", StringComparison.OrdinalIgnoreCase) || file.FileName.Contains(".ckpt", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Shape setup must never download .ckpt weight files.");

        if (WeightsAlreadyPresent(mode))
        {
            Report(progress, 35, IsPhotoMode(mode)
                ? "Hunyuan3D-2mini and turbo VAE weights are already downloaded."
                : "Hunyuan3D-2mv and turbo VAE weights are already downloaded.");
            return;
        }

        Report(progress, 32, IsPhotoMode(mode)
            ? "Downloading Hunyuan3D-2mini safetensors and the turbo VAE..."
            : "Downloading Hunyuan3D-2mv safetensors and the turbo VAE...");

        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            Directory.CreateDirectory(Path.GetDirectoryName(file.Dest)!);
            if (WeightFileReady(file.Dest, file.MinBytes))
            {
                Report(progress, 32 + (i + 1) * 3 / files.Count, file.Label.Replace("Downloading", "Already downloaded") + ".");
                continue;
            }

            var from = 32;
            var to = 35;
            var downloadProgress = new Progress<DownloadProgress>(update =>
            {
                var pct = update.Percent < 0 ? from : from + (int)((to - from) * ((i + update.Percent / 100.0) / files.Count));
                var line = update.TotalBytes > 1_000_000
                    ? ParallelHttpDownloader.FormatWeightLine(file.Label, update.ReceivedBytes, update.TotalBytes, update.MegabytesPerSecond)
                    : (string.IsNullOrWhiteSpace(update.Line) ? file.Label : update.Line);
                Report(progress, pct, line);
            });
            await ParallelHttpDownloader.DownloadAsync(file.Url, file.Dest, downloadProgress, token, file.Label, file.MinBytes);
            await TryDownloadOptionalConfigJsonAsync(file, token);
        }

        if (!WeightsAlreadyPresent(mode))
            throw new InvalidOperationException("Hunyuan3D safetensors weights are still missing after download. Retry the upload.");
        Report(progress, 35, "Hunyuan3D shape weights are ready.");
    }

    private static async Task TryDownloadOptionalConfigJsonAsync(WeightDownload file, CancellationToken token)
    {
        if (!file.FileName.Equals("config.yaml", StringComparison.OrdinalIgnoreCase)) return;
        var dest = Path.Combine(Path.GetDirectoryName(file.Dest)!, "config.json");
        if (WeightFileReady(dest, 2)) return;
        var url = "https://huggingface.co/tencent/" + file.Repo + "/resolve/main/" + file.Subfolder + "/config.json";
        try
        {
            await ParallelHttpDownloader.DownloadAsync(url, dest, null, token, "Downloading config.json", 2);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Subfolders ship config.yaml. config.json is optional.
        }
    }

    private static async Task<bool> ProbeReadyAsync(CancellationToken token)
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = PythonExe(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("import torch, hy3dgen.shapegen; print('OK', torch.__version__)");
            ApplyPythonEnv(start);
            using var proc = Process.Start(start);
            if (proc == null) return false;
            var output = await proc.StandardOutput.ReadToEndAsync(token);
            await proc.WaitForExitAsync(token);
            return proc.ExitCode == 0 && output.Contains("OK", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> PipReadyAsync(CancellationToken token)
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = PythonExe(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("-m");
            start.ArgumentList.Add("pip");
            start.ArgumentList.Add("--version");
            using var proc = Process.Start(start);
            if (proc == null) return false;
            await proc.WaitForExitAsync(token);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void EnableEmbeddableSite(string pythonDir)
    {
        var pth = Directory.GetFiles(pythonDir, "python*._pth").FirstOrDefault()
            ?? throw new InvalidOperationException("python311._pth was not found in the portable Python folder.");
        var lines = File.ReadAllLines(pth).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim() is "#import site" or "# import site")
                lines[i] = "import site";
        }
        if (!lines.Any(l => l.Trim() == "import site"))
            lines.Add("import site");
        if (!lines.Any(l => l.Replace('/', '\\').Contains("Lib\\site-packages", StringComparison.OrdinalIgnoreCase)))
            lines.Add("Lib\\site-packages");
        File.WriteAllLines(pth, lines);
        Directory.CreateDirectory(Path.Combine(pythonDir, "Lib", "site-packages"));
    }

    private static async Task RunPythonModuleAsync(IEnumerable<string> args, IProgress<LocalAiProgress>? progress, CancellationToken token, string step)
    {
        var start = new ProcessStartInfo
        {
            FileName = PythonExe(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var item in args)
            start.ArgumentList.Add(item);
        ApplyPythonEnv(start);
        await RunProcessAsync(start, progress, token, step);
    }

    private static async Task RunProcessAsync(ProcessStartInfo start, IProgress<LocalAiProgress>? progress, CancellationToken token, string step)
    {
        using var process = new Process { StartInfo = start };
        var tail = new Queue<string>();
        void Keep(string stream, string? data)
        {
            if (string.IsNullOrWhiteSpace(data)) return;
            lock (tail)
            {
                tail.Enqueue(data.Trim());
                while (tail.Count > 8) tail.Dequeue();
            }
            AppRunLogger.Write(step + " " + stream + " | " + data.Trim());
            if (IsNoisy(data)) return;
            Report(progress, -1, data.Trim());
        }
        process.OutputDataReceived += (_, e) => Keep("stdout", e.Data);
        process.ErrorDataReceived += (_, e) => Keep("stderr", e.Data);
        if (!process.Start())
            throw new InvalidOperationException(step + " failed: the process did not start.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
        if (process.ExitCode != 0)
        {
            string last;
            lock (tail) last = string.Join(" | ", tail.TakeLast(3));
            throw new InvalidOperationException(step + " failed. " + (string.IsNullOrWhiteSpace(last) ? "See the status line and retry." : last));
        }
    }

    private static async Task DownloadAsync(string url, string dest, IProgress<LocalAiProgress>? progress, CancellationToken token, int from, int to, string label, long minBytes)
    {
        var downloadProgress = new Progress<DownloadProgress>(update =>
        {
            var pct = update.Percent < 0 ? from : from + (int)((to - from) * update.Percent / 100.0);
            Report(progress, pct, string.IsNullOrWhiteSpace(update.Line) ? label : update.Line);
        });
        await ParallelHttpDownloader.DownloadAsync(url, dest, downloadProgress, token, label, minBytes);
    }

    private static async Task InstallPackagesAsync(IEnumerable<string> packages, IProgress<LocalAiProgress>? progress, CancellationToken token, string step, string? indexUrl)
    {
        if (UvAlreadyPresent())
        {
            var args = new List<string> { "pip", "install", "--python", PythonExe() };
            if (!string.IsNullOrWhiteSpace(indexUrl))
            {
                args.Add("--index-url");
                args.Add(indexUrl);
            }
            args.AddRange(packages);
            await RunUvAsync(args, progress, token, step);
            return;
        }

        var pip = new List<string> { "-m", "pip", "install", "--upgrade" };
        if (!string.IsNullOrWhiteSpace(indexUrl))
        {
            pip.Add("--index-url");
            pip.Add(indexUrl);
        }
        pip.AddRange(packages);
        await RunPythonModuleAsync(pip, progress, token, step);
    }

    private static async Task RunUvAsync(IEnumerable<string> args, IProgress<LocalAiProgress>? progress, CancellationToken token, string step)
    {
        var start = new ProcessStartInfo
        {
            FileName = UvExe(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var item in args)
            start.ArgumentList.Add(item);
        ApplyPythonEnv(start);
        await RunProcessAsync(start, progress, token, step);
    }

    private static async Task<bool> TorchAlreadyPresentAsync(CancellationToken token) =>
        await PythonPrintsOkAsync("import torch; print('OK', torch.__version__)", token);

    private static async Task<bool> ShapePackagesAlreadyPresentAsync(CancellationToken token) =>
        await PythonPrintsOkAsync(
            "import diffusers, transformers, huggingface_hub, hf_transfer, hf_xet, rembg, trimesh; "
            + "assert transformers.__version__ == '4.46.3', transformers.__version__; "
            + "assert diffusers.__version__ == '0.31.0', diffusers.__version__; "
            + "assert huggingface_hub.__version__ == '0.26.5', huggingface_hub.__version__; "
            + "print('OK')",
            token);

    private static async Task<bool> PythonPrintsOkAsync(string code, CancellationToken token)
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = PythonExe(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(code);
            ApplyPythonEnv(start);
            using var proc = Process.Start(start);
            if (proc == null) return false;
            var output = await proc.StandardOutput.ReadToEndAsync(token);
            await proc.WaitForExitAsync(token);
            return proc.ExitCode == 0 && output.Contains("OK", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static bool UvZipMatches(string zip)
    {
        if (!ParallelHttpDownloader.FileLooksComplete(zip, 8_000_000)) return false;
        try
        {
            return BlenderEngineService.Sha256File(zip).Equals(UvSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsNoisy(string data)
    {
        var text = data.Trim();
        return text.StartsWith("Requirement already satisfied", StringComparison.OrdinalIgnoreCase);
    }

    private static void Report(IProgress<LocalAiProgress>? progress, int percent, string line) =>
        progress?.Report(new LocalAiProgress { Percent = percent, Line = line });
}

public sealed record WeightDownload(string Label, string Url, string Dest, long MinBytes, string Repo, string Subfolder, string FileName);
