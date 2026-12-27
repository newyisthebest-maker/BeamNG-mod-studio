// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Blueprint;

public enum BlueprintViewKind
{
    Side,
    Front,
    Top,
    Rear
}

/// <summary>One cropped view on a blueprint sheet. Crop values are pixels in the source image.</summary>
public sealed class BlueprintView
{
    public BlueprintViewKind Kind { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double MetersPerPixelU { get; set; }
    public double MetersPerPixelV { get; set; }
    public bool Visible { get; set; } = true;
    public bool FlipU { get; set; }
    public bool FlipV { get; set; }
    /// <summary>PNG of the cropped view after the watermark threshold. Alpha is 0 on removed background.</summary>
    public byte[] ProcessedPng { get; set; } = Array.Empty<byte>();

    public bool IsCalibrated => MetersPerPixelU > 0 && MetersPerPixelV > 0 && Width > 1 && Height > 1;
}

/// <summary>
/// A loaded 4-view blueprint sheet plus calibration. Stored on the project so the viewport can draw reference planes.
/// </summary>
public sealed class BlueprintSheet
{
    public string SourceFileName { get; set; } = "";
    public int SourceWidth { get; set; }
    public int SourceHeight { get; set; }
    /// <summary>PNG re-encode of the source image so crops can be edited after the original file moves.</summary>
    public byte[] SourcePng { get; set; } = Array.Empty<byte>();
    /// <summary>Luminance threshold from 0 to 1. Brighter, low-saturation pixels become transparent.</summary>
    public float WatermarkThreshold { get; set; } = 0.86f;
    public double LengthMm { get; set; }
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double WheelbaseMm { get; set; }
    public double TrackWidthMm { get; set; }
    /// <summary>True when the nose is on the left edge of the side-view crop.</summary>
    public bool FrontOnLeft { get; set; } = true;
    public bool ShowOverlays { get; set; } = true;
    public string CalibrationNote { get; set; } = "";
    public List<BlueprintView> Views { get; set; } = new();

    public BlueprintView? Find(BlueprintViewKind kind) => Views.FirstOrDefault(v => v.Kind == kind);

    public bool IsCalibrated =>
        LengthMm > 0 && WidthMm > 0 && HeightMm > 0 && Views.Count == 4 && Views.All(v => v.IsCalibrated);
}
