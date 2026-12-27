// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Geometry;

/// <summary>Keeps a BeamNG starter car on the clean stock showroom trim.</summary>
public static class BeamNGStockFilter
{
    private static readonly string[] Tokens =
    {
        "_kit_", "_wide", "_rally", "_race", "_custom", "_alt", "_drift", "_drag", "_police", "_taxi",
        "_neon", "_broken", "_dmg", "_rollcage", "_skidplate", "_lightpod", "_roofscoop", "_mudflap",
        "_visor", "_eyelid", "_decals", "_ton", "_cf", "collision", "_cut", "_stripped", "_tube"
    };

    private static readonly string[] MechanicalTokens =
    {
        "_halfshaft", "_tierod", "_swaybar", "_lowerarm", "_upperarm", "_trailingarm", "_coilover",
        "_strut", "_subframe", "_fueltank", "_diff", "_hub", "_brake", "_driveshaft", "_needle_",
        "_switch_", "_pedal", "_shifter", "_wiper_motor", "_radiator", "_intercooler_pipe", "_ecu",
        "_battery", "halfshaft", "tierod", "swaybar", "driveshaft"
    };

    private static readonly string[] ShowroomExclude =
    {
        "wagon", "cup", "scope", "roofscoop", "roundlight", "rally", "falre", "flare", "custom",
        "widebody", "offroad", "race", "raceing", "racing", "drift", "damaged", "skidplate", "mudflap",
        "neon", "police", "partition", "sunstrip", "rollcage", "cage", "beacon", "lightbar", "taxi",
        "antenna", "bullbar", "pushbar", "roofrack", "spare_wheel", "watertank", "fuel_cell", "shackle",
        "swingmount", "canards", "splitter", "diffuser", "amateur", "stripped", "roofrack", "roof_rack"
    };

