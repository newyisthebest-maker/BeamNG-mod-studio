// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BMS.JBeam;

/// <summary>Resolves one clean factory .pc and the flexbody meshes that config actually uses.</summary>
public static class BeamNGFactoryConfig
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    public static HashSet<string> ResolveFactoryMeshes(string zipPath, string vehicleId, bool sportTrim, string bodyClass)
        => ResolveFactoryMeshes(zipPath, vehicleId, sportTrim, bodyClass, out _);

    public static HashSet<string> ResolveFactoryMeshes(string zipPath, string vehicleId, bool sportTrim, string bodyClass, out string diagnostic)
    {
        var meshes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        diagnostic = "";
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var pc = PickConfig(zip, vehicleId, sportTrim, bodyClass);
            if (pc == null)
            {
                diagnostic = "No clean factory .pc was found in the vehicle zip.";
                return meshes;
            }
            var parts = ReadActiveParts(pc);
            if (parts.Count == 0)
            {
                diagnostic = Path.GetFileName(pc.FullName) + " has no active parts.";
                return meshes;
            }
            var parsedFiles = 0;
            foreach (var mesh in ReadFlexbodyMeshes(zip, parts, ref parsedFiles))
                meshes.Add(mesh);
            diagnostic = "Read " + meshes.Count + " factory meshes from " + Path.GetFileName(pc.FullName)
                + " across " + parsedFiles + " jbeam files and " + parts.Count + " active parts.";
        }
        catch (Exception ex)
        {
            diagnostic = "Factory config scan failed: " + ex.Message;
        }
        return meshes;
    }

    public static bool IsCompleteFactorySet(IReadOnlyCollection<string> meshes, bool fullCar, out string reason)
    {
        if (meshes.Count < 20)
        {
            reason = "Factory mesh set has only " + meshes.Count + " meshes.";
            return false;
        }
        if (fullCar && meshes.Count < 25)
        {
            reason = "Full-car factory mesh set has only " + meshes.Count + " meshes.";
            return false;
        }
        if (!meshes.Any(IsBodyOrChassisMesh))
        {
            reason = "Factory mesh set has no body or chassis mesh.";
            return false;
        }
        reason = "";
        return true;
    }

    public static bool IsBodyOrChassisMesh(string name)
    {
        var text = (name ?? "").ToLowerInvariant();
        if (text.EndsWith("_dmg") || text.Contains("wagon") || text.Contains("collision")) return false;
        return text.Contains("body") || text.Contains("chassis") || text.Contains("frame") || text.Contains("unibody");
    }

    public static string? PickConfigName(IEnumerable<string> pcNames, string? defaultPc, bool sportTrim, string bodyClass)
    {
        var names = pcNames
            .Select(n => Path.GetFileName(n.Replace('\\', '/')))
            .Where(n => n.EndsWith(".pc", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (names.Count == 0) return null;

        var sportSedan = sportTrim || bodyClass.Equals("SportSedan", StringComparison.OrdinalIgnoreCase);
        if (sportSedan)
        {
            foreach (var preferred in new[] { "sport_RS_M.pc", "sport_RS_DCT.pc", "sport_S_M.pc" })
            {
                var hit = names.FirstOrDefault(n => n.Equals(preferred, StringComparison.OrdinalIgnoreCase));
                if (hit != null && !IsExcludedConfig(hit, sportSedan: true)) return hit;
            }
            var sport = names
                .Where(n => n.Contains("sport", StringComparison.OrdinalIgnoreCase) && !IsExcludedConfig(n, sportSedan: true))
                .OrderBy(n => n.Length)
                .FirstOrDefault();
            if (sport != null) return sport;
        }

        if (bodyClass.Equals("Sedan", StringComparison.OrdinalIgnoreCase)
            || bodyClass.Equals("Muscle", StringComparison.OrdinalIgnoreCase)
            || bodyClass.Equals("Classic", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var preferred in new[] { "846x_ttsport_plus_DCT.pc", "846_340_M.pc", "846_340_A.pc" })
            {
                var hit = names.FirstOrDefault(n => n.Equals(preferred, StringComparison.OrdinalIgnoreCase));
                if (hit != null && !IsWagonConfig(hit)) return hit;
            }
            var sedanPc = names
                .Where(n => n.StartsWith("846", StringComparison.OrdinalIgnoreCase) && !IsWagonConfig(n) && !IsExcludedConfig(n, sportSedan: false))
                .OrderBy(n => n.Contains("ttsport", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(n => n.Length)
                .FirstOrDefault();
            if (sedanPc != null) return sedanPc;
        }

        if (bodyClass.Equals("SUV", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var preferred in new[] { "v8_4wd_facelift.pc", "4wd_facelift.pc", "v8_4wd_xt_facelift.pc", "facelift.pc" })
            {
                var hit = names.FirstOrDefault(n => n.Equals(preferred, StringComparison.OrdinalIgnoreCase));
                if (hit != null && !IsExcludedSuvConfig(hit)) return hit;
            }
            var luxury = names
                .Where(n => n.Contains("facelift", StringComparison.OrdinalIgnoreCase) && !IsExcludedSuvConfig(n))
                .OrderBy(n => n.Length)
                .FirstOrDefault();
            if (luxury != null) return luxury;
        }

        var suv = bodyClass.Equals("SUV", StringComparison.OrdinalIgnoreCase);
        bool Skip(string name) => suv ? IsExcludedSuvConfig(name) : IsExcludedConfig(name, sportSedan: false) || IsWagonConfig(name);

        if (!string.IsNullOrWhiteSpace(defaultPc))
        {
            var file = Path.GetFileName(defaultPc.Replace('\\', '/'));
            if (!file.EndsWith(".pc", StringComparison.OrdinalIgnoreCase)) file += ".pc";
            var hit = names.FirstOrDefault(n => n.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (hit != null && !Skip(hit)) return hit;
        }

        foreach (var token in new[] { "base", "comfort", "sport" })
        {
            var hit = names
                .Where(n => n.Contains(token, StringComparison.OrdinalIgnoreCase) && !Skip(n))
                .OrderBy(n => n.Length)
                .FirstOrDefault();
            if (hit != null) return hit;
        }

        return names.Where(n => !Skip(n)).OrderBy(n => n.Length).FirstOrDefault()
            ?? names[0];
    }

    public static bool IsExcludedConfig(string name, bool sportSedan)
    {
        var text = name.ToLowerInvariant();
        string[] blocked = sportSedan
            ? ["wagon", "rally", "race", "drift", "police", "offroad", "track", "itasha", "bullbar", "roofrack", "roof_rack"]
            : ["wagon", "police", "taxi", "rally", "race", "drift", "offroad", "stripped", "derby", "drag", "beater", "bullbar", "roofrack", "roof_rack"];
        return blocked.Any(token => text.Contains(token)) || IsWagonConfig(name);
    }

    private static bool IsExcludedSuvConfig(string name)
    {
        var text = Path.GetFileName(name ?? "").ToLowerInvariant();
        return IsExcludedConfig(text, sportSedan: false)
            || text.Contains("lxt") || text.Contains("sheriff") || text.Contains("crawler") || text.Contains("offroad");
    }

    private static bool IsWagonConfig(string name)
    {
        var text = Path.GetFileName(name ?? "").ToLowerInvariant();
        // etk800 844/846 are 4-door sedans. 854/856 are 5-door wagons.
        return text.Contains("wagon") || text.StartsWith("854") || text.StartsWith("856");
    }

    public static HashSet<string> ReadActiveParts(string pcJson)
    {
        var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(Relax(pcJson), JsonOptions);
            if (doc.RootElement.TryGetProperty("parts", out var map) && map.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in map.EnumerateObject())
                {
                    var value = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : "";
                    AddPart(parts, value);
                }
                if (parts.Count > 0) return parts;
            }
        }
        catch
        {
            // BeamNG .pc files are usually JSON. Fall through to the scanner if a file is relaxed.
        }

        ScanPcParts(StripComments(pcJson), parts);
        return parts;
    }

    /// <summary>Reads flexbody mesh names with a brace/bracket scanner. Never throws on relaxed BeamNG SJSON.</summary>
    public static HashSet<string> ReadFlexbodyMeshes(string jbeamText, IReadOnlySet<string> activeParts)
    {
        var meshes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            ScanJbeam(jbeamText ?? "", activeParts, meshes);
        }
        catch
        {
            // A malformed file contributes no meshes and never aborts the rest of the zip.
        }
        return meshes;
    }

    public static string StripComments(string text)
    {
        var sb = new StringBuilder(text.Length);
        var inString = false;
        var escape = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                sb.Append(c);
                if (escape) escape = false;
                else if (c == '\\') escape = true;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"')
            {
                inString = true;
                sb.Append(c);
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
                if (i < text.Length) sb.Append('\n');
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                i++;
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static string Relax(string text)
    {
        return Regex.Replace(StripComments(text), @",(\s*[}\]])", "$1");
    }

    private static void ScanJbeam(string text, IReadOnlySet<string> activeParts, HashSet<string> meshes)
    {
        var src = StripComments(text);
        var depth = 0;
        for (var i = 0; i < src.Length; i++)
        {
            var c = src[i];
            if (c == '"')
            {
                var name = ReadString(src, ref i);
                if (depth != 1 || string.IsNullOrWhiteSpace(name)) continue;
                var cursor = SkipWs(src, i + 1);
                if (cursor >= src.Length || src[cursor] != ':') continue;
                cursor = SkipWs(src, cursor + 1);
                if (cursor >= src.Length || src[cursor] != '{') continue;
                var end = FindBalanced(src, cursor, '{', '}');
                if (end < 0) continue;
                if (activeParts.Contains(name))
                    CollectFlexbodies(src[cursor..(end + 1)], meshes);
                i = end;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}') depth = Math.Max(0, depth - 1);
        }
    }

    private static void CollectFlexbodies(string partBlock, HashSet<string> meshes)
    {
        var search = 0;
        while (search < partBlock.Length)
        {
            var at = IndexOfKey(partBlock, "flexbodies", search);
            if (at < 0) return;
            var cursor = SkipWs(partBlock, at + "flexbodies".Length + 2);
            if (cursor < partBlock.Length && partBlock[cursor] == ':')
                cursor = SkipWs(partBlock, cursor + 1);
            if (cursor >= partBlock.Length || partBlock[cursor] != '[')
            {
                search = at + 1;
                continue;
            }
            var end = FindBalanced(partBlock, cursor, '[', ']');
            if (end < 0) return;
            CollectFlexbodyRows(partBlock[cursor..(end + 1)], meshes);
            search = end + 1;
        }
    }

    private static void CollectFlexbodyRows(string flexBlock, HashSet<string> meshes)
    {
        var depth = 0;
        for (var i = 0; i < flexBlock.Length; i++)
        {
            var c = flexBlock[i];
            if (c == '"')
            {
                ReadString(flexBlock, ref i);
                continue;
            }
            if (c == '[')
            {
                depth++;
                if (depth == 2)
                {
                    var rowEnd = FindBalanced(flexBlock, i, '[', ']');
                    if (rowEnd < 0) return;
                    AddFlexbodyRow(flexBlock[i..(rowEnd + 1)], meshes);
                    i = rowEnd;
                    depth--;
                }
                continue;
            }
            if (c == ']') depth = Math.Max(0, depth - 1);
        }
    }

    private static void AddFlexbodyRow(string row, HashSet<string> meshes)
    {
        foreach (Match match in Regex.Matches(row, "\\[\\s*\"([^\"]+)\"\\s*,\\s*\\["))
            AddMesh(meshes, match.Groups[1].Value);
        foreach (Match match in Regex.Matches(row, "\\[\\s*\"([^\"]+)\"\\s*,"))
            AddMesh(meshes, match.Groups[1].Value);

        var cursor = SkipWs(row, 1);
        if (cursor < row.Length && row[cursor] == '"')
            AddMesh(meshes, ReadString(row, ref cursor));
    }

    private static void AddMesh(HashSet<string> meshes, string mesh)
    {
        if (string.IsNullOrWhiteSpace(mesh)) return;
        if (mesh.Equals("mesh", StringComparison.OrdinalIgnoreCase)) return;
        if (mesh.EndsWith("_dmg", StringComparison.OrdinalIgnoreCase)) return;
        meshes.Add(mesh.Trim());
    }

    private static void ScanPcParts(string text, HashSet<string> parts)
    {
        var at = IndexOfKey(text, "parts", 0);
        if (at < 0) return;
        var cursor = text.IndexOf('{', at);
        if (cursor < 0) return;
        var end = FindBalanced(text, cursor, '{', '}');
        if (end < 0) return;
        var block = text[cursor..(end + 1)];
        var depth = 0;
        for (var i = 0; i < block.Length; i++)
        {
            if (block[i] == '"')
            {
                var key = ReadString(block, ref i);
                if (depth != 1) continue;
                var next = SkipWs(block, i + 1);
                if (next >= block.Length || block[next] != ':') continue;
                next = SkipWs(block, next + 1);
                if (next >= block.Length || block[next] != '"') continue;
                AddPart(parts, ReadString(block, ref next));
                i = next;
                continue;
            }
            if (block[i] == '{') depth++;
            else if (block[i] == '}') depth = Math.Max(0, depth - 1);
        }
    }

    private static void AddPart(HashSet<string> parts, string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("none", StringComparison.OrdinalIgnoreCase))
            return;
        parts.Add(value.Trim());
    }

    private static int IndexOfKey(string text, string key, int start)
    {
        var needle = "\"" + key + "\"";
        return text.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
    }

    private static int SkipWs(string text, int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        return i;
    }

    private static string ReadString(string text, ref int i)
    {
        if (i >= text.Length || text[i] != '"') return "";
        var sb = new StringBuilder();
        var escape = false;
        for (var k = i + 1; k < text.Length; k++)
        {
            var c = text[k];
            if (escape)
            {
                sb.Append(c);
                escape = false;
                continue;
            }
            if (c == '\\')
            {
                escape = true;
                continue;
            }
            if (c == '"')
            {
                i = k;
                return sb.ToString();
            }
            sb.Append(c);
        }
        i = text.Length - 1;
        return sb.ToString();
    }

    private static int FindBalanced(string text, int openAt, char open, char close)
    {
        if (openAt < 0 || openAt >= text.Length || text[openAt] != open) return -1;
        var depth = 0;
        for (var i = openAt; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                ReadString(text, ref i);
                continue;
            }
            if (c == open) depth++;
            else if (c == close)
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static ZipArchiveEntry? PickConfig(ZipArchive zip, string vehicleId, bool sportTrim, string bodyClass)
    {
        var pcs = zip.Entries
            .Where(e => e.FullName.EndsWith(".pc", StringComparison.OrdinalIgnoreCase) && e.Length > 8 && e.Length < 2_000_000)
            .ToList();
        var defaultPc = ReadDefaultPc(zip, vehicleId);
        var picked = PickConfigName(pcs.Select(e => e.FullName), defaultPc, sportTrim, bodyClass);
        if (picked == null) return null;
        return pcs.FirstOrDefault(e => Path.GetFileName(e.FullName).Equals(picked, StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadDefaultPc(ZipArchive zip, string vehicleId)
    {
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.EndsWith("info.json", StringComparison.OrdinalIgnoreCase) || entry.Length < 8 || entry.Length > 200_000)
                continue;
            if (!name.Contains(vehicleId, StringComparison.OrdinalIgnoreCase) && name.Contains('/'))
                continue;
            try
            {
                using var stream = entry.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                using var doc = JsonDocument.Parse(Relax(reader.ReadToEnd()), JsonOptions);
                foreach (var key in new[] { "default_pc", "Default_PC", "defaultPC", "defaultConfig" })
                {
                    if (doc.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String)
                        return value.GetString();
                }
            }
            catch
            {
                // Try the next info file.
            }
        }
        return null;
    }

    private static HashSet<string> ReadActiveParts(ZipArchiveEntry pc)
    {
        using var stream = pc.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return ReadActiveParts(reader.ReadToEnd());
    }

    private static HashSet<string> ReadFlexbodyMeshes(ZipArchive zip, HashSet<string> parts, ref int parsedFiles)
    {
        var meshes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.EndsWith(".jbeam", StringComparison.OrdinalIgnoreCase) || entry.Length < 8 || entry.Length > 32_000_000)
                continue;
            try
            {
                using var stream = entry.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                var before = meshes.Count;
                foreach (var mesh in ReadFlexbodyMeshes(reader.ReadToEnd(), parts))
                    meshes.Add(mesh);
                if (meshes.Count > before) parsedFiles++;
            }
            catch
            {
                // Skip an unreadable entry and keep scanning the rest of the zip.
            }
        }
        return meshes;
    }
}
