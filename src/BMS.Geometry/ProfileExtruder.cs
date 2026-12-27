// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public enum ExtrudeAxis
{
    X,
    Y,
    Z
}

/// <summary>Options for turning a closed 2D profile into an editable solid.</summary>
public sealed class ProfileExtrudeOptions
{
    /// <summary>Extrusion distance in meters.</summary>
    public float Depth { get; set; } = 0.4f;

    /// <summary>Optional bevel inset in meters. Zero disables the bevel.</summary>
    public float Bevel { get; set; }

    /// <summary>Axis the depth runs along. The profile plane is the other two axes.</summary>
    public ExtrudeAxis Axis { get; set; } = ExtrudeAxis.Z;

    /// <summary>When true, both ends are capped and triangulated.</summary>
    public bool Cap { get; set; } = true;

    /// <summary>Shift the result so the lowest point sits on Z = 0.</summary>
    public bool SitOnGround { get; set; } = true;
}

/// <summary>
/// Draw-to-3D: converts a user-drawn closed polygon into an editable extruded mesh.
/// Profile X is the canvas horizontal axis. Profile Y is the canvas vertical axis (up).
/// </summary>
public static class ProfileExtruder
{
    public static EditableMesh Extrude(IReadOnlyList<Vector2> profile, ProfileExtrudeOptions options)
    {
        var poly = Polygon2D.Clean(profile);
        if (poly.Count < 3)
            throw new InvalidOperationException("Draw at least three points and close the loop before extruding.");

        Polygon2D.EnsureCounterClockwise(poly);
        var depth = MathF.Max(options.Depth, 0.001f);
        var bevel = Math.Clamp(options.Bevel, 0f, depth * 0.45f);

        // Rings along the extrusion. Bevel adds an inset ring at each end.
        var rings2 = new List<List<Vector2>>();
        var along = new List<float>();
        if (bevel > 1e-4f)
        {
            var inset = Polygon2D.Inset(poly, bevel);
            rings2.Add(inset);
            along.Add(0f);
            rings2.Add(poly);
            along.Add(bevel);
            rings2.Add(poly);
            along.Add(depth - bevel);
            rings2.Add(inset);
            along.Add(depth);
        }
        else
        {
            rings2.Add(poly);
            along.Add(0f);
            rings2.Add(poly);
            along.Add(depth);
        }

        var mesh = new EditableMesh();
        var rings = new List<int[]>();
        for (var r = 0; r < rings2.Count; r++)
        {
            var ids = new int[poly.Count];
            for (var i = 0; i < poly.Count; i++)
            {
                var p = Map(rings2[r][i], along[r], options.Axis);
                var u = poly.Count <= 1 ? 0f : i / (float)poly.Count;
                var v = depth <= 0f ? 0f : along[r] / depth;
                ids[i] = mesh.AddVertex(p, new Vector2(u, v));
            }
            rings.Add(ids);
        }

        for (var r = 0; r < rings.Count - 1; r++)
        {
            var a = rings[r];
            var b = rings[r + 1];
            for (var i = 0; i < poly.Count; i++)
            {
                var j = (i + 1) % poly.Count;
                // Winding chosen so the side faces outward for a CCW profile.
                mesh.AddFace(a[i], b[i], b[j], a[j]);
            }
        }

        if (options.Cap)
        {
            AddCap(mesh, rings[0], rings2[0], flip: true);
            AddCap(mesh, rings[^1], rings2[^1], flip: false);
        }

        mesh.OrientOutward();
        if (options.SitOnGround)
            SitOnGround(mesh);
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddCap(EditableMesh mesh, int[] ring, List<Vector2> poly, bool flip)
    {
        var tris = Polygon2D.EarClip(poly);
        foreach (var (a, b, c) in tris)
        {
            if (flip) mesh.AddFace(ring[a], ring[c], ring[b]);
            else mesh.AddFace(ring[a], ring[b], ring[c]);
        }
    }

    /// <summary>
    /// Maps a profile point onto the plane perpendicular to the extrusion axis.
    /// Z extrusion: profile (x, y) becomes world (x, y). Y extrusion: profile Y becomes world Z.
    /// X extrusion: profile X becomes world Y and profile Y becomes world Z.
    /// </summary>
    public static Vector3 Map(Vector2 profile, float along, ExtrudeAxis axis) => axis switch
    {
        ExtrudeAxis.X => new Vector3(along, profile.X, profile.Y),
        ExtrudeAxis.Y => new Vector3(profile.X, along, profile.Y),
        _ => new Vector3(profile.X, profile.Y, along)
    };

    public static void SitOnGround(EditableMesh mesh)
    {
        if (mesh.Vertices.Count == 0) return;
        var minZ = mesh.Vertices.Min(v => v.Position.Z);
        if (MathF.Abs(minZ) < 1e-6f) return;
        foreach (var v in mesh.Vertices)
            v.Position = new Vector3(v.Position.X, v.Position.Y, v.Position.Z - minZ);
    }
}
