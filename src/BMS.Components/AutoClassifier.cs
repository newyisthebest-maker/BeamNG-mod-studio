// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Components;

/// <summary>World-space bounds of one object, in meters.</summary>
public readonly record struct BoundsInfo(float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ)
{
    public float SizeX => MaxX - MinX;
    public float SizeY => MaxY - MinY;
    public float SizeZ => MaxZ - MinZ;
    public float CenterX => (MinX + MaxX) * 0.5f;
    public float CenterY => (MinY + MaxY) * 0.5f;
    public float CenterZ => (MinZ + MaxZ) * 0.5f;
    public float Volume => MathF.Max(0f, SizeX) * MathF.Max(0f, SizeY) * MathF.Max(0f, SizeZ);
    public bool IsValid => SizeX >= 0 && SizeY >= 0 && SizeZ >= 0 && (SizeX + SizeY + SizeZ) > 1e-5f;
}

public sealed class ClassifyItem
{
    public string Name { get; set; } = "";
    public BoundsInfo Bounds { get; set; }
    public bool Locked { get; set; }
}

public sealed class ClassifyResult
{
    public ComponentCategory Category { get; set; }
    public ComponentSide Side { get; set; }
    public string Reason { get; set; } = "";
    public string PairId { get; set; } = "";
    public float Score { get; set; }
}

