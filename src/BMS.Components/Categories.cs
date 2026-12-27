// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Components;

/// <summary>Functional role of a scene object. Categories carry BeamNG metadata, never a premade mesh.</summary>
public enum ComponentCategory
{
    Unclassified,
    BodyShell,
    Frame,
    Headlight,
    Taillight,
    TurnSignal,
    BrakeLight,
    Door,
    Hood,
    Trunk,
    Bumper,
    Fender,
    Wheel,
    Tire,
    Rim,
    Engine,
    Transmission,
    Suspension,
    Exhaust,
    SteeringWheel,
    Seat,
    Dashboard,
    Window,
    Mirror,
    Radiator,
    FuelTank,
    StructuralSupport,
    Wing,
    ControlSurface,
    Propeller,
    Rotor,
    JetThruster,
    LandingGear,
    Cockpit,
    TrailerHitch,
    HeavyArm
}

/// <summary>Structural material assigned to a component. Physics baselines live in BMS.JBeam.</summary>
public enum StructuralMaterial
{
    MildSteel,
    HighStrengthSteel,
    Aluminum,
    CarbonFiber,
    FiberglassPlastic,
    HeavyTubeSteel,
    TemperedGlass,
    Rubber
}

public enum ComponentSide
{
    Center,
    Left,
    Right
}

public enum EngineLayout { Inline, V, Flat, Rotary, Electric }
public enum HingeSide { Left, Right, Front, Rear }
public enum Drivetrain { Rwd, Fwd, Awd }
public enum TransmissionKind { Manual, Automatic, DualClutch, Sequential, Cvt }
public enum SuspensionKind { DoubleWishbone, MacPherson, MultiLink, SolidAxle, Leaf }
public enum AxisChoice { X, Y, Z }

/// <summary>Marks a numeric property with a unit label for the inspector.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class UnitAttribute : Attribute
{
    public UnitAttribute(string unit) => Unit = unit;
    public string Unit { get; }
}

public static class CategoryNames
{
    public static string Display(ComponentCategory category)
    {
        var raw = category.ToString();
        var chars = new List<char>();
        for (var i = 0; i < raw.Length; i++)
        {
            if (i > 0 && char.IsUpper(raw[i])) chars.Add(' ');
            chars.Add(raw[i]);
        }
        return new string(chars.ToArray());
    }

    public static bool TryParse(string text, out ComponentCategory category)
    {
        category = ComponentCategory.Unclassified;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var key = Normalize(text);
        foreach (var value in Enum.GetValues<ComponentCategory>())
        {
            if (Normalize(value.ToString()) == key)
            {
                category = value;
                return true;
            }
        }

        category = key switch
        {
            "body" or "bodyshell" or "shell" => ComponentCategory.BodyShell,
            "chassis" => ComponentCategory.Frame,
            "headlamp" or "headlight" => ComponentCategory.Headlight,
            "taillamp" => ComponentCategory.Taillight,
            "indicator" or "blinker" => ComponentCategory.TurnSignal,
            "brake" => ComponentCategory.BrakeLight,
            "bonnet" => ComponentCategory.Hood,
            "boot" => ComponentCategory.Trunk,
            "tyre" => ComponentCategory.Tire,
            "gearbox" => ComponentCategory.Transmission,
            "dash" => ComponentCategory.Dashboard,
            "glass" or "windshield" or "windscreen" => ComponentCategory.Window,
            "gastank" or "tank" => ComponentCategory.FuelTank,
            "brace" or "support" => ComponentCategory.StructuralSupport,
            "steering" => ComponentCategory.SteeringWheel,
            "wing" or "airfoil" => ComponentCategory.Wing,
            "aileron" or "elevator" or "rudder" or "flap" or "controlsurface" => ComponentCategory.ControlSurface,
            "propeller" or "prop" => ComponentCategory.Propeller,
            "rotor" => ComponentCategory.Rotor,
            "jet" or "thruster" or "jetthruster" => ComponentCategory.JetThruster,
            "landinggear" or "gearleg" => ComponentCategory.LandingGear,
            "cockpit" => ComponentCategory.Cockpit,
            "hitch" or "trailerhitch" => ComponentCategory.TrailerHitch,
            "arm" or "heavyarm" or "boom" => ComponentCategory.HeavyArm,
            _ => ComponentCategory.Unclassified
        };
        return category != ComponentCategory.Unclassified || key is "unclassified" or "none";
    }

    public static bool TryParseMaterial(string text, out StructuralMaterial material)
    {
        material = StructuralMaterial.MildSteel;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var key = Normalize(text);
        foreach (var value in Enum.GetValues<StructuralMaterial>())
        {
            if (Normalize(value.ToString()) == key)
            {
                material = value;
                return true;
            }
        }
        material = key switch
        {
            "steel" => StructuralMaterial.MildSteel,
            "hss" => StructuralMaterial.HighStrengthSteel,
            "alu" or "aluminium" => StructuralMaterial.Aluminum,
            "carbon" => StructuralMaterial.CarbonFiber,
            "fiberglass" or "plastic" or "fibreglass" => StructuralMaterial.FiberglassPlastic,
            "tube" => StructuralMaterial.HeavyTubeSteel,
            "glass" => StructuralMaterial.TemperedGlass,
            _ => StructuralMaterial.MildSteel
        };
        return key is "steel" or "hss" or "alu" or "aluminium" or "carbon" or "fiberglass" or "plastic" or "fibreglass" or "tube" or "glass";
    }

    public static string Normalize(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
}
