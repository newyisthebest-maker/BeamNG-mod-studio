// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public enum ProfilePlane
{
    /// <summary>Sketch horizontal is X, vertical is Z. Station is Y. Used for body cross-sections.</summary>
    CrossSection,
    /// <summary>Sketch horizontal is Y, vertical is Z. Station is X.</summary>
    Side,
    /// <summary>Sketch horizontal is X, vertical is Y. Station is Z.</summary>
    Top
}

/// <summary>A user-drawn 2D profile stored on the project. Nothing here is a premade vehicle curve.</summary>
public sealed class ProfileCurve
{
    public string Name { get; set; } = "Profile";
    public ProfilePlane Plane { get; set; } = ProfilePlane.CrossSection;
    public float Station { get; set; }
    public bool Closed { get; set; } = true;
    public List<Vector2> Points { get; set; } = new();

    public ProfileCurve Clone() => new()
    {
        Name = Name,
        Plane = Plane,
        Station = Station,
        Closed = Closed,
        Points = Points.ToList()
    };

    public List<Vector3> ToWorld()
    {
        var world = new List<Vector3>(Points.Count);
        foreach (var p in Points)
        {
            world.Add(Plane switch
            {
                ProfilePlane.Side => new Vector3(Station, p.X, p.Y),
                ProfilePlane.Top => new Vector3(p.X, p.Y, Station),
                _ => new Vector3(p.X, Station, p.Y)
            });
        }
        return world;
    }
}

/// <summary>Arc-length resampling so lofted profiles share a vertex count.</summary>
public static class CurveSampler
{
    public static List<Vector2> Resample(IReadOnlyList<Vector2> points, int count, bool closed)
    {
        if (points.Count == 0 || count < 2) return points.ToList();
        var src = points.ToList();
        if (closed && src.Count > 1 && Vector2.Distance(src[0], src[^1]) > 1e-5f)
            src.Add(src[0]);
        var lengths = new float[src.Count];
        for (var i = 1; i < src.Count; i++)
            lengths[i] = lengths[i - 1] + Vector2.Distance(src[i - 1], src[i]);
        var total = lengths[^1];
        if (total < 1e-6f) return Enumerable.Repeat(src[0], count).ToList();

        var result = new List<Vector2>(count);
        var steps = closed ? count : count - 1;
        for (var i = 0; i < count; i++)
        {
            var target = closed ? total * i / count : total * i / Math.Max(1, steps);
            result.Add(Sample(src, lengths, target));
        }
        return result;
    }

    public static List<Vector3> Resample(IReadOnlyList<Vector3> points, int count, bool closed)
    {
        var flat = points.Select(p => new Vector2(p.X + p.Y, p.Z)).ToList();
        // Resample in 3D by chord length directly.
        if (points.Count == 0 || count < 2) return points.ToList();
        var src = points.ToList();
        if (closed && src.Count > 1 && Vector3.Distance(src[0], src[^1]) > 1e-5f)
            src.Add(src[0]);
        var lengths = new float[src.Count];
        for (var i = 1; i < src.Count; i++)
            lengths[i] = lengths[i - 1] + Vector3.Distance(src[i - 1], src[i]);
        var total = lengths[^1];
        if (total < 1e-6f) return Enumerable.Repeat(src[0], count).ToList();
        var result = new List<Vector3>(count);
        for (var i = 0; i < count; i++)
        {
            var target = closed ? total * i / count : total * i / Math.Max(1, count - 1);
            result.Add(Sample(src, lengths, target));
        }
        _ = flat;
        return result;
    }

    private static Vector2 Sample(List<Vector2> src, float[] lengths, float target)
    {
        for (var i = 1; i < src.Count; i++)
        {
            if (lengths[i] + 1e-6f < target) continue;
            var span = lengths[i] - lengths[i - 1];
            var t = span < 1e-8f ? 0f : (target - lengths[i - 1]) / span;
            return Vector2.Lerp(src[i - 1], src[i], Math.Clamp(t, 0f, 1f));
        }
        return src[^1];
    }

    private static Vector3 Sample(List<Vector3> src, float[] lengths, float target)
    {
        for (var i = 1; i < src.Count; i++)
        {
            if (lengths[i] + 1e-6f < target) continue;
            var span = lengths[i] - lengths[i - 1];
            var t = span < 1e-8f ? 0f : (target - lengths[i - 1]) / span;
            return Vector3.Lerp(src[i - 1], src[i], Math.Clamp(t, 0f, 1f));
        }
        return src[^1];
    }
}
