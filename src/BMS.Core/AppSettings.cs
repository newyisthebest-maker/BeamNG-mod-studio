// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Text.Json;

namespace BMS.Core;

/// <summary>Per-user studio settings stored under the roaming application-data folder.</summary>
public sealed class AppSettings
{
    public StudioMode Mode { get; set; } = StudioMode.Beginner;
    public int AutosaveSeconds { get; set; } = 45;
    public bool ShowGrid { get; set; } = true;
    public bool ShowAxes { get; set; } = true;
    public double DefaultExtrudeDepth { get; set; } = 0.4;
    public string? LastProjectDirectory { get; set; }
    /// <summary>False until the first-launch walkthrough is finished or skipped.</summary>
    public bool HasCompletedTutorial { get; set; }
    /// <summary>Optional BeamNG.drive install or content/vehicles folder chosen by the user.</summary>
    public string? BeamNGInstallFolder { get; set; }
    /// <summary>When true, BeamNG starter cars keep hidden undercarriage and mechanical meshes.</summary>
    public bool IncludeMechanicalMeshes { get; set; }

    public static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BeamNGModStudio");

    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    private static string LegacyDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeamNGModStudio");

    public static AppSettings Load()
    {
        try
        {
            MigrateLegacySettings();
            if (!File.Exists(SettingsPath)) return new AppSettings();
            var json = File.ReadAllText(SettingsPath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, ProjectFile.Options);
            if (loaded == null) return new AppSettings();
            // Builds before the walkthrough saved Advanced as the default. The first launch of
            // this patch opens in Beginner so the simpler layout is what a new session sees.
            if (!json.Contains("HasCompletedTutorial", StringComparison.Ordinal) && !loaded.HasCompletedTutorial)
                loaded.Mode = StudioMode.Beginner;
            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(SettingsDirectory);
        AutosaveSeconds = Math.Clamp(AutosaveSeconds, 10, 600);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, ProjectFile.Options));
    }

    private static void MigrateLegacySettings()
    {
        if (File.Exists(SettingsPath) || !Directory.Exists(LegacyDirectory)) return;
        Directory.CreateDirectory(SettingsDirectory);
        foreach (var name in new[] { "settings.json", "license.json" })
        {
            var source = Path.Combine(LegacyDirectory, name);
            var dest = Path.Combine(SettingsDirectory, name);
            if (File.Exists(source) && !File.Exists(dest))
                File.Copy(source, dest);
        }
    }
}
