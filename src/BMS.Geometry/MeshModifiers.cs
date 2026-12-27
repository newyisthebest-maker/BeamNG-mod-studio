// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>
/// Mesh editing operations. Region modifiers assume BeamNG axes: X width, Y length (-Y forward), Z up.
/// Callers that have a rotated object should transform into world space first.
/// </summary>
public static class MeshModifiers
{
    public static void MoveVertices(EditableMesh mesh, Vector3 delta, bool selectedOnly)
    {
        mesh.Translate(delta, selectedOnly);
    }

    public static void RotateVertices(EditableMesh mesh, Vector3 degrees, bool selectedOnly)
    {
        var pivot = Pivot(mesh, selectedOnly);
        var rx = degrees.X * MathF.PI / 180f;
        var ry = degrees.Y * MathF.PI / 180f;
        var rz = degrees.Z * MathF.PI / 180f;
        var rot = Matrix4x4.CreateRotationX(rx) * Matrix4x4.CreateRotationY(ry) * Matrix4x4.CreateRotationZ(rz);
        foreach (var v in mesh.Vertices)
        {
            if (selectedOnly && !v.Selected) continue;
            var local = v.Position - pivot;
            v.Position = pivot + Vector3.Transform(local, rot);
        }
        mesh.RecalculateAll();
    }

    public static void ScaleVertices(EditableMesh mesh, Vector3 factors, bool selectedOnly)
    {
        var pivot = Pivot(mesh, selectedOnly);
        foreach (var v in mesh.Vertices)
        {
            if (selectedOnly && !v.Selected) continue;
            var local = v.Position - pivot;
            v.Position = pivot + new Vector3(local.X * factors.X, local.Y * factors.Y, local.Z * factors.Z);
        }
        mesh.RecalculateAll();
    }

    public static void ScaleAxis(EditableMesh mesh, int axis, float factor, bool selectedOnly)
    {
        var factors = Vector3.One;
        if (axis == 0) factors.X = factor;
        else if (axis == 1) factors.Y = factor;
        else factors.Z = factor;
        ScaleVertices(mesh, factors, selectedOnly);
    }

    /// <summary>
    /// Extrudes selected faces along averaged vertex normals.
    /// If no face is selected, the upward-facing faces are extruded and the caller is told via the return count.
    /// </summary>
    public static int ExtrudeFaces(EditableMesh mesh, float distance)
    {
        mesh.RecalculateNormals();
        var selected = mesh.SelectedFaceIndices().ToList();
        if (selected.Count == 0)
        {
            mesh.SelectTopFaces();
            selected = mesh.SelectedFaceIndices().ToList();
        }
        if (selected.Count == 0 || MathF.Abs(distance) < 1e-6f)
            return 0;

        var selectedSet = new HashSet<int>(selected);
        var remap = new Dictionary<int, int>();
        var normalSum = new Dictionary<int, Vector3>();

        foreach (var fi in selected)
        {
            var face = mesh.Faces[fi];
            foreach (var vi in face.Indices)
            {
                if (!remap.ContainsKey(vi))
                {
                    var src = mesh.Vertices[vi];
                    remap[vi] = mesh.AddVertex(src.Position, src.Uv);
                    mesh.Vertices[remap[vi]].Selected = src.Selected;
                }
                normalSum.TryGetValue(vi, out var n);
                normalSum[vi] = n + face.Normal;
            }
        }

        foreach (var (oldIndex, newIndex) in remap)
        {
            var n = normalSum[oldIndex];
            if (n.LengthSquared() < 1e-10f) n = Vector3.UnitZ;
            else n = Vector3.Normalize(n);
            mesh.Vertices[newIndex].Position += n * distance;
        }

        // Side walls for boundary edges of the selection.
        var edgeUse = new Dictionary<(int, int), int>();
        foreach (var fi in selected)
        {
            var idx = mesh.Faces[fi].Indices;
            for (var i = 0; i < idx.Count; i++)
            {
                var a = idx[i];
                var b = idx[(i + 1) % idx.Count];
                var key = a < b ? (a, b) : (b, a);
                edgeUse.TryGetValue(key, out var count);
                edgeUse[key] = count + 1;
            }
        }

        foreach (var fi in selected)
        {
            var face = mesh.Faces[fi];
            var idx = face.Indices;
            for (var i = 0; i < idx.Count; i++)
            {
                var a = idx[i];
                var b = idx[(i + 1) % idx.Count];
                var key = a < b ? (a, b) : (b, a);
                if (edgeUse[key] != 1) continue;
                mesh.AddFace(a, b, remap[b], remap[a]);
            }
            for (var i = 0; i < idx.Count; i++)
                idx[i] = remap[idx[i]];
        }

        mesh.RecalculateAll();
        return selected.Count;
    }

