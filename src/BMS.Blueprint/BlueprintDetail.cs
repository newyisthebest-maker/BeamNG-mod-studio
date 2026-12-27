// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Blueprint;

/// <summary>A normalized box on one orthographic blueprint view. U runs left to right, V runs top to bottom.</summary>
public sealed class BlueprintDetailBox
{
    public float U0 { get; set; }
    public float V0 { get; set; }
    public float U1 { get; set; }
    public float V1 { get; set; }
    public float Width => Math.Max(0f, U1 - U0);
    public float Height => Math.Max(0f, V1 - V0);
    public float CenterU => (U0 + U1) * 0.5f;
    public float CenterV => (V0 + V1) * 0.5f;
}

/// <summary>Smooth 4-view measurements and small exterior details extracted from one blueprint sheet.</summary>
public sealed class BlueprintDetail
{
    public string SourcePath { get; set; } = "";
    public string BodyClass { get; set; } = "Sedan";
    public float Length { get; set; } = 4.6f;
    public float Width { get; set; } = 1.82f;
    public float Height { get; set; } = 1.46f;
    public float WheelRadius { get; set; } = 0.33f;
    public float WheelWidth { get; set; } = 0.245f;
    public float FrontAxleT { get; set; } = 0.20f;
    public float RearAxleT { get; set; } = 0.78f;
    public float WindshieldT { get; set; } = 0.32f;
    public float RoofStartT { get; set; } = 0.42f;
    public float RoofEndT { get; set; } = 0.70f;
    public float TrunkT { get; set; } = 0.82f;
    public bool ThreeBox { get; set; } = true;
    public float[] UpperRoofline { get; set; } = [];
    public float[] LowerRocker { get; set; } = [];
    public float[] WindowSill { get; set; } = [];
    public float[] GreenhouseTop { get; set; } = [];
    public float[] BodyHalfWidth { get; set; } = [];
    public float[] CabinHalfWidth { get; set; } = [];
    public bool[] GreenhouseMask { get; set; } = [];
    public string GrilleType { get; set; } = "single-hex";
    public string SpoilerType { get; set; } = "none";
    public string HoodFeature { get; set; } = "smooth";
    public int ExhaustCount { get; set; } = 2;
    public bool RoofRails { get; set; }
    public bool ArchCladding { get; set; }
    public string PaintHex { get; set; } = "#1C4E8A";
    public string AccentHex { get; set; } = "#C5CDD6";
    public string CaliperHex { get; set; } = "#C71A1A";
    public BlueprintDetailBox HeadlightLeft { get; set; } = new();
    public BlueprintDetailBox HeadlightRight { get; set; } = new();
    public BlueprintDetailBox TaillightLeft { get; set; } = new();
    public BlueprintDetailBox TaillightRight { get; set; } = new();
    public float GroundClearance { get; set; } = 0.14f;
}
