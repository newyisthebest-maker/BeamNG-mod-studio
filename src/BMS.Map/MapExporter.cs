// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO.Compression;
using System.Numerics;
using System.Text;
using BMS.Geometry;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BMS.Map;

/// <summary>Writes a BeamNG level zip from the sculpted heightfield, roads, and props.</summary>
public static class MapExporter
{
    public static string ExportZip(MapDocument map, string zipPath)
    {
        map.EnsureGrid();
        var id = Sanitize(map.MapId);
        var directory = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        if (File.Exists(zipPath)) File.Delete(zipPath);

        var png = WriteHeightmapPng(map);
        var ter = WriteTer(map);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var root = "levels/" + id + "/";
        WriteText(zip, root + "info.json", InfoJson(map, id));
        WriteBytes(zip, root + "heightmap.png", png);
        WriteBytes(zip, root + "theTerrain.ter", ter);
        WriteText(zip, root + "theTerrain.terrain.json", TerrainJson(map, id));
        WriteText(zip, root + "main.level.json", LevelJson(map, id));
        WriteText(zip, root + "main.materials.json", MaterialsJson());
        WriteText(zip, root + "art/shapes/terrain_preview.dae", DaeExporter.Export(new[] { ToDae("terrain", map.BuildTerrainMesh()) }, id));
        var roadIndex = 0;
        foreach (var road in map.Roads)
        {
            var mesh = map.BuildRoadMesh(road);
            if (mesh.Faces.Count == 0) continue;
            WriteText(zip, root + "art/shapes/road_" + roadIndex + ".dae", DaeExporter.Export(new[] { ToDae("road_" + roadIndex, mesh) }, road.Name));
            roadIndex++;
        }
        var propIndex = 0;
        foreach (var prop in map.Props)
        {
            if (prop.Mesh.Faces.Count == 0) continue;
            WriteText(zip, root + "art/shapes/prop_" + propIndex + ".dae", DaeExporter.Export(new[] { ToDae("prop_" + propIndex, prop.Mesh) }, prop.Name));
            propIndex++;
        }
        return zipPath;
    }

