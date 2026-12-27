// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Components;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;

namespace BMS.App;

public sealed class BeamNGFixtureEntry
{
    public FixtureDef Def { get; set; } = new();
    public string ZipPath { get; set; } = "";
    public string DaeEntry { get; set; } = "";
    public string NodeName { get; set; } = "";
}

/// <summary>Indexes and extracts real BeamNG fixtures from the user's local install.</summary>
public static class BeamNGFixtureIndex
{
    private static readonly object Gate = new();
    private static List<BeamNGFixtureEntry> _entries = new();
    private static bool _indexing;
    public static event Action? Changed;

    public static bool Ready
    {
        get { lock (Gate) return _entries.Count > 0; }
    }

    public static bool Indexing
    {
        get { lock (Gate) return _indexing; }
    }

    /// <summary>Blocks until the local BeamNG fixture index finishes or the timeout elapses.</summary>
    public static bool WaitUntilReady(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (Ready) return true;
            if (!Indexing && !Ready) return false;
            Thread.Sleep(120);
        }
        return Ready;
    }

    public static IReadOnlyList<FixtureDef> All
    {
        get { lock (Gate) return _entries.Select(e => e.Def).ToList(); }
    }

    public static FixtureDef? Find(string id)
    {
        lock (Gate)
            return _entries.FirstOrDefault(e => e.Def.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Def;
    }

    public static IEnumerable<FixtureDef> InTab(string tab)
    {
        lock (Gate)
            return _entries.Where(e => e.Def.CategoryTab == tab).Select(e => e.Def).ToList();
    }

    public static void Start(string? customRoot)
    {
        lock (Gate)
        {
            if (_indexing) return;
            _indexing = true;
        }
        BeamNGLiveParts.Loader = LoadParts;
        Task.Run(() =>
        {
            try { Index(customRoot); }
            finally
            {
                lock (Gate) _indexing = false;
                Changed?.Invoke();
            }
        });
    }

    public static List<AssetPart>? LoadParts(string file)
    {
        var id = file.StartsWith("beamng:", StringComparison.OrdinalIgnoreCase) ? file[7..] : file;
        if (BeamNGMeshCache.TryLoadFixture(id, out var cached))
            return ToAssetParts(cached);

        BeamNGFixtureEntry? entry;
        lock (Gate) entry = _entries.FirstOrDefault(e => e.Def.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;

        var vehicleKey = BeamNGMeshCache.KeyFor(entry.ZipPath, "dae_" + Path.GetFileNameWithoutExtension(entry.DaeEntry));
        if (!BeamNGMeshCache.TryLoad(vehicleKey, out var parts))
        {
            parts = BeamNGStudioLoader.ParseDae(entry.ZipPath, entry.DaeEntry);
            BeamNGMeshCache.Save(vehicleKey, parts);
        }

        var extracted = ExtractFixture(parts, entry);
        if (extracted == null || extracted.Count == 0) return null;
        BeamNGMeshCache.SaveFixture(id, extracted);
        return ToAssetParts(extracted);
    }

    private static void Index(string? customRoot)
    {
        var found = new List<BeamNGFixtureEntry>();
        var cars = BeamNGVehicleCatalog.ListInstalledCars(customRoot, includeProps: false, readPreview: false);
        foreach (var car in cars)
            AddFromDae(found, car.ZipPath, car.DaeEntry, car.DisplayName, car.Id);

        var common = BeamNGVehicleCatalog.FindCommonZip(customRoot);
        if (common != null)
        {
            foreach (var dae in BeamNGVehicleCatalog.ListDaeEntries(common))
            {
                var path = dae.Replace('\\', '/');
                if (path.Contains("wheels", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("tires", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("police", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("steelwheel", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("offroadwheel", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("kodaira", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("generic_wheels", StringComparison.OrdinalIgnoreCase))
                    AddFromDae(found, common, dae, "BeamNG Common", "common");
            }
        }

        var validated = new List<BeamNGFixtureEntry>();
        foreach (var group in found.GroupBy(e => e.ZipPath + "|" + e.DaeEntry))
        {
            var sample = group.First();
            List<CachedBeamNGPart> parts;
            try
            {
                var vehicleKey = BeamNGMeshCache.KeyFor(sample.ZipPath, "dae_" + Path.GetFileNameWithoutExtension(sample.DaeEntry));
                if (!BeamNGMeshCache.TryLoad(vehicleKey, out parts))
                {
                    parts = BeamNGStudioLoader.ParseDae(sample.ZipPath, sample.DaeEntry);
                    BeamNGMeshCache.Save(vehicleKey, parts);
                }
            }
            catch
            {
                continue;
            }

            foreach (var entry in group)
            {
                var extracted = ExtractFixture(parts, entry);
                if (extracted == null || extracted.Count == 0) continue;
                BeamNGMeshCache.SaveFixture(entry.Def.Id, extracted);
                validated.Add(entry);
            }
        }

        lock (Gate) _entries = validated;
    }

    private static List<CachedBeamNGPart>? ExtractFixture(List<CachedBeamNGPart> parts, BeamNGFixtureEntry entry)
    {
        var match = parts.Where(p => p.Mesh.TriangleCount > 0 && (
            p.Name.Equals(entry.NodeName, StringComparison.OrdinalIgnoreCase)
            || p.Name.StartsWith(entry.NodeName, StringComparison.OrdinalIgnoreCase))).ToList();
        if (match.Count == 0)
            match = parts.Where(p => p.Mesh.TriangleCount > 0 && p.Name.Contains(entry.NodeName, StringComparison.OrdinalIgnoreCase)).Take(4).ToList();
        if (match.Count == 0) return null;

        var extracted = new List<CachedBeamNGPart>();
        foreach (var part in match)
        {
            var mesh = part.Mesh.Clone();
            if (mesh.TriangleCount == 0) continue;
            BeamNGMeshCache.NormalizeFixture(mesh, entry.Def.OutwardY, entry.Def.Wheel);
            extracted.Add(new CachedBeamNGPart
            {
                Name = part.Name,
                Material = part.Material,
                Surface = part.Surface,
                Mesh = mesh
            });
        }
        return extracted.Count == 0 ? null : extracted;
    }

    private static void AddFromDae(List<BeamNGFixtureEntry> found, string zipPath, string daeEntry, string vehicleName, string vehicleId)
    {
        foreach (var node in BeamNGVehicleCatalog.ScanNodeNames(zipPath, daeEntry))
        {
            var tab = BeamNGStockFilter.FixtureTab(node);
            if (tab == null) continue;
            var id = "beamng_" + vehicleId + "_" + Sanitize(node);
            if (found.Any(e => e.Def.Id == id)) continue;
            var wheel = tab == "Wheels";
            found.Add(new BeamNGFixtureEntry
            {
                ZipPath = zipPath,
                DaeEntry = daeEntry,
                NodeName = node,
                Def = new FixtureDef
                {
                    Id = id,
                    File = "beamng:" + id,
                    Label = vehicleName + " · " + Pretty(node),
                    CategoryTab = tab,
                    Category = CategoryFor(tab),
                    Paired = !wheel && BeamNGStockFilter.IsPaired(node),
                    Wheel = wheel,
                    OutwardY = BeamNGStockFilter.OutwardY(tab)
                }
            });
        }
    }

    private static List<AssetPart> ToAssetParts(List<CachedBeamNGPart> parts)
    {
        var list = new List<AssetPart>();
        foreach (var part in parts)
        {
            var asset = new AssetPart
            {
                Name = part.Name,
                Material = part.Material,
                Surface = string.IsNullOrWhiteSpace(part.Surface) ? BeamNGSurface.Classify(part.Name + " " + part.Material) : part.Surface,
                Mesh = part.Mesh.Clone()
            };
            BeamNGSurface.ApplyPreset(asset);
            list.Add(asset);
        }
        return list;
    }

    private static ComponentCategory CategoryFor(string tab) => tab switch
    {
        "Headlights" => ComponentCategory.Headlight,
        "Taillights" => ComponentCategory.Taillight,
        "Grilles" => ComponentCategory.Radiator,
        "Mirrors" => ComponentCategory.Mirror,
        "Spoilers" => ComponentCategory.Wing,
        "Wheels" => ComponentCategory.Wheel,
        "Exhausts" => ComponentCategory.Exhaust,
        _ => ComponentCategory.Hood
    };

    private static string Sanitize(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return new string(chars);
    }

    private static string Pretty(string node)
    {
        var text = node.Replace('_', ' ');
        return text.Length > 42 ? text[..42] : text;
    }
}
