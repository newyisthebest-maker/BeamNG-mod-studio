// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public enum CutKind
{
    Plane,
    Box,
    Cylinder,
    WheelArch,
    Window
}

/// <summary>
/// Carves editable openings out of a mesh. Cutters are mathematical volumes, not imported parts.
/// </summary>
public static class MeshCutter
{
    public static EditableMesh CutPlane(EditableMesh source, Vector3 normal, float offset, bool keepPositive)
    {
        normal = normal.LengthSquared() < 1e-8f ? Vector3.UnitX : Vector3.Normalize(normal);
        if (!keepPositive) normal = -normal;
        var mesh = new EditableMesh();
        foreach (var face in source.Faces)
        {
            var poly = face.Indices.Select(i => source.Vertices[i].Position).ToList();
            var clipped = ClipHalfSpace(poly, normal, offset);
            AddPolygon(mesh, clipped);
        }
        Weld(mesh);
        CapPlane(mesh, normal, offset);
        Weld(mesh);
        mesh.OrientOutward();
        mesh.RecalculateAll();
        if (mesh.Faces.Count == 0)
            throw new InvalidOperationException("The plane cut removed the whole mesh.");
        return mesh;
    }

    public static EditableMesh CutBox(EditableMesh source, Vector3 center, Vector3 size)
    {
        var half = Vector3.Max(size, new Vector3(0.01f)) * 0.5f;
        var planes = new (Vector3 N, float D)[]
        {
            (Vector3.UnitX, center.X + half.X),
            (-Vector3.UnitX, -(center.X - half.X)),
            (Vector3.UnitY, center.Y + half.Y),
            (-Vector3.UnitY, -(center.Y - half.Y)),
            (Vector3.UnitZ, center.Z + half.Z),
            (-Vector3.UnitZ, -(center.Z - half.Z))
        };
        return SubtractConvex(source, planes);
    }

