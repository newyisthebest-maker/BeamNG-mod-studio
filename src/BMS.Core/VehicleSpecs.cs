// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Core;

public enum SpecSource
{
    UserEntered,
    Estimated,
    VerifiedPublic
}

public enum InteriorBuildMode
{
    AutoGenerate,
    ReferencePhoto,
    EmptyCabin
}

public enum SeatingLayout
{
    TwoSeater,
    FourFiveSeat,
    TruckCab,
    StrippedRace
}

public enum CabinHandedness
{
    LeftHandDrive,
    RightHandDrive
}

public enum InteriorStyle
{
    Street,
    Sport,
    Classic,
    Race
}

public enum ChassisKind
{
    Unibody,
    LadderFrame,
    SpaceFrame
}

public enum SuspensionFeel
{
    Street,
    SportRally,
    Drift,
    OffRoad
}

/// <summary>One engineering field plus the provenance shown in the wizard. Verified is used only when a public page actually contained the value.</summary>
public sealed class SpecField
{
    public string Value { get; set; } = "";
    public SpecSource Source { get; set; } = SpecSource.UserEntered;
    public string Note { get; set; } = "";

    public SpecField Clone() => new() { Value = Value, Source = Source, Note = Note };
}

/// <summary>
/// Wizard answers stored on the project for later JBeam and export work.
/// Nothing here loads a premade vehicle.
/// </summary>
public sealed class VehicleSpecs
{
    public string CarModelName { get; set; } = "";
    /// <summary>Detected or user-picked body style: Sedan, Coupe, Hatchback, SUV, Pickup, Supercar, Van, Bus.</summary>
    public string BodyStyle { get; set; } = "";
    public string PaintHex { get; set; } = "";
    public double LengthMm { get; set; }
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double WheelbaseMm { get; set; }
    public double TrackWidthMm { get; set; }
    public string Drivetrain { get; set; } = "AWD";
    public string EngineLayout { get; set; } = "Inline-4";
    public string Transmission { get; set; } = "Manual";
    public double Horsepower { get; set; } = 200;
    public double CurbWeightKg { get; set; } = 1400;
    public string Chassis { get; set; } = "Unibody";
    public string SuspensionFeel { get; set; } = "Street";
    public string ChassisMaterial { get; set; } = "MildSteel";
    public InteriorBuildMode InteriorMode { get; set; } = InteriorBuildMode.AutoGenerate;
    public SeatingLayout Seating { get; set; } = SeatingLayout.FourFiveSeat;
    public CabinHandedness Handedness { get; set; } = CabinHandedness.LeftHandDrive;
    public InteriorStyle InteriorStyle { get; set; } = InteriorStyle.Street;
    public string InteriorColor { get; set; } = "#2A2D32";
    public bool DarkTintedGlass { get; set; }
    public bool SeparateDoors { get; set; } = true;
    public bool SeparateHood { get; set; } = true;
    public bool SeparateTrunk { get; set; } = true;
    public bool SeparateBumpers { get; set; } = true;
    public bool SeparateHeadlights { get; set; } = true;
    public bool SeparateTaillights { get; set; } = true;
    public bool SeparateWindows { get; set; } = true;
    public bool SeparateWheels { get; set; } = true;
    public bool FrontOnLeftOfSideView { get; set; } = true;
    public Dictionary<string, SpecField> Fields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ReferencePhoto> InteriorPhotos { get; set; } = new();

    public SpecField Field(string key)
    {
        if (!Fields.TryGetValue(key, out var field))
        {
            field = new SpecField();
            Fields[key] = field;
        }
        return field;
    }

    public void SetUser(string key, string value)
    {
        var field = Field(key);
        field.Value = value;
        field.Source = SpecSource.UserEntered;
        field.Note = "User-Entered";
    }

    public void SetEstimated(string key, string value, string note)
    {
        var field = Field(key);
        field.Value = value;
        field.Source = SpecSource.Estimated;
        field.Note = note;
    }
}

public sealed class ReferencePhoto
{
    public string Title { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string LocalPath { get; set; } = "";
    /// <summary>PNG or JPEG bytes so the viewer still works after the original file moves.</summary>
    public byte[] ImageBytes { get; set; } = Array.Empty<byte>();
}
