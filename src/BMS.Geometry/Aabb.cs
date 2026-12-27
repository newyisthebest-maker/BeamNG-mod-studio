// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>Axis-aligned bounding box in meters.</summary>
public readonly struct Aabb
{
    public Aabb(Vector3 min, Vector3 max)
    {
        Min = min;
        Max = max;
    }

    public Vector3 Min { get; }
    public Vector3 Max { get; }
    public Vector3 Size => Max - Min;
    public Vector3 Center => (Min + Max) * 0.5f;
    public float Diagonal => Size.Length();
    public bool IsEmpty => Max.X < Min.X;

    public static Aabb Empty => new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));

    public static Aabb FromPoints(IEnumerable<Vector3> points)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        var any = false;
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
            any = true;
        }
        return any ? new Aabb(min, max) : Empty;
    }

    public static Aabb Union(Aabb a, Aabb b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        return new Aabb(Vector3.Min(a.Min, b.Min), Vector3.Max(a.Max, b.Max));
    }

    /// <summary>Transforms the eight corners and returns the enclosing box.</summary>
    public Aabb Transformed(Matrix4x4 matrix)
    {
        if (IsEmpty) return this;
        Span<Vector3> corners = stackalloc Vector3[8];
        corners[0] = new Vector3(Min.X, Min.Y, Min.Z);
        corners[1] = new Vector3(Max.X, Min.Y, Min.Z);
        corners[2] = new Vector3(Min.X, Max.Y, Min.Z);
        corners[3] = new Vector3(Max.X, Max.Y, Min.Z);
        corners[4] = new Vector3(Min.X, Min.Y, Max.Z);
        corners[5] = new Vector3(Max.X, Min.Y, Max.Z);
        corners[6] = new Vector3(Min.X, Max.Y, Max.Z);
        corners[7] = new Vector3(Max.X, Max.Y, Max.Z);
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (var i = 0; i < 8; i++)
        {
            var p = Vector3.Transform(corners[i], matrix);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return new Aabb(min, max);
    }

    public bool Contains(Vector3 p, float pad = 0f) =>
        p.X >= Min.X - pad && p.X <= Max.X + pad &&
        p.Y >= Min.Y - pad && p.Y <= Max.Y + pad &&
        p.Z >= Min.Z - pad && p.Z <= Max.Z + pad;
}
