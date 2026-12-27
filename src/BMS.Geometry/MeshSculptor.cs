// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public enum SculptBrush
{
    Grab,
    Inflate,
    Smooth,
    Flatten
}

/// <summary>
/// Local clay-style brushes. Each dab moves vertices with a smooth radial falloff.
/// Nothing here loads a premade mesh.
/// </summary>
public static class MeshSculptor
{
    public static bool Apply(
        EditableMesh mesh,
        Matrix4x4 world,
        Vector3 worldCenter,
        Vector3 worldGrabDelta,
        Vector3 surfaceNormal,
        float radius,
        float strength,
        SculptBrush brush,
        bool pushIn,
        bool symmetryX)
    {
        if (mesh.Vertices.Count == 0 || radius <= 0.001f || strength <= 0f)
            return false;
        if (!Matrix4x4.Invert(world, out var inverse))
            return false;

        radius = Math.Clamp(radius, 0.02f, 4f);
        strength = Math.Clamp(strength, 0.01f, 1f);
        var normal = surfaceNormal.LengthSquared() > 1e-8f ? Vector3.Normalize(surfaceNormal) : Vector3.UnitZ;
        var centers = new List<Vector3> { worldCenter };
        var deltas = new List<Vector3> { worldGrabDelta };
        var normals = new List<Vector3> { normal };
        if (symmetryX && MathF.Abs(worldCenter.X) > 0.004f)
        {
            centers.Add(new Vector3(-worldCenter.X, worldCenter.Y, worldCenter.Z));
            deltas.Add(new Vector3(-worldGrabDelta.X, worldGrabDelta.Y, worldGrabDelta.Z));
            normals.Add(new Vector3(-normal.X, normal.Y, normal.Z));
        }

        var worldPos = new Vector3[mesh.Vertices.Count];
        var worldNrm = new Vector3[mesh.Vertices.Count];
        for (var i = 0; i < mesh.Vertices.Count; i++)
        {
            worldPos[i] = Vector3.Transform(mesh.Vertices[i].Position, world);
            var n = Vector3.TransformNormal(mesh.Vertices[i].Normal, world);
            worldNrm[i] = n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : Vector3.UnitZ;
        }

        var neighbors = brush == SculptBrush.Smooth ? BuildNeighbors(mesh) : null;
        var moved = false;
        var next = (Vector3[])worldPos.Clone();

        for (var c = 0; c < centers.Count; c++)
        {
            var plane = brush == SculptBrush.Flatten
                ? FitPlane(worldPos, centers[c], radius, normals[c])
                : default;

            for (var i = 0; i < worldPos.Length; i++)
            {
                var falloff = Falloff(Vector3.Distance(worldPos[i], centers[c]), radius);
                if (falloff <= 0.001f) continue;
                var weight = falloff * strength;
                var p = next[i];
                switch (brush)
                {
                    case SculptBrush.Grab:
                        p += deltas[c] * weight;
                        break;
                    case SculptBrush.Inflate:
                        var dir = worldNrm[i];
                        if (pushIn) dir = -dir;
                        p += dir * (radius * 0.045f * weight);
                        break;
                    case SculptBrush.Smooth:
                        p = Vector3.Lerp(p, NeighborAverage(worldPos, neighbors!, i), weight * 0.65f);
                        break;
                    case SculptBrush.Flatten:
                        var signed = Vector3.Dot(p - plane.Point, plane.Normal);
                        p -= plane.Normal * signed * weight;
                        break;
                }

                if (symmetryX && MathF.Abs(worldPos[i].X) < 0.003f)
                    p.X = 0f;
                if ((p - next[i]).LengthSquared() > 1e-12f)
                    moved = true;
                next[i] = p;
            }
        }

        if (!moved) return false;
        for (var i = 0; i < mesh.Vertices.Count; i++)
            mesh.Vertices[i].Position = Vector3.Transform(next[i], inverse);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return true;
    }

    public static float Falloff(float distance, float radius)
    {
        if (radius <= 1e-6f || distance >= radius) return 0f;
        var t = Math.Clamp(distance / radius, 0f, 1f);
        var smooth = 1f - t;
        smooth = smooth * smooth * (3f - 2f * smooth);
        var gaussian = MathF.Exp(-t * t * 2.4f);
        return Math.Clamp(0.55f * smooth + 0.45f * gaussian, 0f, 1f);
    }

    private static List<int>[] BuildNeighbors(EditableMesh mesh)
    {
        var lists = new List<int>[mesh.Vertices.Count];
        for (var i = 0; i < lists.Length; i++)
            lists[i] = new List<int>();
        foreach (var face in mesh.Faces)
        {
            var idx = face.Indices;
            for (var i = 0; i < idx.Count; i++)
            {
                var a = idx[i];
                var b = idx[(i + 1) % idx.Count];
                if ((uint)a >= (uint)lists.Length || (uint)b >= (uint)lists.Length || a == b) continue;
                if (!lists[a].Contains(b)) lists[a].Add(b);
                if (!lists[b].Contains(a)) lists[b].Add(a);
            }
        }
        return lists;
    }

    private static Vector3 NeighborAverage(Vector3[] positions, List<int>[] neighbors, int index)
    {
        var list = neighbors[index];
        if (list.Count == 0) return positions[index];
        var sum = Vector3.Zero;
        foreach (var n in list)
            sum += positions[n];
        return sum / list.Count;
    }

    private static (Vector3 Point, Vector3 Normal) FitPlane(Vector3[] positions, Vector3 center, float radius, Vector3 fallbackNormal)
    {
        var sum = Vector3.Zero;
        var count = 0;
        for (var i = 0; i < positions.Length; i++)
        {
            if (Vector3.Distance(positions[i], center) > radius) continue;
            sum += positions[i];
            count++;
        }
        if (count == 0)
            return (center, fallbackNormal);

        var point = sum / count;
        var normal = fallbackNormal.LengthSquared() > 1e-8f ? Vector3.Normalize(fallbackNormal) : Vector3.UnitZ;
        return (point, normal);
    }
}
