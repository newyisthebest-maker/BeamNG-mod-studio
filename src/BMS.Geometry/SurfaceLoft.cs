// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>
/// Builds an editable quad mesh by lofting user profiles or sweeping a section along a path.
/// Profiles come from the sketch pad. No vehicle surface is loaded from disk.
/// </summary>
public static class SurfaceLoft
{
    public static EditableMesh Loft(IReadOnlyList<ProfileCurve> profiles, int samples = 24, bool cap = true)
    {
        if (profiles.Count < 2)
            throw new InvalidOperationException("Loft needs at least two saved profiles.");
        samples = Math.Clamp(samples, 6, 96);
        var ordered = profiles.OrderBy(p => p.Station).ToList();
        var closed = ordered.All(p => p.Closed);
        var rings = new List<List<Vector3>>();
        foreach (var profile in ordered)
        {
            if (profile.Points.Count < 2)
                throw new InvalidOperationException($"Profile '{profile.Name}' needs at least two points.");
            var sampled = CurveSampler.Resample(profile.Points, samples, profile.Closed);
            var world = new ProfileCurve
            {
                Plane = profile.Plane,
                Station = profile.Station,
                Points = sampled
            }.ToWorld();
            rings.Add(world);
        }

        var mesh = new EditableMesh();
        var indices = new int[rings.Count][];
        for (var r = 0; r < rings.Count; r++)
        {
            indices[r] = new int[samples];
            for (var i = 0; i < samples; i++)
                indices[r][i] = mesh.AddVertex(rings[r][i]);
        }

        var columns = closed ? samples : samples - 1;
        for (var r = 0; r < rings.Count - 1; r++)
        {
            for (var i = 0; i < columns; i++)
            {
                var j = (i + 1) % samples;
                mesh.AddFace(indices[r][i], indices[r][j], indices[r + 1][j], indices[r + 1][i]);
            }
        }

        if (cap && closed)
        {
            mesh.AddFace(indices[0].Reverse());
            mesh.AddFace(indices[^1]);
        }

        mesh.OrientOutward();
        mesh.RecalculateAll();
        return mesh;
    }

    /// <summary>Sweeps a closed section along an open path. Used for dashboards, rails, and tubes.</summary>
    public static EditableMesh Sweep(ProfileCurve section, ProfileCurve path, int samples = 16)
    {
        if (section.Points.Count < 3 || !section.Closed)
            throw new InvalidOperationException("Sweep needs a closed section profile.");
        if (path.Points.Count < 2)
            throw new InvalidOperationException("Sweep needs a path with at least two points.");
        samples = Math.Clamp(samples, 6, 64);
        var ring2 = CurveSampler.Resample(section.Points, samples, true);
        var path3 = CurveSampler.Resample(path.ToWorld(), Math.Max(2, path.Points.Count * 2), false);
        if (path3.Count < 2)
            throw new InvalidOperationException("Sweep path is too short.");

        var mesh = new EditableMesh();
        var rings = new int[path3.Count][];
        Vector3 prevSide = Vector3.UnitX;
        for (var s = 0; s < path3.Count; s++)
        {
            var tangent = s == 0
                ? Vector3.Normalize(path3[1] - path3[0])
                : s == path3.Count - 1
                    ? Vector3.Normalize(path3[s] - path3[s - 1])
                    : Vector3.Normalize(path3[s + 1] - path3[s - 1]);
            if (tangent.LengthSquared() < 1e-8f) tangent = Vector3.UnitY;
            var up = MathF.Abs(Vector3.Dot(tangent, Vector3.UnitZ)) > 0.9f ? Vector3.UnitY : Vector3.UnitZ;
            var side = Vector3.Normalize(Vector3.Cross(up, tangent));
            if (side.LengthSquared() < 1e-8f) side = prevSide;
            up = Vector3.Normalize(Vector3.Cross(tangent, side));
            prevSide = side;
            rings[s] = new int[samples];
            for (var i = 0; i < samples; i++)
            {
                var p = path3[s] + side * ring2[i].X + up * ring2[i].Y;
                rings[s][i] = mesh.AddVertex(p);
            }
        }

        for (var s = 0; s < path3.Count - 1; s++)
        {
            for (var i = 0; i < samples; i++)
            {
                var j = (i + 1) % samples;
                mesh.AddFace(rings[s][i], rings[s][j], rings[s + 1][j], rings[s + 1][i]);
            }
        }
        mesh.AddFace(rings[0].Reverse());
        mesh.AddFace(rings[^1]);
        mesh.OrientOutward();
        mesh.RecalculateAll();
        return mesh;
    }
}