    /// <summary>Lowers vertices in the upper portion of the mesh. Amount is meters.</summary>
    public static void LowerRoofline(EditableMesh mesh, float meters) => ShiftRoofline(mesh, -MathF.Abs(meters));

    /// <summary>Raises vertices in the upper portion of the mesh. Amount is meters.</summary>
    public static void RaiseRoofline(EditableMesh mesh, float meters) => ShiftRoofline(mesh, MathF.Abs(meters));

    private static void ShiftRoofline(EditableMesh mesh, float delta)
    {
        mesh.RecalculateBounds();
        if (mesh.Bounds.IsEmpty) return;
        var minZ = mesh.Bounds.Min.Z;
        var maxZ = mesh.Bounds.Max.Z;
        var height = MathF.Max(maxZ - minZ, 1e-4f);
        var start = minZ + height * 0.55f;
        foreach (var v in mesh.Vertices)
        {
            if (v.Position.Z <= start) continue;
            var t = Math.Clamp((v.Position.Z - start) / MathF.Max(maxZ - start, 1e-4f), 0f, 1f);
            var w = t * t * (3f - 2f * t);
            var z = v.Position.Z + delta * w;
            if (delta < 0f) z = MathF.Max(z, start);
            v.Position = new Vector3(v.Position.X, v.Position.Y, z);
        }
        mesh.RecalculateAll();
    }

    /// <summary>Pushes the rear region (+Y) outward along X. Amount is meters at the tail.</summary>
    public static void FlareRear(EditableMesh mesh, float meters)
    {
        mesh.RecalculateBounds();
        if (mesh.Bounds.IsEmpty) return;
        var minY = mesh.Bounds.Min.Y;
        var maxY = mesh.Bounds.Max.Y;
        var span = MathF.Max(maxY - minY, 1e-4f);
        var start = minY + span * 0.62f;
        var amount = MathF.Abs(meters);
        foreach (var v in mesh.Vertices)
        {
            if (v.Position.Y < start) continue;
            var t = Math.Clamp((v.Position.Y - start) / MathF.Max(maxY - start, 1e-4f), 0f, 1f);
            var sign = v.Position.X >= 0f ? 1f : -1f;
            if (MathF.Abs(v.Position.X) < 1e-4f) continue;
            v.Position = new Vector3(v.Position.X + sign * amount * t, v.Position.Y, v.Position.Z);
        }
        mesh.RecalculateAll();
    }

    /// <summary>Insets the front region (-Y) toward the centerline. Amount is meters at the nose.</summary>
    public static void TaperFront(EditableMesh mesh, float meters)
    {
        mesh.RecalculateBounds();
        if (mesh.Bounds.IsEmpty) return;
        var minY = mesh.Bounds.Min.Y;
        var maxY = mesh.Bounds.Max.Y;
        var span = MathF.Max(maxY - minY, 1e-4f);
        var end = minY + span * 0.30f;
        var amount = MathF.Abs(meters);
        foreach (var v in mesh.Vertices)
        {
            if (v.Position.Y > end) continue;
            var t = Math.Clamp(1f - (v.Position.Y - minY) / MathF.Max(end - minY, 1e-4f), 0f, 1f);
            var sign = v.Position.X >= 0f ? 1f : -1f;
            var x = MathF.Max(0f, MathF.Abs(v.Position.X) - amount * t);
            v.Position = new Vector3(sign * x, v.Position.Y, v.Position.Z);
        }
        mesh.RecalculateAll();
    }

