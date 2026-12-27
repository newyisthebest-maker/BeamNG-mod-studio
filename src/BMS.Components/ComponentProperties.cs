// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Text.Json.Serialization;

namespace BMS.Components;

/// <summary>Base of every category property bag. Side and pair id support left/right symmetry.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(UnclassifiedProperties), "unclassified")]
[JsonDerivedType(typeof(BodyShellProperties), "bodyShell")]
[JsonDerivedType(typeof(FrameProperties), "frame")]
[JsonDerivedType(typeof(HeadlightProperties), "headlight")]
[JsonDerivedType(typeof(TaillightProperties), "taillight")]
[JsonDerivedType(typeof(TurnSignalProperties), "turnSignal")]
[JsonDerivedType(typeof(BrakeLightProperties), "brakeLight")]
[JsonDerivedType(typeof(DoorProperties), "door")]
[JsonDerivedType(typeof(HoodProperties), "hood")]
[JsonDerivedType(typeof(TrunkProperties), "trunk")]
[JsonDerivedType(typeof(BumperProperties), "bumper")]
[JsonDerivedType(typeof(FenderProperties), "fender")]
[JsonDerivedType(typeof(WheelProperties), "wheel")]
[JsonDerivedType(typeof(TireProperties), "tire")]
[JsonDerivedType(typeof(RimProperties), "rim")]
[JsonDerivedType(typeof(EngineProperties), "engine")]
[JsonDerivedType(typeof(TransmissionProperties), "transmission")]
[JsonDerivedType(typeof(SuspensionProperties), "suspension")]
[JsonDerivedType(typeof(ExhaustProperties), "exhaust")]
[JsonDerivedType(typeof(SteeringWheelProperties), "steeringWheel")]
[JsonDerivedType(typeof(SeatProperties), "seat")]
[JsonDerivedType(typeof(DashboardProperties), "dashboard")]
[JsonDerivedType(typeof(WindowProperties), "window")]
[JsonDerivedType(typeof(MirrorProperties), "mirror")]
[JsonDerivedType(typeof(RadiatorProperties), "radiator")]
[JsonDerivedType(typeof(FuelTankProperties), "fuelTank")]
[JsonDerivedType(typeof(StructuralSupportProperties), "structuralSupport")]
[JsonDerivedType(typeof(WingProperties), "wing")]
[JsonDerivedType(typeof(ControlSurfaceProperties), "controlSurface")]
[JsonDerivedType(typeof(PropellerProperties), "propeller")]
[JsonDerivedType(typeof(RotorProperties), "rotor")]
[JsonDerivedType(typeof(JetThrusterProperties), "jetThruster")]
[JsonDerivedType(typeof(LandingGearProperties), "landingGear")]
[JsonDerivedType(typeof(CockpitProperties), "cockpit")]
[JsonDerivedType(typeof(TrailerHitchProperties), "trailerHitch")]
[JsonDerivedType(typeof(HeavyArmProperties), "heavyArm")]
public abstract class ComponentProperties
{
    public ComponentSide Side { get; set; } = ComponentSide.Center;
    public string SymmetryPairId { get; set; } = "";
    public string Notes { get; set; } = "";
}

public sealed class UnclassifiedProperties : ComponentProperties { }

public sealed class BodyShellProperties : ComponentProperties
{
    public string PaintColor { get; set; } = "#2E5AAC";
    [Unit("mm")] public double PanelThicknessMm { get; set; } = 0.8;
    public double DragCoefficient { get; set; } = 0.32;
}

public sealed class FrameProperties : ComponentProperties
{
    [Unit("mm")] public double RailSectionMm { get; set; } = 40;
    [Unit("mm")] public double WallThicknessMm { get; set; } = 2.0;
    public int CrossmemberCount { get; set; } = 4;
}

public sealed class HeadlightProperties : ComponentProperties
{
    public string Color { get; set; } = "#FFF4D6";
    public double Brightness { get; set; } = 1.0;
    [Unit("m")] public double BeamRange { get; set; } = 45;
    public bool LowBeam { get; set; } = true;
    public bool HighBeam { get; set; } = true;
}

