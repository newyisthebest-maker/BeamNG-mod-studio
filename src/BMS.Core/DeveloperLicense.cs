// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Text.Json;

namespace BMS.Core;

/// <summary>
/// Local license foundation. Phase 1 is free and unrestricted: every modeling feature is available
/// with no account, key, subscription, or network check. The file records that grant for later phases.
/// </summary>
public sealed class DeveloperLicense
{
    public string Product { get; set; } = "BeamNG Mod Studio";
    public string Tier { get; set; } = "DeveloperUnrestricted";
    public string Holder { get; set; } = "Local developer";
    public bool AllFeaturesUnlocked { get; set; } = true;
    public bool RequiresSubscription { get; set; }
    public bool RequiresNetwork { get; set; }
    public bool IsFreeAndOpenSource { get; set; } = true;
    public string Statement { get; set; } =
        "BeamNG Mod Studio Phase 1 runs entirely on this computer. No account, subscription, license key, or network service is required. The developer unrestricted license is the default and only license, and every feature is unlocked.";

    public static string LicensePath => Path.Combine(AppSettings.SettingsDirectory, "license.json");

    public static DeveloperLicense LoadOrCreate()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.SettingsDirectory);
            if (File.Exists(LicensePath))
            {
                var loaded = JsonSerializer.Deserialize<DeveloperLicense>(File.ReadAllText(LicensePath), ProjectFile.Options);
                if (loaded != null)
                {
                    // The grant cannot be revoked by editing the file into a locked state.
                    loaded.AllFeaturesUnlocked = true;
                    loaded.RequiresSubscription = false;
                    loaded.RequiresNetwork = false;
                    loaded.Tier = "DeveloperUnrestricted";
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall through and rewrite a clean grant.
        }

        var created = new DeveloperLicense();
        try
        {
            Directory.CreateDirectory(AppSettings.SettingsDirectory);
            File.WriteAllText(LicensePath, JsonSerializer.Serialize(created, ProjectFile.Options));
        }
        catch
        {
            // A read-only profile still gets the in-memory unrestricted grant.
        }
        return created;
    }
}
