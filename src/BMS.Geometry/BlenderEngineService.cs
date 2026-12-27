// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace BMS.Geometry;

public sealed class BlenderProgress
{
    public string Line { get; set; } = "";
    public int Percent { get; set; } = -1;
}

/// <summary>
/// Finds or downloads portable Blender 4.5 LTS and runs silent background scripts.
/// Game folders are never written.
/// </summary>
public static class BlenderEngineService
{
    public const string PortableUrl = "https://download.blender.org/release/Blender4.5/blender-4.5.18-windows-x64.zip";
    public const string PortableSha256 = "a30713554b8fe83e92114d7792a75cbc5204333b6edd886852c82195572a6c34";
    public const string PortableVersion = "4.5.18";
    public static readonly string[] PortableMirrors =
    [
        "https://mirrors.ocf.berkeley.edu/blender/release/Blender4.5/blender-4.5.18-windows-x64.zip",
        "https://mirror.clarkson.edu/blender/release/Blender4.5/blender-4.5.18-windows-x64.zip",
        PortableUrl
    ];

    public static string ToolsRoot()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
        return Path.Combine(local, "BeamNGModStudio", "tools");
    }

    public static string BlenderRoot() => Path.Combine(ToolsRoot(), "blender");
    public static string ScriptRoot() => Path.Combine(ToolsRoot(), "scripts");

    public static bool IsSupportedVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        var parts = version.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor))
            return false;
        return major == 4 && minor >= 2 && minor <= 5;
    }

    public static string? FindInstalledBlender()
    {
        var portable = FindPortable();
        if (portable != null) return portable;

        foreach (var candidate in InstalledCandidates())
        {
            if (!File.Exists(candidate)) continue;
            var version = VersionFromPath(candidate) ?? ReadVersion(candidate);
            if (IsSupportedVersion(version)) return candidate;
        }
        return null;
    }

    public static async Task<string> EnsureBlenderAsync(IProgress<BlenderProgress>? progress, CancellationToken token)
    {
        var existing = FindInstalledBlender();
        if (existing != null)
        {
            progress?.Report(new BlenderProgress { Percent = 100, Line = "Using Blender at " + existing });
            return existing;
        }

        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("Portable Blender 4.5 LTS is installed on Windows. This computer has no Blender 4.2–4.5.");

        Directory.CreateDirectory(BlenderRoot());
        var zip = Path.Combine(ToolsRoot(), "blender-4.5.18-windows-x64.zip");
        if (ZipMatchesSha256(zip))
        {
            progress?.Report(new BlenderProgress { Percent = 70, Line = "Blender 4.5.18 zip is already downloaded." });
        }
        else
        {
            if (File.Exists(zip)) File.Delete(zip);
            progress?.Report(new BlenderProgress { Percent = 8, Line = "Downloading Blender 4.5.18..." });
            await DownloadBlenderZipAsync(zip, progress, token);
        }
        progress?.Report(new BlenderProgress { Percent = 72, Line = "Verifying Blender SHA-256..." });
        var hash = Sha256File(zip);
        if (!hash.Equals(PortableSha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(zip);
            throw new InvalidOperationException("Blender download failed the SHA-256 check.");
        }
        progress?.Report(new BlenderProgress { Percent = 82, Line = "Unpacking Blender 4.5.18..." });
        ZipFile.ExtractToDirectory(zip, BlenderRoot(), overwriteFiles: true);
        var exe = FindPortable() ?? throw new InvalidOperationException("Blender unpacked, but blender.exe was not found.");
        progress?.Report(new BlenderProgress { Percent = 100, Line = "Blender 4.5.18 LTS is ready." });
        return exe;
    }

    public static bool ZipMatchesSha256(string zip)
    {
        if (!File.Exists(zip) || new FileInfo(zip).Length < 50_000_000) return false;
        try
        {
            return Sha256File(zip).Equals(PortableSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static string ExtractScript(string fileName)
    {
        Directory.CreateDirectory(ScriptRoot());
        var dest = Path.Combine(ScriptRoot(), fileName);
        var assembly = typeof(BlenderEngineService).Assembly;
        var resource = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Missing embedded Blender script " + fileName);
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Could not open embedded script " + fileName);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var embedded = buffer.ToArray();
        var embeddedHash = Convert.ToHexString(SHA256.HashData(embedded)).ToLowerInvariant();
        if (File.Exists(dest))
        {
            var existingHash = Sha256File(dest);
            if (existingHash.Equals(embeddedHash, StringComparison.OrdinalIgnoreCase))
                return dest;
        }
        File.WriteAllBytes(dest, embedded);
        return dest;
    }

    public static IReadOnlyList<string> BackgroundArgs(string script, IEnumerable<string> scriptArgs)
    {
        var args = new List<string>
        {
            "--background",
            "--factory-startup",
            "--python-exit-code", "1",
            "--python", script,
            "--"
        };
        args.AddRange(scriptArgs);
        return args;
    }

    public static async Task<string> RunScriptAsync(string blenderExe, string script, IEnumerable<string> scriptArgs, IProgress<BlenderProgress>? progress, CancellationToken token)
    {
        var start = new ProcessStartInfo
        {
            FileName = blenderExe,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var item in BackgroundArgs(script, scriptArgs))
            start.ArgumentList.Add(item);

        using var process = new Process { StartInfo = start };
        var output = new StringWriter();
        process.OutputDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            output.WriteLine(e.Data);
            progress?.Report(new BlenderProgress { Line = e.Data });
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) output.WriteLine(e.Data);
        };
        if (!process.Start())
            throw new InvalidOperationException("Blender did not start.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(token);
        var text = output.ToString();
        if (process.ExitCode != 0)
            throw new InvalidOperationException("Blender script failed: " + text);
        return text;
    }

    public static void OpenBlend(string blenderExe, string blendPath)
    {
        if (!File.Exists(blendPath))
            throw new FileNotFoundException("No .blend file is saved for this project yet.", blendPath);
        Process.Start(new ProcessStartInfo
        {
            FileName = blenderExe,
            UseShellExecute = false,
            ArgumentList = { blendPath }
        });
    }

    public static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? FindPortable()
    {
        var root = BlenderRoot();
        if (!Directory.Exists(root)) return null;
        var direct = Path.Combine(root, "blender.exe");
        if (File.Exists(direct)) return direct;
        foreach (var dir in Directory.GetDirectories(root))
        {
            var exe = Path.Combine(dir, "blender.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    private static IEnumerable<string> InstalledCandidates()
    {
        var roots = new List<string>();
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(root))
                roots.Add(Path.Combine(root, "Blender Foundation"));
        }
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var exe = Path.Combine(dir, "blender.exe");
                if (File.Exists(exe)) yield return exe;
            }
        }
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var exe = Path.Combine(dir, OperatingSystem.IsWindows() ? "blender.exe" : "blender");
            if (File.Exists(exe)) yield return exe;
        }
    }

    private static string? VersionFromPath(string exe)
    {
        var dir = Path.GetFileName(Path.GetDirectoryName(exe) ?? "");
        var digits = new string(dir.Where(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        return digits.Contains('.') ? digits : null;
    }

    private static string? ReadVersion(string exe)
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("--version");
            using var process = Process.Start(start);
            if (process == null) return null;
            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit(8000);
            var line = text.Split('\n').FirstOrDefault() ?? "";
            var token = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault();
            return token;
        }
        catch
        {
            return null;
        }
    }

    private static async Task DownloadBlenderZipAsync(string dest, IProgress<BlenderProgress>? progress, CancellationToken token)
    {
        var ordered = PortableMirrors.ToList();
        try
        {
            var fastest = await ParallelHttpDownloader.PickFastestUrlAsync(PortableMirrors, token);
            ordered.Remove(fastest);
            ordered.Insert(0, fastest);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Probe failures still fall through to the ordered mirror list.
        }

        Exception? last = null;
        foreach (var url in ordered)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var downloadProgress = new Progress<DownloadProgress>(update =>
                {
                    var pct = update.Percent < 0 ? 8 : 8 + (int)(60 * update.Percent / 100.0);
                    progress?.Report(new BlenderProgress { Percent = pct, Line = update.Line });
                });
                await ParallelHttpDownloader.DownloadAsync(url, dest, downloadProgress, token, "Downloading Blender 4.5.18", 50_000_000);
                var hash = Sha256File(dest);
                if (hash.Equals(PortableSha256, StringComparison.OrdinalIgnoreCase))
                    return;
                File.Delete(dest);
                last = new InvalidOperationException("Blender mirror failed the SHA-256 check: " + url);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                if (File.Exists(dest)) File.Delete(dest);
            }
        }

        throw new InvalidOperationException("Blender 4.5.18 download failed on every mirror. " + (last?.Message ?? ""));
    }

    private static string Trim(string text)
    {
        text = text.Trim();
        return text.Length <= 600 ? text : text[^600..];
    }
}
