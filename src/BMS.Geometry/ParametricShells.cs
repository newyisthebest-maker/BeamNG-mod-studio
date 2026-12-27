// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public enum ShellStyle
{
    Coupe,
    Sedan,
    Truck,
    Hatchback,
    Suv,
    Supercar,
    Van
}

/// <summary>
/// Builds an editable body shell by lofting mathematical cross-sections.
/// Every vertex is generated at call time from the requested length. Nothing is loaded from a premade mesh.
/// The shell faces -Y (BeamNG forward), sits on Z = 0, and is centered on X.
/// </summary>
public static class ParametricShells
{
    public static EditableMesh Coupe(float lengthMeters) => Loft(lengthMeters, ShellStyle.Coupe);
    public static EditableMesh Sedan(float lengthMeters) => Loft(lengthMeters, ShellStyle.Sedan);
    public static EditableMesh Truck(float lengthMeters) => Loft(lengthMeters, ShellStyle.Truck);
    public static EditableMesh Hatchback(float lengthMeters) => Loft(lengthMeters, ShellStyle.Hatchback);
    public static EditableMesh Suv(float lengthMeters) => Loft(lengthMeters, ShellStyle.Suv);
    public static EditableMesh Supercar(float lengthMeters) => Loft(lengthMeters, ShellStyle.Supercar);
    public static EditableMesh Van(float lengthMeters) => Loft(lengthMeters, ShellStyle.Van);

    public static EditableMesh Loft(float lengthMeters, ShellStyle style)
    {
        var length = Math.Clamp(lengthMeters, 1.2f, 20f);
        var width = length * style switch
        {
            ShellStyle.Truck or ShellStyle.Suv or ShellStyle.Van => 0.42f,
            ShellStyle.Supercar => 0.44f,
            _ => 0.42f
        };
        var height = length * style switch
        {
            ShellStyle.Coupe => 0.30f,
            ShellStyle.Supercar => 0.26f,
            ShellStyle.Truck => 0.40f,
            ShellStyle.Suv => 0.42f,
            ShellStyle.Van => 0.48f,
            ShellStyle.Hatchback => 0.36f,
            _ => 0.34f
        };
        var halfW = width * 0.5f;

        var stations = BuildStations(style);
        var loops = new List<List<Vector3>>(stations.Count);
        foreach (var t in stations)
        {
            var y = -length * 0.5f + t * length;
            var hw = HalfWidth(t, halfW, style);
            var roof = Roof(t, style) * height;
            var belt = Belt(t, style, roof, height);
            var shoulder = (belt + roof) * 0.5f;
            loops.Add(BuildLoop(y, hw, height, roof, belt, shoulder));
        }

        var mesh = new EditableMesh();
        var rings = new List<int[]>();
        var count = loops[0].Count;
        for (var s = 0; s < loops.Count; s++)
        {
            var ids = new int[count];
            for (var i = 0; i < count; i++)
            {
                var u = i / (float)count;
                var v = s / (float)Math.Max(1, loops.Count - 1);
                ids[i] = mesh.AddVertex(loops[s][i], new Vector2(u, v));
            }
            rings.Add(ids);
        }

        for (var s = 0; s < rings.Count - 1; s++)
        {
            for (var i = 0; i < count; i++)
            {
                var j = (i + 1) % count;
                // Outward winding for a loop that is CCW when viewed from the front.
                mesh.AddFace(rings[s][i], rings[s + 1][i], rings[s + 1][j], rings[s][j]);
            }
        }

        // Front cap (-Y) keeps the loop order. Rear cap is reversed.
        var frontPoly = loops[0].Select(p => new Vector2(p.X, p.Z)).ToList();
        foreach (var (a, b, c) in Polygon2D.EarClip(frontPoly))
            mesh.AddFace(rings[0][a], rings[0][c], rings[0][b]);

        var rearPoly = loops[^1].Select(p => new Vector2(p.X, p.Z)).ToList();
        var last = rings[^1];
        foreach (var (a, b, c) in Polygon2D.EarClip(rearPoly))
            mesh.AddFace(last[a], last[b], last[c]);

        mesh.OrientOutward();
        ProfileExtruder.SitOnGround(mesh);
        mesh.RecalculateAll();
        return mesh;
    }

    private static List<float> BuildStations(ShellStyle style)
    {
        var keys = style switch
        {
            ShellStyle.Coupe => new[] { 0f, 0.08f, 0.18f, 0.30f, 0.42f, 0.52f, 0.64f, 0.76f, 0.88f, 1f },
            ShellStyle.Truck => new[] { 0f, 0.08f, 0.18f, 0.30f, 0.42f, 0.52f, 0.60f, 0.72f, 0.86f, 1f },
            ShellStyle.Van or ShellStyle.Suv => new[] { 0f, 0.08f, 0.18f, 0.30f, 0.46f, 0.62f, 0.78f, 0.90f, 1f },
            ShellStyle.Hatchback => new[] { 0f, 0.08f, 0.18f, 0.30f, 0.44f, 0.58f, 0.74f, 0.88f, 1f },
            ShellStyle.Supercar => new[] { 0f, 0.10f, 0.22f, 0.36f, 0.50f, 0.64f, 0.78f, 0.90f, 1f },
            _ => new[] { 0f, 0.07f, 0.16f, 0.28f, 0.40f, 0.52f, 0.64f, 0.74f, 0.86f, 1f }
        };
        var set = new SortedSet<float>(keys);
        for (var i = 0; i <= 12; i++)
            set.Add(i / 12f);
        return set.ToList();
    }

