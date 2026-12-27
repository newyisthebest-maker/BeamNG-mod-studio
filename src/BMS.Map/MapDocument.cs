// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Geometry;

namespace BMS.Map;

public enum TerrainBrush
{
    Raise,
    Lower,
    Smooth,
    Flatten
}

public sealed class MapRoad
{
    public string Name { get; set; } = "Road";
    public float Width { get; set; } = 6f;
    public List<Vector3> Points { get; set; } = new();
}

public sealed class MapProp
{
    public string Name { get; set; } = "Prop";
    public string SourcePath { get; set; } = "";
    public Vector3 Position { get; set; }
    public float YawDegrees { get; set; }
    public EditableMesh Mesh { get; set; } = new();
}

/// <summary>Editable map document: heightfield, roads, props, and environment.</summary>
public sealed class MapDocument
{
    public string MapId { get; set; } = "bms_map";
    public string DisplayName { get; set; } = "BeamNG Mod Studio Map";
    public int GridSize { get; set; } = 128;
    public float SquareSize { get; set; } = 2f;
    public float HeightScale { get; set; } = 80f;
    public float[] Heights { get; set; } = Array.Empty<float>();
    public List<MapRoad> Roads { get; set; } = new();
    public List<MapProp> Props { get; set; } = new();
    public float SunAzimuth { get; set; } = 45f;
    public float SunElevation { get; set; } = 40f;
    public float FogDensity { get; set; } = 0.002f;
    public string SkyColor { get; set; } = "#87A0B8";
    public float WaterHeight { get; set; } = 2f;
    public bool ShowWater { get; set; } = true;

    public void EnsureGrid()
    {
        GridSize = ClampPowerOfTwo(GridSize);
        var count = GridSize * GridSize;
        if (Heights.Length == count) return;
        var next = new float[count];
        if (Heights.Length > 0)
        {
            var old = (int)Math.Sqrt(Heights.Length);
            for (var y = 0; y < GridSize; y++)
            for (var x = 0; x < GridSize; x++)
            {
                var sx = old <= 1 ? 0 : x * (old - 1) / Math.Max(1, GridSize - 1);
                var sy = old <= 1 ? 0 : y * (old - 1) / Math.Max(1, GridSize - 1);
                next[y * GridSize + x] = Heights[Math.Clamp(sy, 0, old - 1) * old + Math.Clamp(sx, 0, old - 1)];
            }
        }
        else
        {
            for (var i = 0; i < count; i++) next[i] = 4f;
        }
        Heights = next;
    }

    public float Sample(float worldX, float worldY)
    {
        EnsureGrid();
        var half = GridSize * SquareSize * 0.5f;
        var u = (worldX + half) / SquareSize;
        var v = (worldY + half) / SquareSize;
        var x0 = Math.Clamp((int)MathF.Floor(u), 0, GridSize - 1);
        var y0 = Math.Clamp((int)MathF.Floor(v), 0, GridSize - 1);
        var x1 = Math.Min(GridSize - 1, x0 + 1);
        var y1 = Math.Min(GridSize - 1, y0 + 1);
        var tx = Math.Clamp(u - x0, 0, 1);
        var ty = Math.Clamp(v - y0, 0, 1);
        var h00 = Heights[y0 * GridSize + x0];
        var h10 = Heights[y0 * GridSize + x1];
        var h01 = Heights[y1 * GridSize + x0];
        var h11 = Heights[y1 * GridSize + x1];
        return Lerp(Lerp(h00, h10, tx), Lerp(h01, h11, tx), ty);
    }

