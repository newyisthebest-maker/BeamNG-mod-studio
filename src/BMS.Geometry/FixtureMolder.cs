// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>
/// Conforms a mount-normalized fixture onto a curved car body with a 6×6 bilinear surface grid.
/// Local +Z is outward from the mount face, and local Z is height off that face.
/// </summary>
public static class FixtureMolder
{
    public const int Grid = 6;

    public delegate bool SurfaceRay(Vector3 origin, Vector3 direction, out Vector3 point, out Vector3 normal);

    public static float StrengthFor(string? categoryTab, bool wheel)
    {
        if (wheel) return 0f;
        if (categoryTab is "Wheels") return 0f;
        if (categoryTab is "Mirrors" or "Spoilers" or "Exhausts") return 0.35f;
        return 1f;
    }

    public static Aabb Footprint(IReadOnlyList<EditableMesh> meshes)
    {
        var box = Aabb.Empty;
        foreach (var mesh in meshes)
        {
            mesh.RecalculateBounds();
            box = Aabb.Union(box, mesh.Bounds);
        }
        return box;
    }

    public static void Mold(
        EditableMesh mesh,
        EditableMesh source,
        Matrix4x4 mount,
        Vector3 hitPoint,
        Vector3 hitNormal,
        Aabb footprint,
        SurfaceRay raycast,
        float strength)
    {
        if (strength <= 0.001f || source.Vertices.Count == 0)
        {
            CopyInto(mesh, source);
            return;
        }

        var n = hitNormal.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(hitNormal);
        var tangent = Vector3.TransformNormal(Vector3.UnitX, mount);
        var bitangent = Vector3.TransformNormal(Vector3.UnitY, mount);
        if (tangent.LengthSquared() < 1e-8f) tangent = Vector3.UnitX;
        if (bitangent.LengthSquared() < 1e-8f) bitangent = Vector3.UnitY;
        tangent = Vector3.Normalize(tangent);
        bitangent = Vector3.Normalize(bitangent);

        var minU = footprint.IsEmpty ? -0.08f : footprint.Min.X;
        var maxU = footprint.IsEmpty ? 0.08f : footprint.Max.X;
        var minW = footprint.IsEmpty ? -0.08f : footprint.Min.Y;
        var maxW = footprint.IsEmpty ? 0.08f : footprint.Max.Y;
        if (maxU - minU < 0.01f) { minU -= 0.02f; maxU += 0.02f; }
        if (maxW - minW < 0.01f) { minW -= 0.02f; maxW += 0.02f; }

        var samples = new Vector3[Grid * Grid];
        var normals = new Vector3[Grid * Grid];
        for (var j = 0; j < Grid; j++)
        {
            var w = minW + (maxW - minW) * (j / (float)(Grid - 1));
            for (var i = 0; i < Grid; i++)
            {
                var u = minU + (maxU - minU) * (i / (float)(Grid - 1));
                var origin = hitPoint + tangent * u + bitangent * w + n * 0.25f;
                if (raycast(origin, -n, out var surface, out var surfaceNormal))
                {
                    samples[j * Grid + i] = surface;
                    normals[j * Grid + i] = surfaceNormal.LengthSquared() > 1e-8f ? Vector3.Normalize(surfaceNormal) : n;
                    if (Vector3.Dot(normals[j * Grid + i], n) < 0f)
                        normals[j * Grid + i] = -normals[j * Grid + i];
                }
                else
                {
                    samples[j * Grid + i] = hitPoint + tangent * u + bitangent * w;
                    normals[j * Grid + i] = n;
                }
            }
        }

        if (!Matrix4x4.Invert(mount, out var inverse))
            inverse = Matrix4x4.Identity;

        mesh.Vertices.Clear();
        mesh.Faces.Clear();
        foreach (var vertex in source.Vertices)
            mesh.Vertices.Add(vertex.Clone());
        foreach (var face in source.Faces)
            mesh.Faces.Add(face.Clone());

        for (var i = 0; i < mesh.Vertices.Count; i++)
        {
            var local = source.Vertices[i].Position;
            var rigid = Vector3.Transform(local, mount);
            Sample(samples, normals, minU, maxU, minW, maxW, local.X, local.Y, out var surface, out var surfaceNormal);
            var molded = surface + surfaceNormal * (MathF.Max(0f, local.Z) + 0.003f);
            var world = Vector3.Lerp(rigid, molded, Math.Clamp(strength, 0f, 1f));
            mesh.Vertices[i].Position = Vector3.Transform(world, inverse);
        }

        mesh.RecalculateNormals();
        mesh.RecalculateEdges();
        mesh.RecalculateBounds();
        mesh.MarkDirty();
    }

    private static void Sample(
        Vector3[] samples,
        Vector3[] normals,
        float minU,
        float maxU,
        float minW,
        float maxW,
        float u,
        float w,
        out Vector3 point,
        out Vector3 normal)
    {
        var su = Math.Clamp((u - minU) / Math.Max(1e-5f, maxU - minU), 0f, 1f) * (Grid - 1);
        var sw = Math.Clamp((w - minW) / Math.Max(1e-5f, maxW - minW), 0f, 1f) * (Grid - 1);
        var i0 = Math.Clamp((int)MathF.Floor(su), 0, Grid - 2);
        var j0 = Math.Clamp((int)MathF.Floor(sw), 0, Grid - 2);
        var fu = su - i0;
        var fw = sw - j0;
        var a = samples[j0 * Grid + i0];
        var b = samples[j0 * Grid + i0 + 1];
        var c = samples[(j0 + 1) * Grid + i0];
        var d = samples[(j0 + 1) * Grid + i0 + 1];
        point = Vector3.Lerp(Vector3.Lerp(a, b, fu), Vector3.Lerp(c, d, fu), fw);
        var na = normals[j0 * Grid + i0];
        var nb = normals[j0 * Grid + i0 + 1];
        var nc = normals[(j0 + 1) * Grid + i0];
        var nd = normals[(j0 + 1) * Grid + i0 + 1];
        normal = Vector3.Lerp(Vector3.Lerp(na, nb, fu), Vector3.Lerp(nc, nd, fu), fw);
        if (normal.LengthSquared() < 1e-8f) normal = Vector3.UnitZ;
        else normal = Vector3.Normalize(normal);
    }

    private static void CopyInto(EditableMesh mesh, EditableMesh source)
    {
        mesh.Vertices.Clear();
        mesh.Faces.Clear();
        foreach (var vertex in source.Vertices)
            mesh.Vertices.Add(vertex.Clone());
        foreach (var face in source.Faces)
            mesh.Faces.Add(face.Clone());
        mesh.RecalculateAll();
        mesh.MarkDirty();
    }
}
