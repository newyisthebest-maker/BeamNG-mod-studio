// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Text.Json;

namespace BMS.Geometry;

/// <summary>Maps BeamNG material and node names onto the studio PBR showroom presets.</summary>
public static class BeamNGSurface
{
    public sealed class MaterialInfo
    {
        public string Name { get; set; } = "";
        public string MapTo { get; set; } = "";
        public bool Translucent { get; set; }
        public string Surface { get; set; } = "Paint";
    }

    public static Dictionary<string, MaterialInfo> ParseMaterials(string json)
    {
        var map = new Dictionary<string, MaterialInfo>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return map;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return map;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                var info = new MaterialInfo { Name = prop.Name };
                if (prop.Value.TryGetProperty("mapTo", out var mapTo))
                    info.MapTo = mapTo.GetString() ?? "";
                if (prop.Value.TryGetProperty("name", out var name))
                    info.Name = name.GetString() ?? prop.Name;
                if (prop.Value.TryGetProperty("translucent", out var translucent) && translucent.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    info.Translucent = translucent.GetBoolean();
                info.Surface = Classify(info.Name + " " + info.MapTo + " " + prop.Name, info.Translucent);
                map[prop.Name] = info;
                if (!string.IsNullOrWhiteSpace(info.MapTo))
                    map[info.MapTo] = info;
                if (!string.IsNullOrWhiteSpace(info.Name))
                    map[info.Name] = info;
            }
        }
        catch
        {
            // Name-based classification still works without materials.json.
        }
        return map;
    }

    public static readonly System.Numerics.Vector4 HeadlightGlassColor = Hex(0xE8, 0xF2, 0xF8);

    public static bool IsHeadlightGlass(string text) =>
        Contains(text ?? "", "headlightglass") || Contains(text ?? "", "foglightglass");

    public static string Classify(string text, bool translucent = false)
    {
        var value = text ?? "";
        if (Contains(value, "glass_invisible"))
            return "Trim";
        if (Contains(value, "wiper") && !Contains(value, "motor"))
            return "Trim";
        // Light lenses win over the generic glass rule so taillights stay ruby, not clear silver.
        if (Contains(value, "taillight") || Contains(value, "taillightglass") || Contains(value, "chmsl")
            || Contains(value, "rearfog") || Contains(value, "brakelight") || Contains(value, "tail_light"))
            return "Taillight";
        if (Contains(value, "signal") || Contains(value, "signalglass") || Contains(value, "indicator")
            || Contains(value, "hazard") || Contains(value, "blinker"))
            return "Signal";
        if (IsHeadlightGlass(value))
            return "Glass";
        if (Contains(value, "headlight") || Contains(value, "lowbeam") || Contains(value, "highbeam")
            || Contains(value, "lowhighbeam") || Contains(value, "drl") || Contains(value, "lights")
            || Contains(value, "foglight"))
            return "Chrome";
        if (Contains(value, "reverselight") || Contains(value, "reverse_light") || Contains(value, "backup"))
            return "Reverse";
        if ((Contains(value, "glass") || Contains(value, "windshield") || Contains(value, "windscreen")
            || Contains(value, "window") || Contains(value, "backlight") || Contains(value, "quarterglass"))
            && !Contains(value, "taillight") && !Contains(value, "signal") && !Contains(value, "headlight") && !Contains(value, "foglight"))
            return "Glass";
        if (translucent && !Contains(value, "light") && !Contains(value, "signal") && !LooksPaint(value))
            return "Glass";
        if (Contains(value, "trim-material") || Contains(value, "trim_material") || value.Equals("trim", StringComparison.OrdinalIgnoreCase))
            return "Trim";
        if (Contains(value, "interior") || Contains(value, "seat") || Contains(value, "carpet") || Contains(value, "dash")
            || Contains(value, "gauge") || Contains(value, "screen") || Contains(value, "steering")
            || Contains(value, "doorpanel") || Contains(value, "door_panel") || Contains(value, "headliner")
            || Contains(value, "console") || Contains(value, "leather"))
            return "Interior";
        if (Contains(value, "trim_chrome") || Contains(value, "chrome") || Contains(value, "mirror")
            || Contains(value, "lettering") || Contains(value, "badge"))
            return "Chrome";
        if (Contains(value, "tire") || Contains(value, "tyre"))
            return "Rubber";
        if (Contains(value, "grille") || Contains(value, "grill") || Contains(value, "blkplastic") || Contains(value, "plastic")
            || Contains(value, "rubber") || (Contains(value, "trim") && !Contains(value, "trim_chrome"))
            || Contains(value, "mechanical") || Contains(value, "suspension") || Contains(value, "underbody")
            || Contains(value, "cladding") || Contains(value, "diffuser") || Contains(value, "wiper")
            || Contains(value, "molding") || Contains(value, "moulding") || Contains(value, "liner"))
            return "Trim";
        if (Contains(value, "lamp") || Contains(value, "emissive") || Contains(value, "lightbar"))
            return "Emissive";
        if (IsBodyPaintMaterial(value) || LooksPaint(value) || Contains(value, "race_kit") || IsVehiclePaintMaterial(value))
            return "Paint";
        return "Paint";
    }

    public static string Resolve(string nodeName, string materialName, Dictionary<string, MaterialInfo> materials)
    {
        // The DAE material symbol wins. Node names are only a fallback when the symbol is missing.
        if (!string.IsNullOrWhiteSpace(materialName))
        {
            var cleaned = Clean(materialName);
            if (materials.TryGetValue(cleaned, out var info) || materials.TryGetValue(materialName, out info))
            {
                var fromJson = info.Surface;
                var fromSymbol = Classify(cleaned + " " + info.Name + " " + info.MapTo, info.Translucent);
                if (IsBodyPaintMaterial(cleaned) || IsBodyPaintMaterial(info.Name) || IsBodyPaintMaterial(info.MapTo))
                    return "Paint";
                // Prefer the explicit symbol when json classification collapsed everything to paint.
                if (fromSymbol != "Paint" || fromJson == "Paint")
                    return fromSymbol != "Paint" ? fromSymbol : fromJson;
                return fromJson;
            }
            var symbolSurface = Classify(cleaned);
            // Exterior body paints stay glossy even when materials.json marks them translucent or trim.
            if (IsBodyPaintMaterial(cleaned) || IsBodyPaintMaterial(materialName))
                return "Paint";
            if (symbolSurface != "Paint" || LooksPaint(cleaned))
                return symbolSurface;
        }
        if (!string.IsNullOrWhiteSpace(nodeName) && materials.TryGetValue(nodeName, out var byNode))
            return byNode.Surface;
        return Classify((materialName ?? "") + " " + (nodeName ?? ""));
    }

    public static void ApplyPreset(AssetPart part)
    {
        part.Surface = string.IsNullOrWhiteSpace(part.Surface) ? "Paint" : part.Surface;
        switch (part.Surface)
        {
            case "Glass":
                part.Metallic = 0.02f;
                part.Roughness = 0.04f;
                part.Clearcoat = 0.85f;
                part.ClearcoatRoughness = 0.04f;
                part.Ior = 1.52f;
                part.Opacity = IsHeadlightGlass(part.Material) || IsHeadlightGlass(part.Name) ? 0.28f : 0.36f;
                part.BaseColor = IsHeadlightGlass(part.Material) || IsHeadlightGlass(part.Name)
                    ? HeadlightGlassColor
                    : Hex(0x18, 0x20, 0x28);
                break;
            case "Chrome":
                part.Metallic = 0.96f;
                part.Roughness = 0.12f;
                part.Clearcoat = 0.2f;
                part.Opacity = 1f;
                part.BaseColor = Contains(part.Material + " " + part.Name, "headlight")
                    || Contains(part.Material + " " + part.Name, "lowbeam")
                    || Contains(part.Material + " " + part.Name, "highbeam")
                    || Contains(part.Material + " " + part.Name, "lights")
                    ? Hex(0xDC, 0xE2, 0xEA)
                    : Hex(0xD4, 0xDA, 0xE2);
                break;
            case "Rubber":
                part.Metallic = 0f;
                part.Roughness = 0.88f;
                part.Clearcoat = 0f;
                part.Opacity = 1f;
                part.BaseColor = new System.Numerics.Vector4(0.08f, 0.08f, 0.09f, 1f);
                break;
            case "Trim":
                part.Metallic = 0.08f;
                part.Roughness = 0.62f;
                part.Clearcoat = 0.05f;
                part.Opacity = 1f;
                part.BaseColor = Hex(0x1A, 0x1C, 0x20);
                break;
            case "Taillight":
                part.Metallic = 0.12f;
                part.Roughness = 0.16f;
                part.Clearcoat = 0.7f;
                part.Opacity = 1f;
                part.BaseColor = Hex(0xC8, 0x14, 0x1E);
                break;
            case "Signal":
                part.Metallic = 0.1f;
                part.Roughness = 0.18f;
                part.Clearcoat = 0.65f;
                part.Opacity = 1f;
                part.BaseColor = Hex(0xE8, 0x88, 0x10);
                break;
            case "Reverse":
                part.Metallic = 0.08f;
                part.Roughness = 0.14f;
                part.Clearcoat = 0.6f;
                part.Opacity = 1f;
                part.BaseColor = Hex(0xE8, 0xEE, 0xF5);
                break;
            case "Emissive":
                part.Metallic = 0.08f;
                part.Roughness = 0.18f;
                part.Clearcoat = 0.4f;
                part.Opacity = 1f;
                part.BaseColor = Hex(0xE8, 0xEE, 0xF5);
                break;
            case "Interior":
                part.Metallic = 0.04f;
                part.Roughness = 0.7f;
                part.Clearcoat = 0.08f;
                part.Opacity = 1f;
                part.BaseColor = Hex(0x2A, 0x2E, 0x34);
                break;
            default:
                part.Surface = "Paint";
                part.Metallic = 0.55f;
                part.Roughness = 0.18f;
                part.Clearcoat = 1f;
                part.ClearcoatRoughness = 0.05f;
                part.Opacity = 1f;
                part.BaseColor = new System.Numerics.Vector4(0.72f, 0.75f, 0.78f, 1f);
                break;
        }
    }

    public static bool IsBodyPaintMaterial(string text)
    {
        var value = text ?? "";
        if (Contains(value, "glass") || Contains(value, "light") || Contains(value, "interior")
            || Contains(value, "trim") || Contains(value, "grille") || Contains(value, "chrome")
            || Contains(value, "rubber") || Contains(value, "plastic") || Contains(value, "seat"))
            return false;
        var stem = Clean(value);
        return Contains(value, "roamer-material") || Contains(value, "roamer_ext") || Contains(value, "roamer_main")
            || Contains(value, "pickup-material") || Contains(value, "pickup_material")
            || stem.Equals("pickup", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("roamer", StringComparison.OrdinalIgnoreCase)
            || stem.StartsWith("roamer_ext", StringComparison.OrdinalIgnoreCase)
            || stem.StartsWith("roamer_main", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksPaint(string text) =>
        Contains(text, "main") || Contains(text, "paint") || Contains(text, "body") || Contains(text, "race_kit")
        || IsBodyPaintMaterial(text) || IsVehiclePaintMaterial(text);

    private static bool IsVehiclePaintMaterial(string text)
    {
        var value = Clean(text ?? "").ToLowerInvariant();
        if (value.Length == 0) return false;
        // etk800-material, etk800_001-material, roamer-material, and the other factory body paints.
        var stem = value;
        var cut = stem.IndexOfAny([' ', '/', '\\']);
        if (cut > 0) stem = stem[..cut];
        if (stem.EndsWith("_material", StringComparison.Ordinal)) stem = stem[..^9];
        return stem.Length >= 3 && stem.All(c => char.IsLetterOrDigit(c) || c == '_')
            && !stem.Contains("glass") && !stem.Contains("light") && !stem.Contains("interior");
    }

    private static System.Numerics.Vector4 Hex(int r, int g, int b) =>
        new(r / 255f, g / 255f, b / 255f, 1f);

    private static string Clean(string material)
    {
        var text = material.Trim().TrimStart('#');
        if (text.EndsWith("-material", StringComparison.OrdinalIgnoreCase))
            text = text[..^9];
        return text;
    }

    private static bool Contains(string text, string token) =>
        text.Contains(token, StringComparison.OrdinalIgnoreCase);
}
