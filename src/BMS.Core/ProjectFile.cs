// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>Reads and writes .bmsproj documents. The format is indented JSON with string enums.</summary>
public static class ProjectFile
{
    public const string Extension = ".bmsproj";
    public const int CurrentVersion = 1;

    public static readonly JsonSerializerOptions Options = CreateOptions();

    public static string Serialize(BmsProject project) => JsonSerializer.Serialize(project, Options);

    public static BmsProject Deserialize(string json)
    {
        var project = JsonSerializer.Deserialize<BmsProject>(json, Options)
            ?? throw new InvalidDataException("The project file is empty.");
        if (project.FormatVersion <= 0 || project.FormatVersion > CurrentVersion)
            throw new InvalidDataException($"Unsupported project version {project.FormatVersion}.");
        foreach (var obj in project.Objects)
        {
            obj.Mesh ??= new Geometry.EditableMesh();
            obj.Transform ??= new Geometry.ObjectTransform();
            obj.Properties ??= Components.ComponentPropertyFactory.Create(obj.Category);
            obj.Gloss = Math.Clamp(obj.Gloss, 0f, 1f);
            obj.Metallic = Math.Clamp(obj.Metallic, 0f, 1f);
            obj.Mesh.RecalculateAll();
        }
        project.Profiles ??= new List<ProfileCurve>();
        foreach (var profile in project.Profiles)
            profile.Points ??= new List<System.Numerics.Vector2>();
        if (project.GridSnapMeters <= 0f) project.GridSnapMeters = 0.05f;
        if (project.GuideScale <= 0f) project.GuideScale = 1f;
        project.Specs ??= new VehicleSpecs();
        project.Specs.Fields ??= new Dictionary<string, SpecField>(StringComparer.OrdinalIgnoreCase);
        project.Specs.InteriorPhotos ??= new List<ReferencePhoto>();
        foreach (var photo in project.Specs.InteriorPhotos)
            photo.ImageBytes ??= Array.Empty<byte>();
        project.Realism ??= new BMS.JBeam.ExportRealism();
        project.Realism.PanelMaterials ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        project.Mechanical ??= new BMS.JBeam.MechanicalSetup();
        project.Mechanical.GearRatios ??= new List<double> { 3.45, 2.06, 1.45, 1.12, 0.91, 0.74 };
        project.Map ??= new BMS.Map.MapDocument();
        project.Map.Roads ??= new List<BMS.Map.MapRoad>();
        project.Map.Props ??= new List<BMS.Map.MapProp>();
        project.Map.Heights ??= Array.Empty<float>();
        foreach (var road in project.Map.Roads)
            road.Points ??= new List<System.Numerics.Vector3>();
        foreach (var prop in project.Map.Props)
            prop.Mesh ??= new Geometry.EditableMesh();
        if (project.JBeam != null)
        {
            project.JBeam.Nodes ??= new List<BMS.JBeam.JBeamNode>();
            project.JBeam.Beams ??= new List<BMS.JBeam.JBeamBeam>();
            project.JBeam.Triangles ??= new List<BMS.JBeam.JBeamTriangle>();
            project.JBeam.Flexbodies ??= new List<BMS.JBeam.JBeamFlexbody>();
            project.JBeam.Diagnostics ??= new List<BMS.JBeam.JBeamDiagnostic>();
            project.JBeam.Wheels ??= new List<BMS.JBeam.WheelCorner>();
            project.JBeam.Mechanical ??= new BMS.JBeam.MechanicalSetup();
            project.JBeam.Realism ??= new BMS.JBeam.ExportRealism();
        }
        return project;
    }

    public static void Save(BmsProject project, string path)
    {
        project.FormatVersion = CurrentVersion;
        project.ModifiedUtc = DateTime.UtcNow;
        var json = Serialize(project);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Copy(temp, path, overwrite: true);
        File.Delete(temp);
    }

    public static BmsProject Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Project file not found.", path);
        return Deserialize(File.ReadAllText(path));
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new Vector2Converter());
        options.Converters.Add(new Vector3Converter());
        return options;
    }

    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                reader.Read();
                var x = reader.GetSingle();
                reader.Read();
                var y = reader.GetSingle();
                reader.Read();
                var z = reader.GetSingle();
                reader.Read();
                return new Vector3(x, y, z);
            }

            float x2 = 0, y2 = 0, z2 = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var name = reader.GetString();
                reader.Read();
                var value = reader.TokenType == JsonTokenType.Number ? reader.GetSingle() : 0f;
                if (name is "x" or "X") x2 = value;
                else if (name is "y" or "Y") y2 = value;
                else if (name is "z" or "Z") z2 = value;
            }
            return new Vector3(x2, y2, z2);
        }

        public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("x", value.X);
            writer.WriteNumber("y", value.Y);
            writer.WriteNumber("z", value.Z);
            writer.WriteEndObject();
        }
    }

    private sealed class Vector2Converter : JsonConverter<Vector2>
    {
        public override Vector2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                reader.Read();
                var x = reader.GetSingle();
                reader.Read();
                var y = reader.GetSingle();
                reader.Read();
                return new Vector2(x, y);
            }

            float x2 = 0, y2 = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var name = reader.GetString();
                reader.Read();
                var value = reader.TokenType == JsonTokenType.Number ? reader.GetSingle() : 0f;
                if (name is "x" or "X") x2 = value;
                else if (name is "y" or "Y") y2 = value;
            }
            return new Vector2(x2, y2);
        }

        public override void Write(Utf8JsonWriter writer, Vector2 value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("x", value.X);
            writer.WriteNumber("y", value.Y);
            writer.WriteEndObject();
        }
    }
}