/// <summary>
/// Deterministic classifier. Scores object-name patterns, bounding-box proportions,
/// position inside the vehicle bounds, and left/right symmetry pairs.
/// A manual category always wins until the user asks to classify that object again.
/// </summary>
public static class AutoClassifier
{
    private static readonly (string Token, ComponentCategory Category)[] NameRules =
    {
        ("headlight", ComponentCategory.Headlight),
        ("headlamp", ComponentCategory.Headlight),
        ("taillight", ComponentCategory.Taillight),
        ("tail light", ComponentCategory.Taillight),
        ("taillamp", ComponentCategory.Taillight),
        ("turnsignal", ComponentCategory.TurnSignal),
        ("indicator", ComponentCategory.TurnSignal),
        ("blinker", ComponentCategory.TurnSignal),
        ("brakelight", ComponentCategory.BrakeLight),
        ("brake light", ComponentCategory.BrakeLight),
        ("steeringwheel", ComponentCategory.SteeringWheel),
        ("steering", ComponentCategory.SteeringWheel),
        ("dashboard", ComponentCategory.Dashboard),
        ("windshield", ComponentCategory.Window),
        ("windscreen", ComponentCategory.Window),
        ("fueltank", ComponentCategory.FuelTank),
        ("radiator", ComponentCategory.Radiator),
        ("transmission", ComponentCategory.Transmission),
        ("gearbox", ComponentCategory.Transmission),
        ("suspension", ComponentCategory.Suspension),
        ("wishbone", ComponentCategory.Suspension),
        ("exhaust", ComponentCategory.Exhaust),
        ("muffler", ComponentCategory.Exhaust),
        ("bodyshell", ComponentCategory.BodyShell),
        ("chassis", ComponentCategory.Frame),
        ("bumper", ComponentCategory.Bumper),
        ("fender", ComponentCategory.Fender),
        ("wheel", ComponentCategory.Wheel),
        ("tyre", ComponentCategory.Tire),
        ("tire", ComponentCategory.Tire),
        ("rim", ComponentCategory.Rim),
        ("engine", ComponentCategory.Engine),
        ("door", ComponentCategory.Door),
        ("hood", ComponentCategory.Hood),
        ("bonnet", ComponentCategory.Hood),
        ("trunk", ComponentCategory.Trunk),
        ("boot", ComponentCategory.Trunk),
        ("mirror", ComponentCategory.Mirror),
        ("window", ComponentCategory.Window),
        ("glass", ComponentCategory.Window),
        ("seat", ComponentCategory.Seat),
        ("dash", ComponentCategory.Dashboard),
        ("frame", ComponentCategory.Frame),
        ("body", ComponentCategory.BodyShell),
        ("shell", ComponentCategory.BodyShell),
        ("support", ComponentCategory.StructuralSupport),
        ("brace", ComponentCategory.StructuralSupport),
        ("tank", ComponentCategory.FuelTank),
        ("wing", ComponentCategory.Wing),
        ("aileron", ComponentCategory.ControlSurface),
        ("elevator", ComponentCategory.ControlSurface),
        ("rudder", ComponentCategory.ControlSurface),
        ("propeller", ComponentCategory.Propeller),
        ("rotor", ComponentCategory.Rotor),
        ("thruster", ComponentCategory.JetThruster),
        ("landinggear", ComponentCategory.LandingGear),
        ("cockpit", ComponentCategory.Cockpit),
        ("hitch", ComponentCategory.TrailerHitch),
        ("boom", ComponentCategory.HeavyArm)
    };

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "object", "mesh", "node", "cube", "plane", "cylinder", "group", "default",
        "component", "part", "untitled", "gameobject", "empty", "box", "primitive"
    };

    public static ClassifyResult ClassifyOne(ClassifyItem item, BoundsInfo vehicle)
    {
        var scores = new Dictionary<ComponentCategory, float>();
        var reasons = new Dictionary<ComponentCategory, string>();

        void Add(ComponentCategory category, float score, string reason)
        {
            scores.TryGetValue(category, out var current);
            scores[category] = current + score;
            if (!reasons.ContainsKey(category) || score >= 40)
                reasons[category] = reason;
        }

        var name = item.Name ?? "";
        var normalized = CategoryNames.Normalize(name);
        var generic = GenericNames.Contains(name.Trim()) || normalized.Length == 0 || GenericNames.Contains(normalized);
        if (!generic)
        {
            foreach (var (token, category) in NameRules)
            {
                var tokenKey = CategoryNames.Normalize(token);
                if (normalized.Contains(tokenKey, StringComparison.Ordinal))
                {
                    Add(category, 120, $"Name contains '{token}'.");
                    break;
                }
            }
        }

        var b = item.Bounds;
        if (b.IsValid && vehicle.IsValid)
        {
            var spansVehicle = b.SizeY > vehicle.SizeY * 0.72f && b.SizeX > vehicle.SizeX * 0.55f && b.SizeZ > vehicle.SizeZ * 0.45f;
            if (spansVehicle)
                Add(ComponentCategory.BodyShell, 90, "Bounds cover most of the vehicle.");

            var dims = new[] { b.SizeX, b.SizeY, b.SizeZ }.OrderBy(v => v).ToArray();
            var round = dims[2] > 1e-4f && dims[1] / dims[2] > 0.72f && dims[0] < dims[2] * 0.62f;
            var low = b.CenterZ < vehicle.MinZ + vehicle.SizeZ * 0.42f;
            var lateral = MathF.Abs(b.CenterX) > vehicle.SizeX * 0.22f;
            if (round && low && lateral && b.SizeZ < vehicle.SizeZ * 0.7f)
                Add(ComponentCategory.Wheel, 55, "Round, low, and outboard — typical wheel placement.");

            var front = vehicle.SizeY > 1e-4f && (b.CenterY - vehicle.MinY) / vehicle.SizeY < 0.22f;
            var rear = vehicle.SizeY > 1e-4f && (vehicle.MaxY - b.CenterY) / vehicle.SizeY < 0.22f;
            var upper = b.CenterZ > vehicle.MinZ + vehicle.SizeZ * 0.45f;
            var small = b.Volume < vehicle.Volume * 0.04f && b.SizeX < vehicle.SizeX * 0.45f;

            if (front && upper && small && lateral)
                Add(ComponentCategory.Headlight, 48, "Small part at a front upper corner.");
            if (rear && upper && small && lateral)
                Add(ComponentCategory.Taillight, 48, "Small part at a rear upper corner.");
            if (front && b.CenterZ < vehicle.MinZ + vehicle.SizeZ * 0.38f && b.SizeX > vehicle.SizeX * 0.45f)
                Add(ComponentCategory.Bumper, 42, "Wide low part at the front.");
            if (rear && b.CenterZ < vehicle.MinZ + vehicle.SizeZ * 0.38f && b.SizeX > vehicle.SizeX * 0.45f)
                Add(ComponentCategory.Bumper, 42, "Wide low part at the rear.");
            if (lateral && b.SizeY > vehicle.SizeY * 0.12f && b.SizeY < vehicle.SizeY * 0.38f && upper && b.SizeZ > vehicle.SizeZ * 0.25f)
                Add(ComponentCategory.Door, 36, "Tall side panel in the cabin region.");
            if (MathF.Abs(b.CenterX) < vehicle.SizeX * 0.18f && front && b.CenterZ > vehicle.MinZ + vehicle.SizeZ * 0.35f && b.SizeY < vehicle.SizeY * 0.4f && !small)
                Add(ComponentCategory.Hood, 28, "Centered panel over the front.");
            var thin = dims[0] < 0.08f && dims[2] > 0.25f;
            if (thin && upper)
                Add(ComponentCategory.Window, 34, "Thin upright panel in the upper body.");
            if (MathF.Abs(b.CenterX) < vehicle.SizeX * 0.2f && b.CenterZ < vehicle.MinZ + vehicle.SizeZ * 0.55f &&
                b.SizeX < vehicle.SizeX * 0.55f && b.SizeY < vehicle.SizeY * 0.35f && b.CenterY < vehicle.CenterY)
                Add(ComponentCategory.Engine, 26, "Centered block in the front half, below the beltline.");
        }

        if (scores.Count == 0)
        {
            return new ClassifyResult
            {
                Category = ComponentCategory.Unclassified,
                Side = SideOf(item.Bounds, vehicle),
                Reason = "No name, size, or position rule was confident.",
                Score = 0
            };
        }

        var best = scores.OrderByDescending(kv => kv.Value).First();
        if (best.Value < 24f)
        {
            return new ClassifyResult
            {
                Category = ComponentCategory.Unclassified,
                Side = SideOf(item.Bounds, vehicle),
                Reason = "Best rule scored too low to classify.",
                Score = best.Value
            };
        }

        return new ClassifyResult
        {
            Category = best.Key,
            Side = SideFromName(name) ?? SideOf(item.Bounds, vehicle),
            Reason = reasons[best.Key],
            Score = best.Value
        };
    }

    /// <summary>Classifies a set and then pairs mirrored left/right objects.</summary>
    public static List<ClassifyResult> ClassifyAll(IReadOnlyList<ClassifyItem> items, BoundsInfo vehicle, bool respectLocks)
    {
        var results = new List<ClassifyResult>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (respectLocks && items[i].Locked)
            {
                results.Add(new ClassifyResult
                {
                    Category = ComponentCategory.Unclassified,
                    Side = SideOf(items[i].Bounds, vehicle),
                    Reason = "Skipped because the category was set manually.",
                    Score = -1
                });
                continue;
            }
            results.Add(ClassifyOne(items[i], vehicle));
        }

        PairSides(items, results, vehicle);
        return results;
    }

    private static void PairSides(IReadOnlyList<ClassifyItem> items, List<ClassifyResult> results, BoundsInfo vehicle)
    {
        var pair = 1;
        var used = new bool[items.Count];
        var width = vehicle.IsValid ? MathF.Max(vehicle.SizeX, 0.2f) : 1f;
        for (var i = 0; i < items.Count; i++)
        {
            if (used[i] || results[i].Score < 0) continue;
            if (results[i].Category is ComponentCategory.Unclassified or ComponentCategory.BodyShell or ComponentCategory.Frame)
                continue;
            for (var j = i + 1; j < items.Count; j++)
            {
                if (used[j] || results[j].Score < 0) continue;
                if (results[i].Category != results[j].Category) continue;
                var a = items[i].Bounds;
                var b = items[j].Bounds;
                if (!a.IsValid || !b.IsValid) continue;
                if (MathF.Sign(a.CenterX) == MathF.Sign(b.CenterX) && MathF.Abs(a.CenterX) > 0.04f && MathF.Abs(b.CenterX) > 0.04f)
                    continue;
                if (MathF.Abs(a.CenterX + b.CenterX) > MathF.Max(0.06f, width * 0.08f)) continue;
                if (MathF.Abs(a.CenterY - b.CenterY) > 0.15f) continue;
                if (MathF.Abs(a.CenterZ - b.CenterZ) > 0.15f) continue;
                if (!Similar(a.SizeX, b.SizeX) || !Similar(a.SizeY, b.SizeY) || !Similar(a.SizeZ, b.SizeZ)) continue;

                var id = $"pair-{pair:00}";
                pair++;
                results[i].PairId = id;
                results[j].PairId = id;
                results[i].Side = a.CenterX >= 0 ? ComponentSide.Left : ComponentSide.Right;
                results[j].Side = b.CenterX >= 0 ? ComponentSide.Left : ComponentSide.Right;
                results[i].Reason += " Paired with a mirrored object.";
                results[j].Reason += " Paired with a mirrored object.";
                used[i] = used[j] = true;
                break;
            }
        }
    }

    private static bool Similar(float a, float b)
    {
        var m = MathF.Max(MathF.Max(a, b), 1e-4f);
        return MathF.Abs(a - b) / m <= 0.22f;
    }

    public static ComponentSide SideOf(BoundsInfo bounds, BoundsInfo vehicle)
    {
        if (!bounds.IsValid) return ComponentSide.Center;
        var threshold = vehicle.IsValid ? MathF.Max(0.05f, vehicle.SizeX * 0.06f) : 0.05f;
        if (bounds.CenterX > threshold) return ComponentSide.Left;
        if (bounds.CenterX < -threshold) return ComponentSide.Right;
        return ComponentSide.Center;
    }

    private static ComponentSide? SideFromName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("left") || n.EndsWith("_l") || n.EndsWith(".l") || n.EndsWith("-l") || n.Contains("_l_") || n.Contains(" l "))
            return ComponentSide.Left;
        if (n.Contains("right") || n.EndsWith("_r") || n.EndsWith(".r") || n.EndsWith("-r") || n.Contains("_r_") || n.Contains(" r "))
            return ComponentSide.Right;
        return null;
    }
}