public sealed class TaillightProperties : ComponentProperties
{
    public string Color { get; set; } = "#FF2A2A";
    public double Brightness { get; set; } = 0.8;
    public bool RunningLight { get; set; } = true;
}

public sealed class TurnSignalProperties : ComponentProperties
{
    public string Color { get; set; } = "#FFB000";
    [Unit("Hz")] public double BlinkRateHz { get; set; } = 1.5;
}

public sealed class BrakeLightProperties : ComponentProperties
{
    public string Color { get; set; } = "#FF1010";
    public double Brightness { get; set; } = 1.2;
    public bool CenterHighMount { get; set; }
}

public sealed class DoorProperties : ComponentProperties
{
    public HingeSide HingeSide { get; set; } = HingeSide.Front;
    [Unit("deg")] public double OpenAngle { get; set; } = 65;
    [Unit("N")] public double DetachStrength { get; set; } = 18000;
    [Unit("m")] public double WindowHeight { get; set; } = 0.38;
}

public sealed class HoodProperties : ComponentProperties
{
    public HingeSide HingeEdge { get; set; } = HingeSide.Rear;
    [Unit("deg")] public double OpenAngle { get; set; } = 55;
    [Unit("N")] public double DetachStrength { get; set; } = 12000;
}

public sealed class TrunkProperties : ComponentProperties
{
    public HingeSide HingeEdge { get; set; } = HingeSide.Front;
    [Unit("deg")] public double OpenAngle { get; set; } = 70;
    [Unit("N")] public double DetachStrength { get; set; } = 10000;
}

public sealed class BumperProperties : ComponentProperties
{
    public bool IsFront { get; set; } = true;
    [Unit("mm")] public double ThicknessMm { get; set; } = 3;
    public double ImpactRating { get; set; } = 1.0;
}

public sealed class FenderProperties : ComponentProperties
{
    [Unit("m")] public double Flare { get; set; } = 0.02;
    [Unit("mm")] public double ThicknessMm { get; set; } = 0.8;
}

public sealed class WheelProperties : ComponentProperties
{
    [Unit("m")] public double Diameter { get; set; } = 0.66;
    [Unit("m")] public double Width { get; set; } = 0.235;
    [Unit("m")] public double Offset { get; set; } = 0.035;
    [Unit("%")] public double TireProfile { get; set; } = 40;
}

public sealed class TireProperties : ComponentProperties
{
    [Unit("m")] public double OuterDiameter { get; set; } = 0.66;
    [Unit("m")] public double Width { get; set; } = 0.235;
    [Unit("%")] public double ProfileRatio { get; set; } = 40;
    [Unit("psi")] public double PressurePsi { get; set; } = 32;
}

public sealed class RimProperties : ComponentProperties
{
    [Unit("in")] public double DiameterInches { get; set; } = 18;
    [Unit("in")] public double WidthInches { get; set; } = 8.5;
    [Unit("m")] public double Offset { get; set; } = 0.035;
    public int BoltCount { get; set; } = 5;
}

public sealed class EngineProperties : ComponentProperties
{
    public EngineLayout Layout { get; set; } = EngineLayout.Inline;
    public int Cylinders { get; set; } = 4;
    [Unit("L")] public double DisplacementLiters { get; set; } = 2.0;
    [Unit("hp")] public double TargetHorsepower { get; set; } = 200;
    [Unit("rpm")] public double RedlineRpm { get; set; } = 6500;
}

public sealed class TransmissionProperties : ComponentProperties
{
    public TransmissionKind Kind { get; set; } = TransmissionKind.Manual;
    public int Gears { get; set; } = 6;
    public Drivetrain Drivetrain { get; set; } = Drivetrain.Awd;
}

public sealed class SuspensionProperties : ComponentProperties
{
    public SuspensionKind Kind { get; set; } = SuspensionKind.MacPherson;
    [Unit("mm")] public double TravelMm { get; set; } = 140;
    [Unit("N/m")] public double SpringRate { get; set; } = 35000;
    public double Damper { get; set; } = 2500;
}

