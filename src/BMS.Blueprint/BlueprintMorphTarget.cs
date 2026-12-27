// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Blueprint;

/// <summary>Proportions and profile curves measured from a real 4-view car blueprint.</summary>
public sealed class BlueprintMorphTarget
{
    public float Length { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float WheelbaseRatio { get; set; }
    public float FrontOverhangRatio { get; set; }
    public float RearOverhangRatio { get; set; }
    public float HoodHeightRatio { get; set; }
    public float WindshieldBaseY { get; set; }
    public float RoofStartY { get; set; }
    public float RoofEndY { get; set; }
    public float RoofHeightRatio { get; set; }
    public float TrunkHeightRatio { get; set; }
    public float FrontAxleY { get; set; }
    public float RearAxleY { get; set; }
    public float WheelRadius { get; set; } = 0.33f;
    public float Track { get; set; }
    public bool HasRearSpoiler { get; set; }
    public string BodyClass { get; set; } = "Sedan";
    public string PreferredVehicle { get; set; } = "";
    public bool SportTrim { get; set; }
    public string PaintHex { get; set; } = "#1C4E8A";
    public float[] TargetTopZ { get; set; } = [];
    public float[] TargetHalfWidth { get; set; } = [];
}
