// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BMS.JBeam;

public sealed class BeamNGVehicleZip
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Type { get; set; } = "";
    public string ZipPath { get; set; } = "";
    public string DaeEntry { get; set; } = "";
    public string VehiclesFolder { get; set; } = "";
    public bool IsProp { get; set; }
    public bool IsUserMod { get; set; }
    public byte[]? PreviewPng { get; set; }
}

/// <summary>Read-only scan of the user's local BeamNG.drive vehicle zips. Never writes into the game folder.</summary>
public static class BeamNGVehicleCatalog
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly HashSet<string> PropZipNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ball", "barrels", "barrier", "blockwall", "bollard", "cannon", "chair", "christmas_tree",
        "cones", "couch", "dino", "cardboard_box", "engine_props", "common", "flipramp", "fridge",
        "haybale", "large_bridge", "log_trailer", "mattress", "piano", "porta_potty", "rocks",
        "sawhorse", "shipping_container", "simple_traffic", "spikestrip", "tirestacks", "trafficbarrel",
        "wall", "woodcrate", "woodplanks", "boxutility", "container", "crowd", "delineator",
        "drums", "firehydrant", "mailbox", "pallet", "roadsigns", "streetlight", "tirewall"
    };

    public static string? BestVehiclesFolder(string? customRoot = null)
    {
        var folders = FindVehicleFolders(customRoot);
        return folders.Count == 0 ? null : folders[0];
    }

    public static bool IsDetected(string? customRoot = null) => BestVehiclesFolder(customRoot) != null;

    /// <summary>Every candidate vehicles folder, best install first. Never stops at the first folder that merely exists.</summary>
    public static IReadOnlyList<string> FindVehicleFolders(string? customRoot = null)
    {
        var scored = new List<(string Path, int Score)>();
        void Consider(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
            if (scored.Any(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
            scored.Add((path, ScoreVehiclesFolder(path)));
        }

        if (!string.IsNullOrWhiteSpace(customRoot))
        {
            Consider(Path.Combine(customRoot, "content", "vehicles"));
            Consider(Path.Combine(customRoot, "vehicles"));
            Consider(customRoot);
        }

        foreach (var install in FindInstallRoots())
            Consider(Path.Combine(install, "content", "vehicles"));

        return scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Path, StringComparer.OrdinalIgnoreCase)
            .Select(s => s.Path)
            .ToList();
    }

    public static IReadOnlyList<string> FindInstallRoots()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
            if (!roots.Contains(path, StringComparer.OrdinalIgnoreCase))
                roots.Add(path);
        }

        foreach (var steam in SteamRoots())
            Add(Path.Combine(steam, "steamapps", "common", "BeamNG.drive"));

        foreach (var drive in FixedDrives())
        {
            Add(Path.Combine(drive, "SteamLibrary", "steamapps", "common", "BeamNG.drive"));
            Add(Path.Combine(drive, "Steam", "steamapps", "common", "BeamNG.drive"));
            Add(Path.Combine(drive, "Program Files (x86)", "Steam", "steamapps", "common", "BeamNG.drive"));
            Add(Path.Combine(drive, "Program Files", "Steam", "steamapps", "common", "BeamNG.drive"));
            Add(Path.Combine(drive, "Games", "SteamLibrary", "steamapps", "common", "BeamNG.drive"));
            Add(Path.Combine(drive, "BeamNG.drive"));
        }

        foreach (var exe in BeamNGLocator.CandidateExecutables())
        {
            var dir = Path.GetDirectoryName(exe);
            if (dir != null) Add(dir);
        }

        return roots;
    }

    public static List<BeamNGVehicleZip> ListVehicles(string vehiclesFolder, bool includeProps = false, bool readPreview = true)
    {
        var list = new List<BeamNGVehicleZip>();
        if (!Directory.Exists(vehiclesFolder)) return list;
        foreach (var zip in Directory.GetFiles(vehiclesFolder, "*.zip"))
        {
            var car = ReadZip(zip, vehiclesFolder, isUserMod: false, readPreview);
            if (car == null) continue;
            if (!includeProps && car.IsProp) continue;
            list.Add(car);
        }
        list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    public static List<BeamNGVehicleZip> ListInstalledCars(string? customRoot = null, bool includeProps = false, bool readPreview = true)
    {
        var list = new List<BeamNGVehicleZip>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var best = BestVehiclesFolder(customRoot);
        if (best != null)
        {
            foreach (var car in ListVehicles(best, includeProps, readPreview))
            {
                if (seen.Add(car.ZipPath))
                    list.Add(car);
            }
        }

        foreach (var mods in BeamNGLocator.CandidateUserRoots())
        {
            if (!Directory.Exists(mods)) continue;
            foreach (var version in Directory.GetDirectories(mods))
            {
                var folder = Path.Combine(version, "mods");
                if (!Directory.Exists(folder)) continue;
                foreach (var zip in Directory.GetFiles(folder, "*.zip"))
                {
                    var car = ReadZip(zip, folder, isUserMod: true, readPreview);
                    if (car == null) continue;
                    if (!includeProps && car.IsProp) continue;
                    if (seen.Add(car.ZipPath))
                        list.Add(car);
                }
            }
        }

        list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    public static string? FindCommonZip(string? customRoot = null)
    {
        var folder = BestVehiclesFolder(customRoot);
        if (folder == null) return null;
        var path = Path.Combine(folder, "common.zip");
        return File.Exists(path) ? path : null;
    }

    public static Stream OpenDaeStream(BeamNGVehicleZip vehicle)
    {
        var zip = ZipFile.OpenRead(vehicle.ZipPath);
        var entry = FindEntry(zip, vehicle.DaeEntry)
            ?? throw new InvalidOperationException(vehicle.DisplayName + " has no Collada mesh.");
        return new ZipEntryReadStream(zip, entry.Open());
    }

    public static Stream? OpenDaeStream(string zipPath, string daeEntry)
    {
        var zip = ZipFile.OpenRead(zipPath);
        var entry = FindEntry(zip, daeEntry);
        if (entry == null)
        {
            zip.Dispose();
            return null;
        }
        return new ZipEntryReadStream(zip, entry.Open());
    }

    public static string ReadDaeXml(BeamNGVehicleZip vehicle)
    {
        using var stream = OpenDaeStream(vehicle);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    public static string ReadMaterialsJson(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var sb = new StringBuilder();
            sb.Append('{');
            var first = true;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (!name.EndsWith(".materials.json", StringComparison.OrdinalIgnoreCase) || entry.Length < 3 || entry.Length > 2_000_000)
                    continue;
                using var stream = entry.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                var text = reader.ReadToEnd().Trim();
                if (text.StartsWith('{')) text = text[1..];
                if (text.EndsWith('}')) text = text[..^1];
                text = text.Trim().Trim(',');
                if (text.Length == 0) continue;
                if (!first) sb.Append(',');
                sb.Append(text);
                first = false;
            }
            sb.Append('}');
            return sb.ToString();
        }
        catch
        {
            return "{}";
        }
    }

    public static List<string> ListDaeEntries(string zipPath)
    {
        var list = new List<string>();
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith(".dae", StringComparison.OrdinalIgnoreCase) && entry.Length > 64)
                    list.Add(entry.FullName);
            }
        }
        catch
        {
            // Unreadable zip stays out of the catalog.
        }
        return list;
    }

    public static List<string> ScanNodeNames(string zipPath, string daeEntry)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stream = OpenDaeStream(zipPath, daeEntry);
            if (stream == null) return names;
            using var reader = new StreamReader(stream, Encoding.UTF8, true, 64 * 1024);
            var buffer = new char[64 * 1024];
            var carry = "";
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                var text = carry + new string(buffer, 0, read);
                CollectNames(text, names, seen);
                carry = text.Length > 80 ? text[^80..] : text;
            }
        }
        catch
        {
            // Skip unreadable meshes.
        }
        return names;
    }

    private static BeamNGVehicleZip? ReadZip(string zipPath, string folder, bool isUserMod, bool readPreview)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var id = Path.GetFileNameWithoutExtension(zipPath);
            var dae = FindDaeEntry(zip, id);
            if (dae == null) return null;
            var info = ReadInfo(zip, id);
            var type = info.Type;
            var display = FormatBeamNgDisplayName(info.Name, id);
            var prop = IsProp(id, type, display);
            return new BeamNGVehicleZip
            {
                Id = id,
                Name = id,
                DisplayName = display,
                Type = string.IsNullOrWhiteSpace(type) ? (prop ? "Prop" : "Car") : type,
                ZipPath = zipPath,
                DaeEntry = dae,
                VehiclesFolder = folder,
                IsProp = prop,
                IsUserMod = isUserMod,
                PreviewPng = readPreview ? ReadPreview(zip, id) : null
            };
        }
        catch
        {
            return null;
        }
    }

    private static (string Name, string Type) ReadInfo(ZipArchive zip, string id)
    {
        ZipArchiveEntry? best = null;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.EndsWith("/info.json", StringComparison.OrdinalIgnoreCase) && !name.Equals("info.json", StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.Length <= 0 || entry.Length > 8192) continue;
            if (name.Contains("/" + id + "/", StringComparison.OrdinalIgnoreCase) || name.StartsWith(id + "/", StringComparison.OrdinalIgnoreCase))
            {
                best = entry;
                break;
            }
            best ??= entry;
        }
        if (best == null) return ("", "");
        try
        {
            using var stream = best.Open();
            using var doc = JsonDocument.Parse(stream, JsonOptions);
            var root = doc.RootElement;
            var name = root.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(name) && root.TryGetProperty("name", out var n2))
                name = n2.GetString() ?? "";
            var type = root.TryGetProperty("Type", out var t) ? t.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(type) && root.TryGetProperty("type", out var t2))
                type = t2.GetString() ?? "";
            return (name.Trim(), type.Trim());
        }
        catch
        {
            return ("", "");
        }
    }

    private static byte[]? ReadPreview(ZipArchive zip, string id)
    {
        ZipArchiveEntry? best = null;
        var bestScore = -1;
        long bestSize = -1;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                && !name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.Length < 32 || entry.Length > 4_000_000) continue;
            var file = Path.GetFileName(name);
            if (IsTexturePreview(file, name)) continue;
            var score = 0;
            if (file.Equals("default.png", StringComparison.OrdinalIgnoreCase) || file.Equals("default.jpg", StringComparison.OrdinalIgnoreCase))
                score = 200;
            else if (file.EndsWith("_default.png", StringComparison.OrdinalIgnoreCase) || file.EndsWith("_default.jpg", StringComparison.OrdinalIgnoreCase))
                score = 180;
            else if (file.StartsWith("info_", StringComparison.OrdinalIgnoreCase))
                score = 150;
            else if (file.Equals(id + ".png", StringComparison.OrdinalIgnoreCase) || file.Equals(id + ".jpg", StringComparison.OrdinalIgnoreCase))
                score = 120;
            else if (file.Contains("preview", StringComparison.OrdinalIgnoreCase))
                score = 90;
            else if (name.Contains("/" + id + "/", StringComparison.OrdinalIgnoreCase) || name.StartsWith("vehicles/" + id + "/", StringComparison.OrdinalIgnoreCase))
                score = 40;
            if (score > bestScore || (score == bestScore && entry.Length > bestSize))
            {
                bestScore = score;
                bestSize = entry.Length;
                best = entry;
            }
        }
        if (best == null || bestScore < 40) return null;
        try
        {
            using var stream = best.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsTexturePreview(string file, string path)
    {
        var text = (file + " " + path).ToLowerInvariant();
        return text.Contains("_uv") || text.Contains("uv_") || text.Contains("uvmap") || text.Contains("skin") || text.Contains("normal") || text.Contains("_n.")
            || text.Contains("wire") || text.Contains("template") || text.Contains("roughness")
            || text.Contains("metallic") || text.Contains("_ao") || text.Contains("diffuse")
            || text.Contains("/textures/") || text.Contains("color_palette");
    }

    public static List<(float X, float Y, float Z)> ReadWheelHubs(string? vehiclesFolder, string? carId)
    {
        var hubs = new List<(float X, float Y, float Z)>();
        if (string.IsNullOrWhiteSpace(carId)) return hubs;
        try
        {
            var folder = BestVehiclesFolder(vehiclesFolder) ?? vehiclesFolder;
            if (string.IsNullOrWhiteSpace(folder)) return hubs;
            var zipPath = Path.Combine(folder, carId + ".zip");
            if (!File.Exists(zipPath)) return hubs;
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.EndsWith(".jbeam", StringComparison.OrdinalIgnoreCase) || entry.Length > 2_000_000) continue;
                using var stream = entry.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                var text = reader.ReadToEnd();
                foreach (Match match in Regex.Matches(text, "\\[\\s*\"([^\"]*hub[^\"]*)\"\\s*,\\s*(-?\\d+(?:\\.\\d+)?)\\s*,\\s*(-?\\d+(?:\\.\\d+)?)\\s*,\\s*(-?\\d+(?:\\.\\d+)?)", RegexOptions.IgnoreCase))
                {
                    if (!float.TryParse(match.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)) continue;
                    if (!float.TryParse(match.Groups[3].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)) continue;
                    if (!float.TryParse(match.Groups[4].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z)) continue;
                    hubs.Add((x, y, z));
                }
            }
        }
        catch
        {
            return hubs;
        }
        return hubs
            .GroupBy(h => (MathF.Round(h.X, 2), MathF.Round(h.Y, 2)))
            .Select(g => g.First())
            .Take(8)
            .ToList();
    }

    private static bool IsProp(string id, string type, string display)
    {
        if (type.Equals("Prop", StringComparison.OrdinalIgnoreCase)) return true;
        if (type.Equals("Trailer", StringComparison.OrdinalIgnoreCase)) return true;
        if (PropZipNames.Contains(id)) return true;
        var label = (id + " " + display).ToLowerInvariant();
        if (label.Contains("trailer") || label.Contains("caravan") || label.Contains("crusher") || label.Contains("cargotrailer") || label.Contains("boxutility"))
            return true;
        if (type.Equals("Car", StringComparison.OrdinalIgnoreCase)
            || type.Equals("Truck", StringComparison.OrdinalIgnoreCase)
            || type.Equals("Bus", StringComparison.OrdinalIgnoreCase)
            || type.Equals("Automation", StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrWhiteSpace(type) && PropZipNames.Contains(id)) return true;
        _ = display;
        return false;
    }

    private static string? FindDaeEntry(ZipArchive zip, string stem)
    {
        return zip.Entries
            .Where(e => e.FullName.EndsWith(".dae", StringComparison.OrdinalIgnoreCase) && e.Length > 64)
            .Where(e => !e.FullName.Contains("collision", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e =>
            {
                var file = Path.GetFileNameWithoutExtension(e.FullName);
                var score = e.Length;
                if (file.Equals(stem, StringComparison.OrdinalIgnoreCase))
                    score += 1_000_000_000;
                return score;
            })
            .Select(e => e.FullName)
            .FirstOrDefault();
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive zip, string name)
    {
        var want = name.Replace('\\', '/');
        return zip.GetEntry(name)
            ?? zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') == want);
    }

    private static int ScoreVehiclesFolder(string path)
    {
        try
        {
            var zips = Directory.GetFiles(path, "*.zip");
            var score = zips.Length;
            if (File.Exists(Path.Combine(path, "common.zip"))) score += 10_000;
            if (File.Exists(Path.Combine(path, "pessima.zip")) || File.Exists(Path.Combine(path, "sunburst2.zip")))
                score += 500;
            return score;
        }
        catch
        {
            return 0;
        }
    }

    private static IEnumerable<string> SteamRoots()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
            if (!roots.Contains(path, StringComparer.OrdinalIgnoreCase))
                roots.Add(path);
        }

        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Add(Path.Combine(pf, "Steam"));
        Add(Path.Combine(pf64, "Steam"));
        Add(@"C:\Program Files (x86)\Steam");
        Add(@"C:\Program Files\Steam");

        foreach (var drive in FixedDrives())
        {
            Add(Path.Combine(drive, "Steam"));
            Add(Path.Combine(drive, "SteamLibrary"));
            Add(Path.Combine(drive, "Program Files (x86)", "Steam"));
            Add(Path.Combine(drive, "Program Files", "Steam"));
            Add(Path.Combine(drive, "Games", "Steam"));
            Add(Path.Combine(drive, "Games", "SteamLibrary"));
        }

        foreach (var steam in roots.ToList())
        {
            foreach (var vdf in new[]
            {
                Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
                Path.Combine(steam, "libraryfolders.vdf")
            })
            {
                if (!File.Exists(vdf)) continue;
                string text;
                try { text = File.ReadAllText(vdf); }
                catch { continue; }
                foreach (Match match in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    var lib = match.Groups[1].Value.Replace(@"\\", @"\");
                    Add(lib);
                }
            }
        }

        return roots;
    }

    private static IEnumerable<string> FixedDrives()
    {
        var drives = new List<string>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                    drives.Add(drive.RootDirectory.FullName);
            }
        }
        catch
        {
            // Fall through to letter scan.
        }

        for (var c = 'C'; c <= 'Z'; c++)
        {
            var root = c + @":\";
            if (Directory.Exists(root) && !drives.Contains(root, StringComparer.OrdinalIgnoreCase))
                drives.Add(root);
        }
        return drives;
    }

    private static void CollectNames(string text, List<string> names, HashSet<string> seen)
    {
        var i = 0;
        while (true)
        {
            var at = text.IndexOf("name=\"", i, StringComparison.Ordinal);
            if (at < 0) return;
            var start = at + 6;
            var end = text.IndexOf('"', start);
            if (end < 0) return;
            var name = text[start..end];
            if (name.Length > 1 && seen.Add(name))
                names.Add(name);
            i = end + 1;
        }
    }

    public static string FormatBeamNgDisplayName(string rawName, string zipStem)
    {
        var raw = (rawName ?? "").Trim();
        if (raw.StartsWith("vehiclesData.", StringComparison.OrdinalIgnoreCase)
            || raw.Contains(".Name", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(raw))
            return KnownVehicleName(zipStem);
        return raw;
    }

    private static string KnownVehicleName(string zipStem)
    {
        var id = (zipStem ?? "").Trim();
        return id.ToLowerInvariant() switch
        {
            "sunburst2" => "Hirochi Sunburst",
            "pessima" => "Ibishu Pessima",
            "miramar" => "Ibishu Miramar",
            "etk800" => "ETK 800-Series",
            "etkc" => "ETK K-Series",
            "etki" => "ETK I-Series",
            "bastion" => "Bruckell Bastion",
            "bx" => "Ibishu BX-Series",
            "covet" => "Ibishu Covet",
            "vivace" => "Cherrier Vivace",
            "bolide" => "Civetta Bolide",
            "scintilla" => "Civetta Scintilla",
            "pickup" => "Gavril D-Series",
            "roamer" => "Gavril Roamer",
            "van" => "Gavril H-Series",
            "citybus" => "Wentward DT40L",
            "atv" => "FPU Wydra",
            _ => PrettyName(id)
        };
    }

    private static string PrettyName(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "BeamNG Vehicle";
        var text = id.Replace('_', ' ').Replace('-', ' ');
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w[1..] : "")));
    }

    private sealed class ZipEntryReadStream : Stream
    {
        private readonly ZipArchive _zip;
        private readonly Stream _inner;

        public ZipEntryReadStream(ZipArchive zip, Stream inner)
        {
            _zip = zip;
            _inner = inner;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _zip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