public sealed class ExhaustProperties : ComponentProperties
{
    [Unit("m")] public double TipDiameter { get; set; } = 0.07;
    [Unit("m")] public double Length { get; set; } = 2.4;
    public ComponentSide ExitSide { get; set; } = ComponentSide.Right;
}

public sealed class SteeringWheelProperties : ComponentProperties
{
    [Unit("m")] public double Diameter { get; set; } = 0.36;
    public AxisChoice RotationAxis { get; set; } = AxisChoice.Y;
    [Unit("deg")] public double MaxAngle { get; set; } = 450;
    [Unit("m")] public double CameraOffsetX { get; set; } = 0.0;
    [Unit("m")] public double CameraOffsetY { get; set; } = -0.35;
    [Unit("m")] public double CameraOffsetZ { get; set; } = 0.15;
}

public sealed class SeatProperties : ComponentProperties
{
    public bool IsDriver { get; set; } = true;
    [Unit("m")] public double CameraOffsetX { get; set; } = 0.0;
    [Unit("m")] public double CameraOffsetY { get; set; } = -0.15;
    [Unit("m")] public double CameraOffsetZ { get; set; } = 0.55;
    [Unit("deg")] public double ReclineDegrees { get; set; } = 12;
}

public sealed class DashboardProperties : ComponentProperties
{
    public bool HasGauges { get; set; } = true;
    [Unit("m")] public double CameraOffsetX { get; set; } = 0.0;
    [Unit("m")] public double CameraOffsetY { get; set; } = -0.40;
    [Unit("m")] public double CameraOffsetZ { get; set; } = 0.20;
}

public sealed class WindowProperties : ComponentProperties
{
    public double Tint { get; set; } = 0.15;
    [Unit("mm")] public double ThicknessMm { get; set; } = 4.5;
    public bool IsWindshield { get; set; }
}

public sealed class MirrorProperties : ComponentProperties
{
    [Unit("deg")] public double FieldOfView { get; set; } = 40;
}

public sealed class RadiatorProperties : ComponentProperties
{
    [Unit("m")] public double Width { get; set; } = 0.65;
    [Unit("m")] public double Height { get; set; } = 0.40;
    [Unit("m")] public double Thickness { get; set; } = 0.04;
    public double CoolingCapacity { get; set; } = 1.0;
}

public sealed class FuelTankProperties : ComponentProperties
{
    [Unit("L")] public double CapacityLiters { get; set; } = 60;
}

public sealed class StructuralSupportProperties : ComponentProperties
{
    [Unit("mm")] public double SectionMm { get; set; } = 30;
    [Unit("mm")] public double ThicknessMm { get; set; } = 2;
    public string Role { get; set; } = "Brace";
}

public sealed class WingProperties : ComponentProperties
{
    public double LiftCoef { get; set; } = 0.8;
    public double DragCoef { get; set; } = 0.04;
    [Unit("deg")] public double StallAngle { get; set; } = 16;
}

public sealed class ControlSurfaceProperties : ComponentProperties
{
    public string Surface { get; set; } = "Aileron";
    [Unit("deg")] public double MaxDeflection { get; set; } = 20;
}

public sealed class PropellerProperties : ComponentProperties
{
    public int Blades { get; set; } = 2;
    [Unit("m")] public double Diameter { get; set; } = 1.8;
}

public sealed class RotorProperties : ComponentProperties
{
    public int Blades { get; set; } = 2;
    [Unit("m")] public double Diameter { get; set; } = 8;
}

public sealed class JetThrusterProperties : ComponentProperties
{
    [Unit("kN")] public double ThrustKn { get; set; } = 12;
}

public sealed class LandingGearProperties : ComponentProperties
{
    public bool Retractable { get; set; }
    [Unit("m")] public double Travel { get; set; } = 0.25;
}

public sealed class CockpitProperties : ComponentProperties
{
    public int Seats { get; set; } = 2;
}

public sealed class TrailerHitchProperties : ComponentProperties
{
    [Unit("kN")] public double RatingKn { get; set; } = 20;
}

