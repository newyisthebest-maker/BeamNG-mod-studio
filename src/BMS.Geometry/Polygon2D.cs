// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>2D polygon helpers used by Draw-to-3D: winding, inset, and ear clipping.</summary>
public static class Polygon2D
{
    public static float SignedArea(IReadOnlyList<Vector2> poly)
    {
        double a = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var c = poly[i];
            var n = poly[(i + 1) % poly.Count];
            a += (double)c.X * n.Y - (double)n.X * c.Y;
        }
        return (float)(a * 0.5);
    }

    public static void EnsureCounterClockwise(List<Vector2> poly)
    {
        if (SignedArea(poly) < 0f)
            poly.Reverse();
    }

    public static List<Vector2> Clean(IReadOnlyList<Vector2> points, float epsilon = 1e-5f)
    {
        var clean = new List<Vector2>();
        foreach (var p in points)
        {
            if (clean.Count == 0 || Vector2.Distance(clean[^1], p) > epsilon)
                clean.Add(p);
        }
        if (clean.Count > 1 && Vector2.Distance(clean[0], clean[^1]) <= epsilon)
            clean.RemoveAt(clean.Count - 1);
        return clean;
    }

    /// <summary>Insets a counter-clockwise polygon by moving vertices inward. Amount is meters.</summary>
    public static List<Vector2> Inset(IReadOnlyList<Vector2> poly, float amount)
    {
        var result = new List<Vector2>(poly.Count);
        if (poly.Count < 3 || amount <= 0f)
        {
            result.AddRange(poly);
            return result;
        }

        for (var i = 0; i < poly.Count; i++)
        {
            var prev = poly[(i - 1 + poly.Count) % poly.Count];
            var curr = poly[i];
            var next = poly[(i + 1) % poly.Count];
            var e0 = SafeNormalize(curr - prev);
            var e1 = SafeNormalize(next - curr);
            // Left normal is inward for a CCW polygon.
            var n0 = new Vector2(-e0.Y, e0.X);
            var n1 = new Vector2(-e1.Y, e1.X);
            var n = SafeNormalize(n0 + n1);
            var denom = MathF.Max(0.25f, Vector2.Dot(n, n0));
            result.Add(curr + n * (amount / denom));
        }
        return result;
    }

    /// <summary>Ear-clip a simple polygon. Returns index triples into <paramref name="poly"/>.</summary>
    public static List<(int A, int B, int C)> EarClip(IReadOnlyList<Vector2> poly)
    {
        var tris = new List<(int, int, int)>();
        if (poly.Count < 3) return tris;

        var idx = new List<int>(poly.Count);
        for (var i = 0; i < poly.Count; i++) idx.Add(i);

        var guard = poly.Count * poly.Count + 8;
        while (idx.Count > 3 && guard-- > 0)
        {
            var clipped = false;
            for (var i = 0; i < idx.Count; i++)
            {
                var i0 = idx[(i - 1 + idx.Count) % idx.Count];
                var i1 = idx[i];
                var i2 = idx[(i + 1) % idx.Count];
                var a = poly[i0];
                var b = poly[i1];
                var c = poly[i2];
                if (Cross(b - a, c - b) <= 1e-8f) continue;

                var contains = false;
                for (var j = 0; j < idx.Count; j++)
                {
                    var ij = idx[j];
                    if (ij == i0 || ij == i1 || ij == i2) continue;
                    if (PointInTriangle(poly[ij], a, b, c))
                    {
                        contains = true;
                        break;
                    }
                }
                if (contains) continue;

                tris.Add((i0, i1, i2));
                idx.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped) break;
        }

        if (idx.Count == 3)
            tris.Add((idx[0], idx[1], idx[2]));
        else if (idx.Count > 3)
        {
            // Fallback fan so a stubborn polygon still produces a cap.
            for (var i = 1; i < idx.Count - 1; i++)
                tris.Add((idx[0], idx[i], idx[i + 1]));
        }
        return tris;
    }

    public static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    public static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        var c1 = Cross(b - a, p - a);
        var c2 = Cross(c - b, p - b);
        var c3 = Cross(a - c, p - c);
        var hasNeg = c1 < -1e-7f || c2 < -1e-7f || c3 < -1e-7f;
        var hasPos = c1 > 1e-7f || c2 > 1e-7f || c3 > 1e-7f;
        return !(hasNeg && hasPos);
    }

    private static Vector2 SafeNormalize(Vector2 v)
    {
        var len = v.Length();
        return len < 1e-8f ? Vector2.UnitX : v / len;
    }
}