    /// <summary>
    /// Makes the mesh symmetric across X = 0 by keeping the +X half (clipping faces that cross the plane)
    /// and mirroring it onto -X. Centerline vertices are shared. Safe to run on an already symmetric mesh.
    /// </summary>
    public static void MirrorX(EditableMesh mesh)
    {
        const float eps = 1e-4f;
        mesh.RecalculateBounds();
        if (mesh.Vertices.Count == 0) return;

        var hasPos = mesh.Vertices.Any(v => v.Position.X > eps);
        var hasNeg = mesh.Vertices.Any(v => v.Position.X < -eps);
        // If the mesh lives only on -X, mirror that side onto +X by flipping first.
        if (!hasPos && hasNeg)
        {
            foreach (var v in mesh.Vertices)
                v.Position = new Vector3(-v.Position.X, v.Position.Y, v.Position.Z);
            foreach (var f in mesh.Faces)
                f.Indices.Reverse();
        }

        var kept = new List<(List<Vector3> Points, List<Vector2> Uvs, bool Selected)>();
        foreach (var face in mesh.Faces)
        {
            var pts = face.Indices.Select(i => mesh.Vertices[i].Position).ToList();
            var uvs = face.Indices.Select(i => mesh.Vertices[i].Uv).ToList();
            var clipped = ClipToPositiveX(pts, uvs, eps);
            if (clipped.Points.Count >= 3)
                kept.Add((clipped.Points, clipped.Uvs, face.Selected));
        }

        var rebuilt = new EditableMesh();
        var weld = new Dictionary<(int, int, int), int>();

        int Weld(Vector3 p, Vector2 uv)
        {
            var key = (Quant(p.X), Quant(p.Y), Quant(p.Z));
            if (weld.TryGetValue(key, out var existing)) return existing;
            var id = rebuilt.AddVertex(p, uv);
            weld[key] = id;
            return id;
        }

        foreach (var face in kept)
        {
            var ids = new int[face.Points.Count];
            for (var i = 0; i < face.Points.Count; i++)
                ids[i] = Weld(face.Points[i], face.Uvs[i]);
            rebuilt.AddFace(ids);
            rebuilt.Faces[^1].Selected = face.Selected;
        }

        // Mirror +X geometry onto -X. Centerline vertices stay shared.
        var mirrorOf = new Dictionary<int, int>();
        var originalCount = rebuilt.Vertices.Count;
        for (var i = 0; i < originalCount; i++)
        {
            var v = rebuilt.Vertices[i];
            if (MathF.Abs(v.Position.X) <= eps)
            {
                v.Position = new Vector3(0f, v.Position.Y, v.Position.Z);
                mirrorOf[i] = i;
            }
            else
            {
                var mirrored = new Vector3(-v.Position.X, v.Position.Y, v.Position.Z);
                mirrorOf[i] = Weld(mirrored, v.Uv);
            }
        }

        var faceCount = rebuilt.Faces.Count;
        for (var f = 0; f < faceCount; f++)
        {
            var src = rebuilt.Faces[f];
            var mirrored = src.Indices.Select(i => mirrorOf[i]).Reverse().ToList();
            // Skip faces that lie entirely on the center plane; they would duplicate.
            if (mirrored.SequenceEqual(src.Indices)) continue;
            rebuilt.AddFace(mirrored);
        }

        mesh.Vertices = rebuilt.Vertices;
        mesh.Faces = rebuilt.Faces;
        mesh.OrientOutward();
        mesh.RecalculateAll();
    }