    public static byte[] WriteHeightmapPng(MapDocument map)
    {
        map.EnsureGrid();
        using var image = new Image<L16>(map.GridSize, map.GridSize);
        var max = Math.Max(1f, map.HeightScale);
        for (var y = 0; y < map.GridSize; y++)
        for (var x = 0; x < map.GridSize; x++)
        {
            var h = Math.Clamp(map.Heights[y * map.GridSize + x] / max, 0f, 1f);
            image[x, map.GridSize - 1 - y] = new L16((ushort)Math.Clamp((int)MathF.Round(h * 65535f), 0, 65535));
        }
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    public static byte[] WriteTer(MapDocument map)
    {
        map.EnsureGrid();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)9);
        writer.Write(map.GridSize);
        var max = Math.Max(1f, map.HeightScale);
        for (var i = 0; i < map.Heights.Length; i++)
        {
            var h = Math.Clamp(map.Heights[i] / max, 0f, 1f);
            writer.Write((ushort)Math.Clamp((int)MathF.Round(h * 65535f), 0, 65535));
        }
        for (var i = 0; i < map.Heights.Length; i++)
            writer.Write((byte)0);
        writer.Write(1);
        WriteCString(writer, "bms_grass");
        writer.Flush();
        return stream.ToArray();
    }

    private static DaeExportMesh ToDae(string name, EditableMesh mesh)
    {
        mesh.RecalculateAll();
        return new DaeExportMesh
        {
            Name = name,
            Material = name,
            Positions = mesh.Vertices.Select(v => v.Position).ToList(),
            Normals = mesh.Vertices.Select(v => v.Normal).ToList(),
            Uvs = mesh.Vertices.Select(v => v.Uv).ToList(),
            Triangles = mesh.Triangulate().ToList()
        };
    }

    private static string InfoJson(MapDocument map, string id) =>
        "{\n  \"title\": \"" + Escape(map.DisplayName) + "\",\n  \"description\": \"Map created in BeamNG Mod Studio.\",\n  \"level\": \"" + id + "\"\n}\n";

    private static string TerrainJson(MapDocument map, string id) =>
        "{\n  \"name\": \"theTerrain\",\n  \"datafile\": \"/levels/" + id + "/theTerrain.ter\",\n  \"heightmapImage\": \"/levels/" + id + "/heightmap.png\",\n  \"size\": " + map.GridSize + ",\n  \"materials\": [\"bms_grass\"]\n}\n";

    private static string LevelJson(MapDocument map, string id)
    {
        var half = map.GridSize * map.SquareSize * 0.5f;
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"name\": \"root\",");
        sb.AppendLine("  \"class\": \"SimGroup\",");
        sb.AppendLine("  \"objects\": [");
        sb.AppendLine("    { \"name\": \"theLevelInfo\", \"class\": \"LevelInfo\", \"visibleDistance\": 2500, \"fogDensity\": " + F(map.FogDensity) + ", \"fogColor\": [0.70, 0.76, 0.82, 1], \"canvasClearColor\": \"" + map.SkyColor + "\" },");
        sb.AppendLine("    { \"name\": \"theSun\", \"class\": \"ScatterSky\", \"azimuth\": " + F(map.SunAzimuth) + ", \"elevation\": " + F(map.SunElevation) + ", \"sunScale\": 1 },");
        sb.AppendLine("    { \"name\": \"theTerrain\", \"class\": \"TerrainBlock\", \"terrainFile\": \"/levels/" + id + "/theTerrain.ter\", \"squareSize\": " + F(map.SquareSize) + ", \"maxHeight\": " + F(map.HeightScale) + ", \"position\": [" + F(-half) + ", " + F(-half) + ", 0] },");
        if (map.ShowWater)
            sb.AppendLine("    { \"name\": \"theWater\", \"class\": \"WaterPlane\", \"position\": [0, 0, " + F(map.WaterHeight) + "] },");
        var roadIndex = 0;
        foreach (var road in map.Roads)
        {
            if (road.Points.Count < 2) continue;
            sb.AppendLine("    { \"name\": \"road_" + roadIndex + "\", \"class\": \"TSStatic\", \"shapeName\": \"/levels/" + id + "/art/shapes/road_" + roadIndex + ".dae\", \"position\": [0, 0, 0] },");
            roadIndex++;
        }
        var propIndex = 0;
        foreach (var prop in map.Props)
        {
            sb.AppendLine("    { \"name\": \"" + Escape(prop.Name) + "\", \"class\": \"TSStatic\", \"shapeName\": \"/levels/" + id + "/art/shapes/prop_" + propIndex + ".dae\", \"position\": [" + F(prop.Position.X) + ", " + F(prop.Position.Y) + ", " + F(prop.Position.Z) + "], \"rotation\": [0, 0, 1, " + F(prop.YawDegrees) + "] },");
            propIndex++;
        }
        sb.AppendLine("    { \"name\": \"spawn\", \"class\": \"SpawnSphere\", \"position\": [0, 0, " + F(map.Sample(0, 0) + 1) + "] }");
        sb.AppendLine("  ]");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string MaterialsJson() =>
        "{\n  \"bms_grass\": {\n    \"name\": \"bms_grass\",\n    \"mapTo\": \"bms_grass\",\n    \"class\": \"Material\",\n    \"Stages\": [{ \"baseColorFactor\": [0.28, 0.42, 0.22, 1] }, {}, {}, {}],\n    \"groundmodelName\": \"dirt\",\n    \"version\": 1.5\n  }\n}\n";

    private static void WriteCString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        writer.Write(bytes);
        writer.Write((byte)0);
    }

    private static void WriteText(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(text);
    }

    private static void WriteBytes(ZipArchive zip, string name, byte[] data)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }

    public static string Sanitize(string id)
    {
        var cleaned = new string((id ?? "bms_map").ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
        return cleaned.Length == 0 ? "bms_map" : cleaned;
    }

    private static string F(float value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    private static string Escape(string value) => (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
}