public sealed class HeavyArmProperties : ComponentProperties
{
    [Unit("m")] public double Reach { get; set; } = 4;
    [Unit("deg")] public double Swing { get; set; } = 90;
}

/// <summary>Creates the default property bag for a category and copies shared fields across a category change.</summary>
public static class ComponentPropertyFactory
{
    public static ComponentProperties Create(ComponentCategory category) => category switch
    {
        ComponentCategory.BodyShell => new BodyShellProperties(),
        ComponentCategory.Frame => new FrameProperties(),
        ComponentCategory.Headlight => new HeadlightProperties(),
        ComponentCategory.Taillight => new TaillightProperties(),
        ComponentCategory.TurnSignal => new TurnSignalProperties(),
        ComponentCategory.BrakeLight => new BrakeLightProperties(),
        ComponentCategory.Door => new DoorProperties(),
        ComponentCategory.Hood => new HoodProperties(),
        ComponentCategory.Trunk => new TrunkProperties(),
        ComponentCategory.Bumper => new BumperProperties(),
        ComponentCategory.Fender => new FenderProperties(),
        ComponentCategory.Wheel => new WheelProperties(),
        ComponentCategory.Tire => new TireProperties(),
        ComponentCategory.Rim => new RimProperties(),
        ComponentCategory.Engine => new EngineProperties(),
        ComponentCategory.Transmission => new TransmissionProperties(),
        ComponentCategory.Suspension => new SuspensionProperties(),
        ComponentCategory.Exhaust => new ExhaustProperties(),
        ComponentCategory.SteeringWheel => new SteeringWheelProperties(),
        ComponentCategory.Seat => new SeatProperties(),
        ComponentCategory.Dashboard => new DashboardProperties(),
        ComponentCategory.Window => new WindowProperties(),
        ComponentCategory.Mirror => new MirrorProperties(),
        ComponentCategory.Radiator => new RadiatorProperties(),
        ComponentCategory.FuelTank => new FuelTankProperties(),
        ComponentCategory.StructuralSupport => new StructuralSupportProperties(),
        ComponentCategory.Wing => new WingProperties(),
        ComponentCategory.ControlSurface => new ControlSurfaceProperties(),
        ComponentCategory.Propeller => new PropellerProperties(),
        ComponentCategory.Rotor => new RotorProperties(),
        ComponentCategory.JetThruster => new JetThrusterProperties(),
        ComponentCategory.LandingGear => new LandingGearProperties(),
        ComponentCategory.Cockpit => new CockpitProperties(),
        ComponentCategory.TrailerHitch => new TrailerHitchProperties(),
        ComponentCategory.HeavyArm => new HeavyArmProperties(),
        _ => new UnclassifiedProperties()
    };

    public static ComponentProperties Replace(ComponentCategory category, ComponentProperties? previous)
    {
        var next = Create(category);
        if (previous != null)
        {
            next.Side = previous.Side;
            next.SymmetryPairId = previous.SymmetryPairId;
            next.Notes = previous.Notes;
        }
        return next;
    }

    public static StructuralMaterial DefaultMaterial(ComponentCategory category) => category switch
    {
        ComponentCategory.Window => StructuralMaterial.TemperedGlass,
        ComponentCategory.Tire => StructuralMaterial.Rubber,
        ComponentCategory.Wheel or ComponentCategory.Rim => StructuralMaterial.Aluminum,
        ComponentCategory.Headlight or ComponentCategory.Taillight or ComponentCategory.TurnSignal or ComponentCategory.BrakeLight
            => StructuralMaterial.FiberglassPlastic,
        ComponentCategory.Bumper or ComponentCategory.Dashboard or ComponentCategory.Seat => StructuralMaterial.FiberglassPlastic,
        ComponentCategory.Frame or ComponentCategory.StructuralSupport => StructuralMaterial.HighStrengthSteel,
        ComponentCategory.Engine or ComponentCategory.Transmission => StructuralMaterial.Aluminum,
        _ => StructuralMaterial.MildSteel
    };
}
