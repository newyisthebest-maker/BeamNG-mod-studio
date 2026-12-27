// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Geometry;

/// <summary>Runtime hook for fixtures extracted from the user's local BeamNG.drive install.</summary>
public static class BeamNGLiveParts
{
    public static Func<string, List<AssetPart>?>? Loader { get; set; }

    public static bool IsLiveFile(string file) =>
        file.StartsWith("beamng:", StringComparison.OrdinalIgnoreCase);

    public static bool Available(string file) =>
        IsLiveFile(file) && Loader != null;

    public static List<AssetPart> Load(string file)
    {
        var parts = Loader?.Invoke(file);
        if (parts == null || parts.Count == 0)
            throw new InvalidOperationException("BeamNG fixture " + file + " is not available from the local install.");
        return parts;
    }
}