    public static EditableMesh CutCylinder(EditableMesh source, Vector3 center, Vector3 axis, float radius, float length, int sides = 20)
    {
        axis = axis.LengthSquared() < 1e-8f ? Vector3.UnitX : Vector3.Normalize(axis);
        radius = MathF.Max(0.01f, radius);
        length = MathF.Max(0.02f, length);
        sides = Math.Clamp(sides, 8, 48);
        var helper = MathF.Abs(axis.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY;
        var side = Vector3.Normalize(Vector3.Cross(axis, helper));
        var up = Vector3.Normalize(Vector3.Cross(axis, side));
        var planes = new List<(Vector3 N, float D)>();
        for (var i = 0; i < sides; i++)
        {
            var angle = i * MathF.PI * 2f / sides;
            var outward = Vector3.Normalize(side * MathF.Cos(angle) + up * MathF.Sin(angle));
            var point = center + outward * radius;
            planes.Add((outward, Vector3.Dot(outward, point)));
        }
        var half = axis * (length * 0.5f);
        planes.Add((axis, Vector3.Dot(axis, center + half)));
        planes.Add((-axis, Vector3.Dot(-axis, center - half)));
        return SubtractConvex(source, planes);
    }

    public static EditableMesh CutWheelArch(EditableMesh source, float centerY, float centerZ, float radius, float width)
    {
        return CutCylinder(source, new Vector3(0f, centerY, centerZ), Vector3.UnitX, radius, MathF.Max(width, 0.4f), 24);
    }

    public static EditableMesh CutWindow(EditableMesh source, Vector3 center, float width, float height, float depth)
    {
        return CutBox(source, center, new Vector3(MathF.Max(depth, 0.2f), MathF.Max(width, 0.05f), MathF.Max(height, 0.05f)));
    }

    private static EditableMesh SubtractConvex(EditableMesh source, IReadOnlyList<(Vector3 N, float D)> outwardPlanes)
    {
        var mesh = new EditableMesh();
        foreach (var (a, b, c) in source.Triangulate())
        {
            var tri = new List<Vector3>
            {
                source.Vertices[a].Position,
                source.Vertices[b].Position,
                source.Vertices[c].Position
            };
            foreach (var piece in ExteriorPieces(tri, outwardPlanes))
                AddPolygon(mesh, piece);
        }
        Weld(mesh);
        mesh.RecalculateAll();
        if (mesh.Faces.Count == 0)
            throw new InvalidOperationException("The cut removed the whole mesh.");
        return mesh;
    }

    /// <summary>
    /// Splits a polygon into the parts that lie outside a convex cutter.
    /// A plane normal points out of the cutter, so the kept exterior of that plane is the positive side.
    /// </summary>
    private static List<List<Vector3>> ExteriorPieces(List<Vector3> polygon, IReadOnlyList<(Vector3 N, float D)> planes)
    {
        var output = new List<List<Vector3>>();
        var inside = polygon;
        foreach (var (n, d) in planes)
        {
            if (inside.Count < 3) break;
            var (front, back) = Split(inside, n, d);
            if (front.Count >= 3) output.Add(front);
            inside = back;
        }
        return output;
    }

    private static (List<Vector3> Front, List<Vector3> Back) Split(List<Vector3> poly, Vector3 n, float d)
    {
        var front = new List<Vector3>();
        var back = new List<Vector3>();
        for (var i = 0; i < poly.Count; i++)
        {
            var current = poly[i];
            var next = poly[(i + 1) % poly.Count];
            var dc = Vector3.Dot(n, current) - d;
            var dn = Vector3.Dot(n, next) - d;
            if (dc >= -1e-5f) front.Add(current);
            if (dc <= 1e-5f) back.Add(current);
            if ((dc > 1e-5f && dn < -1e-5f) || (dc < -1e-5f && dn > 1e-5f))
            {
                var t = dc / (dc - dn);
                var hit = Vector3.Lerp(current, next, t);
                front.Add(hit);
                back.Add(hit);
            }
        }
        return (front, back);
    }

    private static List<Vector3> ClipHalfSpace(List<Vector3> poly, Vector3 n, float d)
    {
        var output = new List<Vector3>();
        if (poly.Count == 0) return output;
        for (var i = 0; i < poly.Count; i++)
        {
            var current = poly[i];
            var next = poly[(i + 1) % poly.Count];
            var dc = Vector3.Dot(n, current) - d;
            var dn = Vector3.Dot(n, next) - d;
            if (dc >= -1e-5f) output.Add(current);
            if ((dc > 1e-5f && dn < -1e-5f) || (dc < -1e-5f && dn > 1e-5f))
            {
                var t = dc / (dc - dn);
                output.Add(Vector3.Lerp(current, next, t));
            }
        }
        return output;
    }

    private static void CapPlane(EditableMesh mesh, Vector3 normal, float offset)
    {
        var edges = new Dictionary<(int, int), int>();
        foreach (var face in mesh.Faces)
        {
            var idx = face.Indices;
            for (var i = 0; i < idx.Count; i++)
            {
                var a = idx[i];
                var b = idx[(i + 1) % idx.Count];
                var key = a < b ? (a, b) : (b, a);
                edges[key] = edges.TryGetValue(key, out var count) ? count + 1 : 1;
            }
        }

        var boundary = new List<(int A, int B)>();
        foreach (var face in mesh.Faces)
        {
            var idx = face.Indices;
            for (var i = 0; i < idx.Count; i++)
            {
                var a = idx[i];
                var b = idx[(i + 1) % idx.Count];
                var key = a < b ? (a, b) : (b, a);
                if (edges[key] != 1) continue;
                if (MathF.Abs(Vector3.Dot(normal, mesh.Vertices[a].Position) - offset) > 1e-3f) continue;
                if (MathF.Abs(Vector3.Dot(normal, mesh.Vertices[b].Position) - offset) > 1e-3f) continue;
                boundary.Add((a, b));
            }
        }

        foreach (var loop in Chain(boundary))
        {
            if (loop.Count >= 3)
                mesh.AddFace(loop);
        }
    }

    private static List<List<int>> Chain(List<(int A, int B)> edges)
    {
        var unused = new List<(int A, int B)>(edges);
        var loops = new List<List<int>>();
        while (unused.Count > 0)
        {
            var start = unused[0];
            unused.RemoveAt(0);
            var loop = new List<int> { start.A, start.B };
            var guard = 0;
            while (guard++ < 10000)
            {
                var tip = loop[^1];
                var found = unused.FindIndex(e => e.A == tip || e.B == tip);
                if (found < 0) break;
                var edge = unused[found];
                unused.RemoveAt(found);
                var next = edge.A == tip ? edge.B : edge.A;
                if (next == loop[0]) break;
                loop.Add(next);
            }
            if (loop.Count >= 3) loops.Add(loop);
        }
        return loops;
    }

    private static void AddPolygon(EditableMesh mesh, List<Vector3> poly)
    {
        if (poly.Count < 3) return;
        var ids = new int[poly.Count];
        for (var i = 0; i < poly.Count; i++)
            ids[i] = mesh.AddVertex(poly[i]);
        mesh.AddFace(ids);
    }

    private static void Weld(EditableMesh mesh, float epsilon = 1e-4f)
    {
        var map = new int[mesh.Vertices.Count];
        var unique = new List<MeshVertex>();
        for (var i = 0; i < mesh.Vertices.Count; i++)
        {
            var p = mesh.Vertices[i].Position;
            var found = -1;
            for (var j = 0; j < unique.Count; j++)
            {
                if (Vector3.DistanceSquared(unique[j].Position, p) <= epsilon * epsilon)
                {
                    found = j;
                    break;
                }
            }
            if (found < 0)
            {
                found = unique.Count;
                unique.Add(mesh.Vertices[i].Clone());
            }
            map[i] = found;
        }

        var faces = new List<MeshFace>();
        foreach (var face in mesh.Faces)
        {
            var idx = face.Indices.Select(i => map[i]).ToList();
            var clean = new List<int>();
            foreach (var i in idx)
            {
                if (clean.Count == 0 || clean[^1] != i)
                    clean.Add(i);
            }
            if (clean.Count > 1 && clean[0] == clean[^1])
                clean.RemoveAt(clean.Count - 1);
            if (clean.Distinct().Count() >= 3)
                faces.Add(new MeshFace { Indices = clean });
        }
        mesh.Vertices = unique;
        mesh.Faces = faces;
    }
}