    private static float HalfWidth(float t, float halfWidth, ShellStyle style)
    {
        if (style is ShellStyle.Truck or ShellStyle.Van or ShellStyle.Suv)
        {
            var nose = Smooth(Math.Clamp(t / 0.08f, 0f, 1f));
            return halfWidth * (0.70f + 0.30f * nose);
        }

        var front = Smooth(Math.Clamp(t / 0.13f, 0f, 1f));
        var rear = Smooth(Math.Clamp((1f - t) / 0.10f, 0f, 1f));
        return halfWidth * (0.20f + 0.80f * front * rear);
    }

    private static float Roof(float t, ShellStyle style)
    {
        return style switch
        {
            ShellStyle.Coupe => Piecewise(t,
                (0.00f, 0.32f), (0.10f, 0.44f), (0.28f, 0.50f), (0.44f, 0.97f),
                (0.56f, 1.00f), (0.72f, 0.68f), (0.88f, 0.42f), (1.00f, 0.34f)),
            ShellStyle.Truck => Piecewise(t,
                (0.00f, 0.40f), (0.08f, 0.54f), (0.20f, 0.60f), (0.34f, 0.98f),
                (0.50f, 1.00f), (0.60f, 0.52f), (0.78f, 0.48f), (1.00f, 0.46f)),
            ShellStyle.Hatchback => Piecewise(t,
                (0.00f, 0.34f), (0.10f, 0.48f), (0.28f, 0.54f), (0.42f, 0.98f),
                (0.70f, 1.00f), (0.86f, 0.78f), (1.00f, 0.62f)),
            ShellStyle.Suv => Piecewise(t,
                (0.00f, 0.42f), (0.10f, 0.58f), (0.24f, 0.70f), (0.38f, 1.00f),
                (0.78f, 1.00f), (0.92f, 0.86f), (1.00f, 0.78f)),
            ShellStyle.Van => Piecewise(t,
                (0.00f, 0.55f), (0.10f, 0.78f), (0.22f, 0.96f), (0.34f, 1.00f),
                (0.88f, 1.00f), (1.00f, 0.92f)),
            ShellStyle.Supercar => Piecewise(t,
                (0.00f, 0.28f), (0.12f, 0.38f), (0.30f, 0.46f), (0.46f, 0.92f),
                (0.58f, 1.00f), (0.74f, 0.62f), (0.90f, 0.40f), (1.00f, 0.32f)),
            _ => Piecewise(t,
                (0.00f, 0.34f), (0.08f, 0.46f), (0.26f, 0.52f), (0.40f, 0.98f),
                (0.62f, 1.00f), (0.74f, 0.74f), (0.86f, 0.58f), (1.00f, 0.50f))
        };
    }

    private static float Belt(float t, ShellStyle style, float roof, float height)
    {
        var belt = style == ShellStyle.Truck
            ? height * (t < 0.58f ? 0.52f : 0.40f)
            : height * 0.50f;
        return MathF.Min(belt, roof * 0.92f);
    }

    /// <summary>
    /// Closed section loop, counter-clockwise when viewed from the front (-Y looking toward +Y).
    /// Starts at the +X rocker, climbs the right side to the roof, then descends the -X side.
    /// </summary>
    private static List<Vector3> BuildLoop(float y, float hw, float height, float roof, float belt, float shoulder)
    {
        var half = new (float X, float Z)[]
        {
            (hw * 0.18f, 0f),
            (hw * 0.72f, height * 0.07f),
            (hw * 0.98f, height * 0.16f),
            (hw * 1.00f, height * 0.34f),
            (hw * 0.97f, belt),
            (hw * 0.84f, shoulder),
            (hw * 0.52f, shoulder + (roof - shoulder) * 0.72f),
            (hw * 0.20f, roof * 0.985f),
            (0f, roof)
        };

        var loop = new List<Vector3>(half.Length * 2 - 1);
        foreach (var p in half)
            loop.Add(new Vector3(p.X, y, p.Z));
        for (var i = half.Length - 2; i >= 0; i--)
            loop.Add(new Vector3(-half[i].X, y, half[i].Z));
        return loop;
    }

    private static float Piecewise(float t, params (float T, float V)[] keys)
    {
        if (t <= keys[0].T) return keys[0].V;
        for (var i = 1; i < keys.Length; i++)
        {
            if (t <= keys[i].T)
            {
                var span = keys[i].T - keys[i - 1].T;
                var u = span <= 1e-6f ? 1f : (t - keys[i - 1].T) / span;
                return Lerp(keys[i - 1].V, keys[i].V, Smooth(u));
            }
        }
        return keys[^1].V;
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