    public static bool IsFactoryMesh(string nodeName, IReadOnlySet<string> factoryMeshes)
    {
        if (factoryMeshes.Count == 0 || string.IsNullOrWhiteSpace(nodeName)) return false;
        var node = NormalizeMeshName(nodeName);
        if (factoryMeshes.Contains(nodeName) || factoryMeshes.Contains(node)) return true;
        foreach (var mesh in factoryMeshes)
        {
            if (node.Equals(NormalizeMeshName(mesh), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static string NormalizeMeshName(string name)
    {
        var text = (name ?? "").Trim();
        if (text.EndsWith("-mesh", StringComparison.OrdinalIgnoreCase))
            text = text[..^5];
        if (text.EndsWith("_mesh", StringComparison.OrdinalIgnoreCase))
            text = text[..^5];
        return text;
    }

    public static bool IsHubLocator(string name)
    {
        var text = name.ToLowerInvariant();
        if (text.Contains("light") || text.Contains("steer")) return false;
        // Driveshafts, halfshafts, struts, and arms can sit mid-chassis and must not place a wheel.
        if (text.Contains("driveshaft") || text.Contains("halfshaft") || text.Contains("strut") || text.Contains("arm"))
            return false;
        return text.Contains("hub") || text.Contains("brake") || text.Contains("rotor")
            || text.Contains("drum") || text.Contains("spindle");
    }

    public static bool IsDamagedMesh(string name)
    {
        var text = (name ?? "").ToLowerInvariant();
        return text.Contains("_dmg") || text.Contains("damaged") || text.Contains("_broken");
    }

    public static bool IsInternalStructure(string name)
    {
        var text = (name ?? "").ToLowerInvariant();
        return text.Contains("bumperbar") || text.Contains("bumper_bar") || text.Contains("crashbar")
            || text.Contains("collision") || text == "coll" || text.EndsWith("_coll") || text.Contains("_coll_");
    }

    public static bool KeepStockNode(string name, bool includeMechanical = false, bool sportTrim = false, bool sedan = false)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var text = name.ToLowerInvariant();
        if (text.Contains("collision") || text == "coll" || text.EndsWith("_coll") || text.Contains("_coll_") || text.StartsWith("coll_"))
            return false;
        if (!includeMechanical && IsMechanicalNode(text))
            return false;
        foreach (var token in Tokens)
        {
            if (text.Contains(token))
                return false;
        }
        foreach (var token in ShowroomExclude)
        {
            if (HasToken(text, token))
                return false;
        }
        if (text.Contains("_dmg") || text.Contains("damaged"))
            return false;
        if (HasToken(text, "cut") || HasToken(text, "load") || HasToken(text, "sign") || HasToken(text, "cup"))
            return false;
        if (sedan && (text.Contains("wagon") || text.Contains("tailgate")))
            return false;
        if (!sportTrim && (HasToken(text, "splitter") || text.Contains("spoiler_sport") || text.Contains("hood_sport") || text.Contains("hood_scoop")))
            return false;
        // Sport configs still must not keep rally lamps, roof scoops, or fender flares.
        if (text.Contains("rallylight") || text.Contains("roundlight") || text.Contains("roof_scope") || text.Contains("roofscoop") || text.Contains("falre") || text.Contains("flare"))
            return false;
        if (text.Contains("coll") && (text.Contains("mesh") || text.Contains("body") || text.Contains("colmesh")))
            return false;
        return true;
    }

    /// <summary>Keeps one hood, bumper, and trunk so variant meshes never occupy the same space.</summary>
    public static List<T> SelectStockVariants<T>(IEnumerable<T> parts, Func<T, string> nameOf, bool sportTrim)
    {
        var list = parts.ToList();
        var names = list.Select(nameOf).Select(n => n.ToLowerInvariant()).ToList();
        var hasSportHood = names.Any(n => n.Contains("hood_sport") || n.Contains("hood_scoop"));
        var kept = new List<T>();
        var seenSlot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in list)
        {
            var name = nameOf(part).ToLowerInvariant();
            if (sportTrim && hasSportHood && IsPlainHood(name))
                continue;
            if (!sportTrim && (name.Contains("hood_sport") || name.Contains("hood_scoop") || name.Contains("spoiler_sport")))
                continue;
            var slot = VariantSlot(name);
            if (slot != null && !seenSlot.Add(slot))
                continue;
            kept.Add(part);
        }
        return kept;
    }

    private static bool IsPlainHood(string name) =>
        name.Contains("hood") && !name.Contains("sport") && !name.Contains("scoop") && !name.Contains("vent");

    private static string? VariantSlot(string name)
    {
        if (name.Contains("hood") && !name.Contains("scoop") && !name.Contains("liner") && !name.Contains("insulation") && !name.Contains("sport"))
            return "hood";
        if (name.Contains("hood_sport") || name.Contains("hood") && name.Contains("sport"))
            return "hood_sport";
        if (name.Contains("bumper_f") || name.Contains("bumperf") || name.Contains("front_bumper"))
            return "bumper_f";
        if (name.Contains("bumper_r") || name.Contains("bumperr") || name.Contains("rear_bumper"))
            return "bumper_r";
        if ((name.Contains("trunk") || name.Contains("tailgate")) && !name.Contains("light") && !name.Contains("liner"))
            return "trunk";
        return null;
    }

    private static bool HasToken(string text, string token)
    {
        var start = 0;
        while (true)
        {
            var at = text.IndexOf(token, start, StringComparison.Ordinal);
            if (at < 0) return false;
            var before = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
            var end = at + token.Length;
            var after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after) return true;
            start = at + 1;
        }
    }

    public static bool IsMechanicalNode(string name)
    {
        var text = name.ToLowerInvariant();
        foreach (var token in MechanicalTokens)
        {
            if (text.Contains(token))
                return true;
        }
        return false;
    }

    public static bool IsFixtureNode(string name)
    {
        var tab = FixtureTab(name);
        return tab != null;
    }

    public static string? FixtureTab(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var text = name.ToLowerInvariant();
        if (text.Contains("collision") || text.Contains("_broken") || text.Contains("_dmg") || text.Contains("_coll"))
            return null;
        if (ContainsAny(text, "headlight", "foglight", "fog_light", "lightpod"))
            return "Headlights";
        if (ContainsAny(text, "taillight", "tail_light", "trunklight", "chmsl"))
            return "Taillights";
        if (text.Contains("grille") || text.Contains("grill"))
            return "Grilles";
        if (ContainsAny(text, "spoiler", "roofspoiler") || (text.Contains("wing") && !text.Contains("steering") && !text.Contains("window")))
            return "Spoilers";
        if (text.Contains("mirror"))
            return "Mirrors";
        if (text.Contains("exhaust") || text.Contains("muffler"))
            return "Exhausts";
        if (ContainsAny(text, "roofscoop", "roof_scoop", "sideskirt", "side_skirt", "diffuser", "splitter", "lip_f", "hoodvent", "hood_vent", "scoop"))
            return "Scoops";
        if (ContainsAny(text, "wheel", "rim", "tire", "tyre", "steelwheel") && !text.Contains("steering"))
            return "Wheels";
        if (text.Contains("lightbar") || text.Contains("police"))
            return "Headlights";
        return null;
    }

    public static bool IsPaired(string name)
    {
        var text = name.ToLowerInvariant();
        return text.EndsWith("_l") || text.EndsWith("_r") || text.Contains("_l_") || text.Contains("_r_")
            || text.EndsWith("_left") || text.EndsWith("_right") || text.Contains("headlight_l") || text.Contains("headlight_r")
            || text.Contains("taillight_l") || text.Contains("taillight_r") || text.Contains("mirror_l") || text.Contains("mirror_r");
    }

    public static float OutwardY(string tab) => tab switch
    {
        "Headlights" or "Grilles" => -1f,
        "Taillights" or "Spoilers" or "Exhausts" => 1f,
        _ => 0f
    };

    private static bool ContainsAny(string text, params string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (text.Contains(token)) return true;
        }
        return false;
    }
}