    /// <summary>
    /// When symmetry editing is on, applies the mirrored delta to the partner vertex across X = 0.
    /// Partners are matched by nearest YZ position among vertices that already sit on the opposite side.
    /// </summary>
    public static void MirrorVertexDeltas(EditableMesh mesh, IReadOnlyList<int> moved, IReadOnlyList<Vector3> before)
    {
        const float tol = 0.02f;
        for (var m = 0; m < moved.Count; m++)
        {
            var index = moved[m];
            var old = before[m];
            if (MathF.Abs(old.X) < 1e-4f) continue;
            var partner = -1;
            var best = tol;
            for (var i = 0; i < mesh.Vertices.Count; i++)
            {
                if (i == index) continue;
                var p = mesh.Vertices[i].Position;
                // Partner should still be near the old mirrored position; the moved vertex already changed.
                var target = new Vector3(-old.X, old.Y, old.Z);
                var d = Vector3.Distance(p, target);
                // The partner was not in the moved set, so its position is unchanged.
                if (moved.Contains(i)) continue;
                if (d < best)
                {
                    best = d;
                    partner = i;
                }
            }
            if (partner < 0) continue;
            var delta = mesh.Vertices[index].Position - old;
            mesh.Vertices[partner].Position += new Vector3(-delta.X, delta.Y, delta.Z);
        }
        mesh.RecalculateAll();
    }

    private static (List<Vector3> Points, List<Vector2> Uvs) ClipToPositiveX(List<Vector3> pts, List<Vector2> uvs, float eps)
    {
        var outP = new List<Vector3>();
        var outU = new List<Vector2>();
        if (pts.Count == 0) return (outP, outU);

        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            var ua = uvs[i];
            var ub = uvs[(i + 1) % uvs.Count];
            var aIn = a.X >= -eps;
            var bIn = b.X >= -eps;
            if (aIn && bIn)
            {
                AddUnique(outP, outU, b, ub);
            }
            else if (aIn && !bIn)
            {
                var hit = IntersectX(a, b, ua, ub, 0f);
                AddUnique(outP, outU, hit.P, hit.Uv);
            }
            else if (!aIn && bIn)
            {
                var hit = IntersectX(a, b, ua, ub, 0f);
                AddUnique(outP, outU, hit.P, hit.Uv);
                AddUnique(outP, outU, b, ub);
            }
        }

        // Drop a duplicated closing vertex.
        if (outP.Count > 1 && Vector3.Distance(outP[0], outP[^1]) < 1e-5f)
        {
            outP.RemoveAt(outP.Count - 1);
            outU.RemoveAt(outU.Count - 1);
        }
        return (outP, outU);
    }

    private static void AddUnique(List<Vector3> pts, List<Vector2> uvs, Vector3 p, Vector2 uv)
    {
        if (pts.Count > 0 && Vector3.Distance(pts[^1], p) < 1e-6f) return;
        pts.Add(p);
        uvs.Add(uv);
    }

    private static (Vector3 P, Vector2 Uv) IntersectX(Vector3 a, Vector3 b, Vector2 ua, Vector2 ub, float plane)
    {
        var denom = b.X - a.X;
        var t = MathF.Abs(denom) < 1e-8f ? 0f : (plane - a.X) / denom;
        t = Math.Clamp(t, 0f, 1f);
        return (Vector3.Lerp(a, b, t), Vector2.Lerp(ua, ub, t));
    }

    private static int Quant(float v) => (int)MathF.Round(v * 10000f);

    private static Vector3 Pivot(EditableMesh mesh, bool selectedOnly)
    {
        var pts = mesh.Vertices.Where(v => !selectedOnly || v.Selected).Select(v => v.Position).ToList();
        if (pts.Count == 0) pts = mesh.Vertices.Select(v => v.Position).ToList();
        if (pts.Count == 0) return Vector3.Zero;
        var box = Aabb.FromPoints(pts);
        return box.Center;
    }
}