    public void Sculpt(float worldX, float worldY, TerrainBrush brush, float radius, float strength, float flattenHeight)
    {
        EnsureGrid();
        var half = GridSize * SquareSize * 0.5f;
        var cx = (worldX + half) / SquareSize;
        var cy = (worldY + half) / SquareSize;
        var r = Math.Max(1f, radius / Math.Max(0.1f, SquareSize));
        var minX = Math.Max(0, (int)MathF.Floor(cx - r));
        var maxX = Math.Min(GridSize - 1, (int)MathF.Ceiling(cx + r));
        var minY = Math.Max(0, (int)MathF.Floor(cy - r));
        var maxY = Math.Min(GridSize - 1, (int)MathF.Ceiling(cy + r));
        var copy = (float[])Heights.Clone();
        for (var y = minY; y <= maxY; y++)
        for (var x = minX; x <= maxX; x++)
        {
            var dx = x - cx;
            var dy = y - cy;
            var d = MathF.Sqrt(dx * dx + dy * dy);
            if (d > r) continue;
            var falloff = 1f - d / r;
            falloff *= falloff;
            var i = y * GridSize + x;
            var h = Heights[i];
            Heights[i] = brush switch
            {
                TerrainBrush.Raise => Math.Clamp(h + strength * falloff, 0, HeightScale),
                TerrainBrush.Lower => Math.Clamp(h - strength * falloff, 0, HeightScale),
                TerrainBrush.Flatten => h + (flattenHeight - h) * Math.Clamp(strength * falloff, 0, 1),
                _ => SmoothAt(copy, x, y, strength * falloff)
            };
        }
    }

    public EditableMesh BuildTerrainMesh()
    {
        EnsureGrid();
        var mesh = new EditableMesh();
        var half = GridSize * SquareSize * 0.5f;
        for (var y = 0; y < GridSize; y++)
        for (var x = 0; x < GridSize; x++)
        {
            var wx = -half + x * SquareSize;
            var wy = -half + y * SquareSize;
            mesh.AddVertex(new Vector3(wx, wy, Heights[y * GridSize + x]), new Vector2(x / (float)(GridSize - 1), y / (float)(GridSize - 1)));
        }
        for (var y = 0; y < GridSize - 1; y++)
        for (var x = 0; x < GridSize - 1; x++)
        {
            var i = y * GridSize + x;
            mesh.AddFace(i, i + 1, i + 1 + GridSize, i + GridSize);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    public EditableMesh BuildRoadMesh(MapRoad road)
    {
        var mesh = new EditableMesh();
        if (road.Points.Count < 2) return mesh;
        var half = Math.Max(0.5f, road.Width * 0.5f);
        for (var i = 0; i < road.Points.Count; i++)
        {
            var p = road.Points[i];
            var prev = road.Points[Math.Max(0, i - 1)];
            var next = road.Points[Math.Min(road.Points.Count - 1, i + 1)];
            var dir = next - prev;
            dir.Z = 0;
            if (dir.LengthSquared() < 1e-6f) dir = Vector3.UnitY;
            dir = Vector3.Normalize(dir);
            var side = Vector3.Normalize(new Vector3(-dir.Y, dir.X, 0)) * half;
            var z = Sample(p.X, p.Y) + 0.05f;
            mesh.AddVertex(new Vector3(p.X, p.Y, z) + side);
            mesh.AddVertex(new Vector3(p.X, p.Y, z) - side);
        }
        for (var i = 0; i < road.Points.Count - 1; i++)
        {
            var a = i * 2;
            mesh.AddFace(a, a + 1, a + 3, a + 2);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private float SmoothAt(float[] source, int x, int y, float amount)
    {
        float sum = 0;
        var n = 0;
        for (var oy = -1; oy <= 1; oy++)
        for (var ox = -1; ox <= 1; ox++)
        {
            var sx = Math.Clamp(x + ox, 0, GridSize - 1);
            var sy = Math.Clamp(y + oy, 0, GridSize - 1);
            sum += source[sy * GridSize + sx];
            n++;
        }
        var avg = sum / n;
        var i = y * GridSize + x;
        return source[i] + (avg - source[i]) * Math.Clamp(amount, 0, 1);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static int ClampPowerOfTwo(int value)
    {
        var size = 32;
        while (size < value && size < 1024) size *= 2;
        return size;
    }
}
