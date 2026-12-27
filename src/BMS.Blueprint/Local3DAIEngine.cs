// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;

namespace BMS.Blueprint;

public sealed class Local3DHardware
{
    public bool PythonFound { get; set; }
    public string PythonPath { get; set; } = "";
    public string GpuName { get; set; } = "CPU Mode";
    public string Vram { get; set; } = "";
    public bool Cuda { get; set; }
    public bool Installed { get; set; }
    public string Root { get; set; } = "";
}

public sealed class Local3DProgress
{
    public string Line { get; set; } = "";
    public int Percent { get; set; } = -1;
    public bool Milestone { get; set; }
}

/// <summary>Runs the bundled free local TripoSR / Hunyuan3D helper. No API keys.</summary>
public static class Local3DAIEngine
{
    private const string EmbedPythonUrl = "https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip";
    private const string GetPipUrl = "https://bootstrap.pypa.io/get-pip.py";
    private static readonly HttpClient Http = CreateHttp();

    public static string RootFolder()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
        return Path.Combine(local, "BeamNGModStudio", "local3d");
    }

    public static string EnginePython()
    {
        var venv = VenvPython();
        if (File.Exists(venv)) return venv;
        return PortablePythonExe() ?? venv;
    }

    public static string VenvPython()
    {
        var root = RootFolder();
        var windows = Path.Combine(root, "venv", "Scripts", "python.exe");
        if (File.Exists(windows)) return windows;
        var unix = Path.Combine(root, "venv", "bin", "python");
        return File.Exists(unix) ? unix : windows;
    }

    public static string EnsureScript()
    {
        var root = RootFolder();
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "local_3d_gen.py");
        var assembly = typeof(Local3DAIEngine).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("local_3d_gen.py", StringComparison.OrdinalIgnoreCase));
        if (name == null)
            throw new InvalidOperationException("The local 3D AI helper script is missing from this build.");
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("The local 3D AI helper script could not be opened.");
        using (var file = File.Create(path))
            stream.CopyTo(file);
        return path;
    }

    public static Local3DHardware Detect()
    {
        var info = new Local3DHardware { Root = RootFolder() };
        info.PythonPath = FindSystemPython() ?? PortablePythonExe() ?? "";
        info.PythonFound = info.PythonPath.Length > 0 || File.Exists(EnginePython());
        info.Installed = File.Exists(Path.Combine(info.Root, "installed.flag")) && File.Exists(EnginePython());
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
            if (proc != null)
            {
                var line = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit(4000);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    var parts = line.Split(',');
                    info.GpuName = parts[0].Trim() + " (CUDA)";
                    info.Cuda = true;
                    if (parts.Length > 1) info.Vram = parts[1].Trim();
                }
            }
        }
        catch
        {
            info.GpuName = "CPU Mode";
            info.Cuda = false;
        }
        if (!info.Cuda) info.GpuName = "CPU Mode";
        return info;
    }

    public static async Task InstallAsync(bool hunyuan, IProgress<Local3DProgress>? progress, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(RootFolder());
        EnsureScript();
        Milestone(progress, 2, "Preparing free local 3D AI...");
        string python;
        try
        {
            python = await EnsureEnginePythonAsync(progress, cancel);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw Fail(CurrentStep(ex, "Preparing Python"), ex);
        }

        Milestone(progress, 16, "Installing local 3D AI packages...");
        var script = EnsureScript();
        var args = $"\"{script}\" install --root \"{RootFolder()}\"" + (hunyuan ? " --hunyuan" : "");
        try
        {
            await RunPythonAsync(python, args, "Installing local 3D AI packages", progress, cancel);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw Fail("Installing local 3D AI packages", ex);
        }

        if (!File.Exists(Path.Combine(RootFolder(), "installed.flag")))
            throw new InvalidOperationException("Setup failed during: Finishing install — installed.flag was not written.");
        await RepairAsync(python, progress, cancel);
        Milestone(progress, 100, "Local 3D AI is ready.");
    }

    public static async Task ReinstallAsync(bool hunyuan, IProgress<Local3DProgress>? progress, CancellationToken cancel = default)
    {
        var flag = Path.Combine(RootFolder(), "installed.flag");
        if (File.Exists(flag)) File.Delete(flag);
        TryDelete(ReadyFlagPath());
        var venv = Path.Combine(RootFolder(), "venv");
        if (Directory.Exists(venv))
        {
            Milestone(progress, 1, "Removing the previous local 3D AI environment...");
            Directory.Delete(venv, true);
        }
        await InstallAsync(hunyuan, progress, cancel);
    }

    public static async Task RepairAsync(string python, IProgress<Local3DProgress>? progress, CancellationToken cancel = default)
    {
        if (File.Exists(ReadyFlagPath())) return;

        Milestone(progress, 2, "Checking local 3D AI packages...");
        var transformersBad = !TransformersCompatible(python, out _);
        var needsBlackwell = IsRtx50Series() && !TorchHasArch(python, "sm_120", out _);
        if (!transformersBad && !needsBlackwell)
        {
            WriteReadyFlag();
            return;
        }

        if (needsBlackwell)
        {
            Milestone(progress, 4, "Updating PyTorch for RTX 50-series CUDA...");
            try
            {
                await RunPythonAsync(python, "-m pip install --upgrade --index-url https://download.pytorch.org/whl/cu128 torch torchvision", "Updating PyTorch CUDA 12.8", progress, cancel);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw Fail("Updating PyTorch CUDA 12.8", ex);
            }
        }

        if (transformersBad || needsBlackwell)
        {
            Milestone(progress, 8, "Repairing transformers 4.46.3 for TripoSR...");
            try
            {
                await RunPythonAsync(python, "-m pip install --upgrade --force-reinstall \"transformers==4.46.3\" \"tokenizers>=0.20.0,<0.21.0\" \"huggingface-hub>=0.24.0,<1.0.0\" \"safetensors>=0.4.3\"", "Repairing transformers", progress, cancel);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw Fail("Repairing transformers", ex);
            }
        }

        if (!TransformersCompatible(python, out var transformersError))
            throw new InvalidOperationException("Setup failed during: Repairing transformers — transformers 4.46.3 still does not import. " + transformersError);
        if (needsBlackwell && !TorchHasArch(python, "sm_120", out var torchError))
            throw new InvalidOperationException("Setup failed during: Updating PyTorch CUDA 12.8 — this PyTorch build still lacks sm_120. " + torchError);
        WriteReadyFlag();
        Milestone(progress, 10, "Local 3D AI packages repaired.");
    }

    private static string ReadyFlagPath() => Path.Combine(RootFolder(), "env_ready_cu128_v3.flag");

    private static void WriteReadyFlag()
    {
        Directory.CreateDirectory(RootFolder());
        File.WriteAllText(ReadyFlagPath(), "transformers==4.46.3\ncu128\n");
    }

    public static async Task<string> GenerateAsync(string imagePath, bool hunyuan, IProgress<Local3DProgress>? progress, CancellationToken cancel = default, string mode = "auto")
    {
        if (!Detect().Installed)
            throw new InvalidOperationException("Local 3D AI is not installed yet.");
        var python = EnginePython();
        if (!File.Exists(python))
            throw new InvalidOperationException("Local 3D AI Python was not found. Click Reinstall.");
        await RepairAsync(python, progress, cancel);
        var script = EnsureScript();
        var output = Path.Combine(RootFolder(), "output.glb");
        if (File.Exists(output)) File.Delete(output);
        var sidecar = Path.ChangeExtension(output, ".wheels.json");
        if (File.Exists(sidecar)) File.Delete(sidecar);
        var safeMode = mode is "blueprint" or "photo" ? mode : "auto";
        var args = $"\"{script}\" generate --root \"{RootFolder()}\" --image \"{imagePath}\" --out \"{output}\" --mode {safeMode}" + (hunyuan ? " --hunyuan" : "");
        await RunPythonAsync(python, args, "Generating 3D model", progress, cancel);
        if (!File.Exists(output))
            throw new InvalidOperationException("The local 3D AI did not write output.glb.");
        return output;
    }

    private static async Task<string> EnsureEnginePythonAsync(IProgress<Local3DProgress>? progress, CancellationToken cancel)
    {
        Milestone(progress, 4, "Looking for Python 3.10–3.12...");
        var system = FindSystemPython();
        if (system != null)
        {
            Milestone(progress, 8, "Using installed Python.");
            await EnsureVenvAsync(system, progress, cancel);
            var venv = VenvPython();
            if (!File.Exists(venv))
                throw new InvalidOperationException("Could not create the local 3D AI virtual environment.");
            return venv;
        }

        var portable = PortablePythonExe();
        if (portable != null && PipReady(portable))
        {
            Milestone(progress, 10, "Using portable Python already on this PC.");
            return portable;
        }

        await EnsureEmbeddablePythonAsync(progress, cancel);
        portable = PortablePythonExe();
        if (portable == null || !PipReady(portable))
            throw new InvalidOperationException("Portable Python is present, but pip is not ready.");
        return portable;
    }

    private static async Task EnsureEmbeddablePythonAsync(IProgress<Local3DProgress>? progress, CancellationToken cancel)
    {
        var zipPath = Path.Combine(RootFolder(), "python-3.11.9-embed-amd64.zip");
        if (IsValidEmbedZip(zipPath))
        {
            Milestone(progress, 6, "Portable Python zip already downloaded.");
        }
        else
        {
            Milestone(progress, 5, "Starting portable Python download...");
            try
            {
                await DownloadAsync(EmbedPythonUrl, zipPath, "Downloading portable Python", progress, cancel);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw Fail("Downloading portable Python", ex);
            }
            var mb = Math.Max(1, new FileInfo(zipPath).Length / (1024 * 1024));
            Milestone(progress, 9, "Portable Python downloaded (" + mb + " MB).");
        }

        var dest = Path.Combine(RootFolder(), "python");
        Milestone(progress, 10, "Extracting portable Python...");
        try
        {
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            Directory.CreateDirectory(dest);
            ZipFile.ExtractToDirectory(zipPath, dest, overwriteFiles: true);
            EnableEmbeddableSite(dest);
        }
        catch (Exception ex)
        {
            throw Fail("Extracting portable Python", ex);
        }

        var python = PortablePythonExe() ?? throw new InvalidOperationException("Setup failed during: Extracting portable Python — python.exe was not found.");
        var getPip = Path.Combine(RootFolder(), "get-pip.py");
        if (!File.Exists(getPip) || new FileInfo(getPip).Length < 1000)
        {
            Milestone(progress, 12, "Downloading pip bootstrap...");
            try
            {
                await DownloadAsync(GetPipUrl, getPip, "Downloading pip bootstrap", progress, cancel);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw Fail("Downloading pip bootstrap", ex);
            }
        }

        Milestone(progress, 14, "Installing pip into portable Python...");
        try
        {
            await RunPythonAsync(python, $"\"{getPip}\" --no-warn-script-location", "Installing pip", progress, cancel);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw Fail("Installing pip", ex);
        }
    }

    private static void EnableEmbeddableSite(string pythonDir)
    {
        var pth = Directory.GetFiles(pythonDir, "python*._pth").FirstOrDefault()
            ?? throw new InvalidOperationException("python._pth was not found in the portable Python folder.");
        var lines = File.ReadAllLines(pth).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim() == "#import site" || lines[i].Trim() == "# import site")
                lines[i] = "import site";
        }
        if (!lines.Any(l => l.Trim() == "import site"))
            lines.Add("import site");
        if (!lines.Any(l => l.Replace('/', '\\').Contains("Lib\\site-packages", StringComparison.OrdinalIgnoreCase)))
            lines.Add("Lib\\site-packages");
        File.WriteAllLines(pth, lines);
        Directory.CreateDirectory(Path.Combine(pythonDir, "Lib", "site-packages"));
    }

    private static async Task EnsureVenvAsync(string basePython, IProgress<Local3DProgress>? progress, CancellationToken cancel)
    {
        var python = VenvPython();
        if (File.Exists(python)) return;
        Milestone(progress, 12, "Creating a clean virtual environment...");
        var venv = Path.Combine(RootFolder(), "venv");
        try
        {
            await RunPythonAsync(basePython, $"-m venv \"{venv}\"", "Creating virtual environment", progress, cancel);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw Fail("Creating virtual environment", ex);
        }
        if (!File.Exists(VenvPython()))
            throw new InvalidOperationException("Setup failed during: Creating virtual environment — venv Python was not created.");
    }

    private static async Task RunPythonAsync(string python, string args, string step, IProgress<Local3DProgress>? progress, CancellationToken cancel)
    {
        var psi = new ProcessStartInfo
        {
            FileName = python,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var tail = new Queue<string>();
        void Keep(string? data)
        {
            if (string.IsNullOrWhiteSpace(data)) return;
            lock (tail)
            {
                tail.Enqueue(data);
                while (tail.Count > 12) tail.Dequeue();
            }
            HandleLine(data, progress);
        }
        proc.OutputDataReceived += (_, e) => Keep(e.Data);
        proc.ErrorDataReceived += (_, e) => Keep(e.Data);
        if (!proc.Start())
            throw new InvalidOperationException("Could not start Python.");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        try
        {
            await proc.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            TryKill(proc);
            throw;
        }
        if (proc.ExitCode != 0)
        {
            string last;
            lock (tail) last = string.Join(" | ", tail.TakeLast(3));
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(last) ? step + " failed." : last);
        }
    }

    private static void HandleLine(string data, IProgress<Local3DProgress>? progress)
    {
        if (data.StartsWith("PROGRESS ", StringComparison.Ordinal) && int.TryParse(data[9..], out var pct))
        {
            progress?.Report(new Local3DProgress { Percent = Math.Clamp(pct, 0, 100) });
            return;
        }
        if (data.StartsWith("STATUS ", StringComparison.Ordinal))
        {
            Milestone(progress, -1, data[7..]);
            return;
        }
        if (IsNoisyPackageLine(data)) return;
        progress?.Report(new Local3DProgress { Line = data, Milestone = false });
    }

    private static bool IsNoisyPackageLine(string data)
    {
        var text = data.Trim();
        return text.StartsWith("Downloading ", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("━", StringComparison.Ordinal)
            || text.Contains("KB/s", StringComparison.OrdinalIgnoreCase)
            || text.Contains("MB/s", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("Requirement already satisfied", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TransformersCompatible(string python, out string error)
    {
        var ok = RunPythonCapture(python,
            "-c \"import transformers, torch; assert transformers.__version__ == '4.46.3', transformers.__version__; from transformers import ViTModel, AutoImageProcessor; print('OK', transformers.__version__, torch.__version__)\"",
            out var stdout, out var stderr);
        error = FirstPythonError(stdout, stderr);
        return ok && stdout.StartsWith("OK 4.46.3", StringComparison.Ordinal);
    }

    private static bool TorchHasArch(string python, string arch, out string error)
    {
        var ok = RunPythonCapture(python, "-c \"import torch; print(','.join(torch.cuda.get_arch_list()))\"", out var stdout, out var stderr);
        error = FirstPythonError(stdout, stderr);
        if (!ok) return false;
        return stdout.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(item => item.Equals(arch, StringComparison.OrdinalIgnoreCase));
    }

    private static string FirstPythonError(string stdout, string stderr)
    {
        var text = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        if (string.IsNullOrWhiteSpace(text)) return "Python probe returned no output.";
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        return lines.Length == 0 ? text.Trim() : lines[^1].Trim();
    }

    private static bool IsRtx50Series()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=name --format=csv,noheader",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            var name = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(4000))
            {
                TryKill(proc);
                return false;
            }
            if (name.Contains("RTX 50", StringComparison.OrdinalIgnoreCase)
                || name.Contains("RTX50", StringComparison.OrdinalIgnoreCase))
                return true;
            return HasBlackwellComputeCap();
        }
        catch
        {
            return false;
        }
    }

    private static bool HasBlackwellComputeCap()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=compute_cap --format=csv,noheader",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            var text = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(4000))
            {
                TryKill(proc);
                return false;
            }
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var cap = line.Trim();
                if (cap.StartsWith("12.", StringComparison.Ordinal) || cap == "12")
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool RunPythonCapture(string python, string args, out string stdout, out string stderr)
    {
        stdout = "";
        stderr = "";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = python,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null)
            {
                stderr = "Could not start Python.";
                return false;
            }
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(30000))
            {
                TryKill(proc);
                stderr = "Python probe timed out.";
                return false;
            }
            stdout = stdoutTask.GetAwaiter().GetResult().Trim();
            stderr = stderrTask.GetAwaiter().GetResult().Trim();
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            stderr = ex.Message;
            return false;
        }
    }

    private static string? FindSystemPython()
    {
        foreach (var probe in new (string File, string Args)[]
        {
            ("py", "-3.11 -c \"import sys; print(sys.executable); print(sys.version.split()[0])\""),
            ("py", "-3.10 -c \"import sys; print(sys.executable); print(sys.version.split()[0])\""),
            ("py", "-3.12 -c \"import sys; print(sys.executable); print(sys.version.split()[0])\""),
            ("python", "-c \"import sys; print(sys.executable); print(sys.version.split()[0])\""),
            ("python3", "-c \"import sys; print(sys.executable); print(sys.version.split()[0])\"")
        })
        {
            var path = ProbePython(probe.File, probe.Args);
            if (path != null) return path;
        }
        return null;
    }

    private static string? ProbePython(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = file,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            var text = proc.StandardOutput.ReadToEnd().Trim();
            if (!proc.WaitForExit(4000))
            {
                TryKill(proc);
                return null;
            }
            if (proc.ExitCode != 0 || text.Length == 0) return null;
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return null;
            var exe = lines[0].Trim();
            var version = lines.Length > 1 ? lines[1].Trim() : "";
            if (!IsSupportedVersion(version)) return null;
            if (exe.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) return null;
            return File.Exists(exe) ? exe : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSupportedVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        var parts = version.Split('.');
        if (parts.Length < 2) return false;
        if (!int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor)) return false;
        return major == 3 && minor is >= 10 and <= 12;
    }

    private static string? PortablePythonExe()
    {
        var root = Path.Combine(RootFolder(), "python");
        var exe = Path.Combine(root, "python.exe");
        return File.Exists(exe) ? exe : null;
    }

    private static bool PipReady(string python)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = python,
                Arguments = "-m pip --version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            if (!proc.WaitForExit(8000))
            {
                TryKill(proc);
                return false;
            }
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsValidEmbedZip(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length < 1_000_000) return false;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.GetEntry("python.exe") != null;
        }
        catch
        {
            return false;
        }
    }

    private static async Task DownloadAsync(string url, string dest, string step, IProgress<Local3DProgress>? progress, CancellationToken cancel)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            var part = dest + ".part";
            try
            {
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? 0;
                await using var input = await response.Content.ReadAsStreamAsync(cancel);
                await using (var output = File.Create(part))
                {
                    var buffer = new byte[64 * 1024];
                    long read = 0;
                    var clock = Stopwatch.StartNew();
                    int n;
                    while ((n = await input.ReadAsync(buffer, cancel)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, n), cancel);
                        read += n;
                        if (clock.ElapsedMilliseconds < 250 && (total <= 0 || read < total)) continue;
                        clock.Restart();
                        var pct = total > 0 ? 5 + (int)(4 * read / Math.Max(1, total)) : 6;
                        var label = total > 0
                            ? $"{step}... {read / (1024 * 1024)} / {Math.Max(1, total / (1024 * 1024))} MB"
                            : $"{step}... {read / (1024 * 1024)} MB";
                        progress?.Report(new Local3DProgress { Percent = pct, Line = label, Milestone = false });
                    }
                }
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(part, dest);
                return;
            }
            catch (OperationCanceledException)
            {
                TryDelete(part);
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                TryDelete(part);
                if (attempt == 3) break;
                Milestone(progress, -1, step + " failed, retrying (" + attempt + "/3)...");
                await Task.Delay(1000 * attempt, cancel);
            }
        }
        throw Fail(step, last ?? new InvalidOperationException("Download failed."));
    }

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BeamNGModStudio", "1.0"));
        return http;
    }

    private static void Milestone(IProgress<Local3DProgress>? progress, int percent, string line) =>
        progress?.Report(new Local3DProgress { Percent = percent, Line = line, Milestone = true });

    private static InvalidOperationException Fail(string step, Exception ex)
    {
        if (ex is InvalidOperationException && ex.Message.StartsWith("Setup failed during:", StringComparison.Ordinal))
            return (InvalidOperationException)ex;
        return new InvalidOperationException("Setup failed during: " + step + " — " + ex.Message, ex);
    }

    private static string CurrentStep(Exception ex, string fallback) =>
        ex.Message.StartsWith("Setup failed during:", StringComparison.Ordinal) ? fallback : fallback;

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited) proc.Kill(entireProcessTree: true);
        }
        catch
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
        }
    }
}
