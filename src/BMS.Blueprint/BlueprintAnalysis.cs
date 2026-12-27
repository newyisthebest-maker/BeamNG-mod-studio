// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Blueprint;

/// <summary>One station along the vehicle length. Station 0 is the nose, 1 is the tail. Values are meters.</summary>
public sealed class LengthStation
{
    public float Station { get; set; }
    public float RoofZ { get; set; }
    public float FloorZ { get; set; }
    public float HalfWidth { get; set; }
}

/// <summary>Half-width of the front or rear view at a normalized height.</summary>
public sealed class HeightStation
{
    public float Height01 { get; set; }
    public float HalfWidth { get; set; }
}

public sealed class DetectedWheel
{
    public float CenterY { get; set; }
    public float CenterZ { get; set; }
    public float Radius { get; set; }
    public bool Manual { get; set; }
}

/// <summary>Silhouettes and wheel circles extracted from a calibrated 4-view sheet.</summary>
public sealed class BlueprintAnalysis
{
    public List<LengthStation> Side { get; set; } = new();
    public List<LengthStation> Top { get; set; } = new();
    public List<HeightStation> Front { get; set; } = new();
    public List<HeightStation> Rear { get; set; } = new();
    public DetectedWheel FrontWheel { get; set; } = new();
    public DetectedWheel RearWheel { get; set; } = new();
    public string Note { get; set; } = "";
    public string PaintHex { get; set; } = "";
    public int SideSpanX { get; set; }
    public int SideSpanY { get; set; }
    public bool HasSide => Side.Count >= 4;
}
