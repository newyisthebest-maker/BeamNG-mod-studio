// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.JBeam;

/// <summary>Finds a local BeamNG.drive install, user mods folder, and executable.</summary>
public static class BeamNGLocator
{
    public static string? FindModsFolder(string? custom = null)
    {
        if (!string.IsNullOrWhiteSpace(custom) && Directory.Exists(custom))
            return custom;

        foreach (var root in CandidateUserRoots())
        {
            if (!Directory.Exists(root)) continue;
            var versions = Directory.GetDirectories(root)
                .Select(path => new DirectoryInfo(path))
                .Where(dir => dir.Name.Length > 0 && char.IsDigit(dir.Name[0]))
                .OrderByDescending(dir => dir.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var version in versions)
            {
                var mods = Path.Combine(version.FullName, "mods");
                if (Directory.Exists(mods)) return mods;
                Directory.CreateDirectory(mods);
                return mods;
            }
            var direct = Path.Combine(root, "mods");
            if (Directory.Exists(direct)) return direct;
        }
        return null;
    }

    public static string? FindExecutable(string? custom = null)
    {
        if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            return custom;

        foreach (var path in CandidateExecutables())
        {
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static IEnumerable<string> CandidateUserRoots()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
            yield return Path.Combine(local, "BeamNG.drive");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            yield return Path.Combine(home, "AppData", "Local", "BeamNG.drive");
            yield return Path.Combine(home, ".local", "share", "BeamNG.drive");
        }
    }

    public static IEnumerable<string> CandidateExecutables()
    {
        var roots = new List<string>();
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(pf)) roots.Add(pf);
        if (!string.IsNullOrWhiteSpace(pf64)) roots.Add(pf64);
        roots.Add(@"C:\Program Files (x86)");
        roots.Add(@"C:\Program Files");
        roots.Add(@"D:\SteamLibrary");
        roots.Add(@"E:\SteamLibrary");
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            yield return Path.Combine(root, "Steam", "steamapps", "common", "BeamNG.drive", "BeamNG.drive.exe");
            yield return Path.Combine(root, "BeamNG.drive", "BeamNG.drive.exe");
        }
    }
}
