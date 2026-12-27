// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace BMS.Geometry;

public sealed class CarRigWheel
{
    public string Corner { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Radius { get; set; }
}

public sealed class CarRigParts
{
    public List<string> Body { get; set; } = new();
    public List<string> Glass { get; set; } = new();
    public List<string> Interior { get; set; } = new();
    public List<string> Light { get; set; } = new();
    public List<string> Wheel { get; set; } = new();
}

/// <summary>Wheel centers, dimensions, and part groups written by the artist-car converter.</summary>
public sealed class CarRigMeta
{
    public float Length { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float Wheelbase { get; set; }
    public float FrontTrack { get; set; }
    public float RearTrack { get; set; }
    public float WheelRadius { get; set; }
    public float WheelWidth { get; set; }
    public List<CarRigWheel> Wheels { get; set; } = new();
    public CarRigParts Parts { get; set; } = new();
    public string Blend { get; set; } = "";
    public string Glb { get; set; } = "";
    public string Dae { get; set; } = "";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static CarRigMeta Load(string path)
    {
        var json = File.ReadAllText(path);
        return Parse(json);
    }

    public static CarRigMeta Parse(string json)
    {
        var meta = JsonSerializer.Deserialize<CarRigMeta>(json, JsonOptions)
            ?? throw new InvalidOperationException("car_rig_meta.json is empty.");
        if (meta.Wheelbase < 1.2f && meta.Length > 2f)
            meta.Wheelbase = meta.Length * 0.58f;
        if (meta.WheelRadius < 0.15f)
            meta.WheelRadius = 0.33f;
        return meta;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
