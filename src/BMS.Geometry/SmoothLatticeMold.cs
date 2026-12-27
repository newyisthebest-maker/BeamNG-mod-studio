// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>Smooth 3x3x3 cage controls. Values are multipliers except hood and overhang.</summary>
public sealed class LatticeControls
{
    public float Length { get; set; } = 1f;
    public float Width { get; set; } = 1f;
    public float Roof { get; set; } = 1f;
    public float Hood { get; set; }
    public float Stance { get; set; }
    public float Overhang { get; set; }
    public float Flare { get; set; }
}

/// <summary>
/// Free-form lattice deformation. Every vertex is a smooth blend of the cage,
/// so panel gaps and quad flow stay intact.
/// </summary>
public static class SmoothLatticeMold
{
    public static void Apply(EditableMesh mesh, Aabb bounds, LatticeControls controls)
    {
        if (mesh.Vertices.Count == 0 || bounds.IsEmpty) return;
        var cage = BuildCage(bounds, controls);
        foreach (var vertex in mesh.Vertices)
            vertex.Position = Evaluate(cage, bounds, vertex.Position);
        mesh.RecalculateAll();
    }

    public static void ApplyCage(EditableMesh mesh, Aabb bounds, Vector3[,,] cage)
    {
        if (mesh.Vertices.Count == 0 || bounds.IsEmpty) return;
        foreach (var vertex in mesh.Vertices)
            vertex.Position = Evaluate(cage, bounds, vertex.Position);
        mesh.RecalculateAll();
    }

    public static Vector3[] Flatten(Vector3[,,] cage)
    {
        var points = new Vector3[27];
        var i = 0;
        for (var w = 0; w < 3; w++)
        for (var v = 0; v < 3; v++)
        for (var u = 0; u < 3; u++)
            points[i++] = cage[u, v, w];
        return points;
    }

    public static Vector3[,,] FromFlat(IReadOnlyList<Vector3> points)
    {
        var cage = new Vector3[3, 3, 3];
        var i = 0;
        for (var w = 0; w < 3; w++)
        for (var v = 0; v < 3; v++)
        for (var u = 0; u < 3; u++)
            cage[u, v, w] = points[i++];
        return cage;
    }

    public static Vector3 Evaluate(Vector3[,,] cage, Aabb bounds, Vector3 point)
    {
        var u = Axis(point.X, bounds.Min.X, bounds.Max.X);
        var v = Axis(point.Y, bounds.Min.Y, bounds.Max.Y);
        var w = Axis(point.Z, bounds.Min.Z, bounds.Max.Z);
        return Sample(cage, u, v, w);
    }

    public static Vector3[,,] BuildCage(Aabb bounds, LatticeControls controls)
    {
        var cage = new Vector3[3, 3, 3];
        for (var w = 0; w < 3; w++)
        for (var v = 0; v < 3; v++)
        for (var u = 0; u < 3; u++)
        {
            var x = Lerp(bounds.Min.X, bounds.Max.X, u / 2f);
            var y = Lerp(bounds.Min.Y, bounds.Max.Y, v / 2f);
            var z = Lerp(bounds.Min.Z, bounds.Max.Z, w / 2f);
            var cx = bounds.Center.X;
            var cy = bounds.Center.Y;
            x = cx + (x - cx) * controls.Width;
            y = cy + (y - cy) * controls.Length;
            // Front overhang grows toward -Y, rear overhang toward +Y.
            if (v == 0) y -= controls.Overhang;
            if (v == 2) y += controls.Overhang;
            if (w == 2) z = bounds.Min.Z + (z - bounds.Min.Z) * controls.Roof;
            if (w == 0) z += controls.Stance;
            if (v == 0 && w >= 1) z -= controls.Hood * (w == 2 ? 1f : 0.45f);
            if (u != 1 && w == 0) x += MathF.Sign(x - cx) * controls.Flare;
            cage[u, v, w] = new Vector3(x, y, z);
        }
        return cage;
    }

    private static Vector3 Sample(Vector3[,,] cage, float u, float v, float w)
    {
        var p = Vector3.Zero;
        for (var k = 0; k < 3; k++)
        for (var j = 0; j < 3; j++)
        for (var i = 0; i < 3; i++)
            p += cage[i, j, k] * Bernstein(i, u) * Bernstein(j, v) * Bernstein(k, w);
        return p;
    }

    private static float Bernstein(int i, float t)
    {
        var s = 1f - t;
        return i switch
        {
            0 => s * s,
            1 => 2f * s * t,
            _ => t * t
        };
    }

    private static float Axis(float value, float min, float max)
    {
        var span = MathF.Max(1e-4f, max - min);
        return Math.Clamp((value - min) / span, 0f, 1f);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
