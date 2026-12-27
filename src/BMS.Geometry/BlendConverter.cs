// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using System.Text;

namespace BMS.Geometry;

/// <summary>Finds a local Blender install and converts a .blend or .fbx file to .glb.</summary>
public static class BlendConverter
{
    public static string? FindBlender()
    {
        var engine = BlenderEngineService.FindInstalledBlender();
        if (engine != null) return engine;
        var fromPath = FindOnPath();
        if (fromPath != null) return fromPath;

        var roots = new List<string>();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFiles))
            roots.Add(Path.Combine(programFiles, "Blender Foundation"));
        if (!string.IsNullOrWhiteSpace(programFilesX86))
            roots.Add(Path.Combine(programFilesX86, "Blender Foundation"));

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            var direct = Path.Combine(root, "Blender", "blender.exe");
            if (File.Exists(direct)) return direct;
            foreach (var dir in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var exe = Path.Combine(dir, "blender.exe");
                if (File.Exists(exe)) return exe;
            }
        }
        return null;
    }

    public static string ConvertToGlb(string blendPath, string? blenderPath = null)
    {
        if (!File.Exists(blendPath))
            throw new ImportException($"Blender file not found: {blendPath}");
        blenderPath ??= FindBlender();
        if (string.IsNullOrWhiteSpace(blenderPath) || !File.Exists(blenderPath))
        {
            throw new ImportException(
                "This is a raw .blend file. Install Blender, or export a .glb, .gltf, .obj, or .dae from Blender, then import that file. " +
                "The studio looks for blender.exe in Program Files\\Blender Foundation and on PATH.");
        }

        var output = Path.Combine(Path.GetTempPath(), "bms-" + Guid.NewGuid().ToString("N") + ".glb");
        var safeOut = output.Replace("\\", "\\\\").Replace("'", "\\'");
        var safeIn = blendPath.Replace("\\", "\\\\").Replace("'", "\\'");
        var ext = Path.GetExtension(blendPath).ToLowerInvariant();
        var importExpr = ext == ".fbx"
            ? "bpy.ops.import_scene.fbx(filepath=r'" + safeIn + "'); "
            : "";
        var expr = "import bpy; " + importExpr + "bpy.ops.export_scene.gltf(filepath=r'" + safeOut + "', export_format='GLB')";
        var start = new ProcessStartInfo
        {
            FileName = blenderPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("--background");
        start.ArgumentList.Add("--factory-startup");
        if (ext != ".fbx")
            start.ArgumentList.Add(blendPath);
        start.ArgumentList.Add("--python-expr");
        start.ArgumentList.Add(expr);

        using var process = Process.Start(start) ?? throw new ImportException("Could not start Blender.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(120_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* The conversion already failed. */ }
            throw new ImportException("Blender conversion timed out.");
        }
        if (process.ExitCode != 0 || !File.Exists(output))
        {
            var detail = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(stderr)) detail.Append(stderr.Trim());
            else if (!string.IsNullOrWhiteSpace(stdout)) detail.Append(stdout.Trim());
            throw new ImportException("Blender could not convert the .blend file. " + detail);
        }
        return output;
    }

    private static string? FindOnPath()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "blender.exe", "blender" })
            {
                var candidate = Path.Combine(dir.Trim(), name);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }
}
