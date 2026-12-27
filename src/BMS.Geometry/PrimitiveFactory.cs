// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>
/// Starter shapes only. These are generic primitives, not vehicle parts.
/// Box and plane sizes are width (X), length (Y), height (Z). Solids sit on Z = 0 and are centered on X and Y.
/// </summary>
public static class PrimitiveFactory
{
    public static EditableMesh Box(float width, float length, float height)
    {
        width = MathF.Max(width, 0.001f);
        length = MathF.Max(length, 0.001f);
        height = MathF.Max(height, 0.001f);
        var hx = width * 0.5f;
        var hy = length * 0.5f;
        var mesh = new EditableMesh();
        mesh.AddVertex(new Vector3(-hx, -hy, 0f), new Vector2(0, 0));
        mesh.AddVertex(new Vector3(hx, -hy, 0f), new Vector2(1, 0));
        mesh.AddVertex(new Vector3(hx, hy, 0f), new Vector2(1, 1));
        mesh.AddVertex(new Vector3(-hx, hy, 0f), new Vector2(0, 1));
        mesh.AddVertex(new Vector3(-hx, -hy, height), new Vector2(0, 0));
        mesh.AddVertex(new Vector3(hx, -hy, height), new Vector2(1, 0));
        mesh.AddVertex(new Vector3(hx, hy, height), new Vector2(1, 1));
        mesh.AddVertex(new Vector3(-hx, hy, height), new Vector2(0, 1));

        mesh.AddFace(4, 5, 6, 7); // top +Z
        mesh.AddFace(0, 3, 2, 1); // bottom -Z
        mesh.AddFace(0, 1, 5, 4); // front -Y
        mesh.AddFace(2, 3, 7, 6); // rear +Y
        mesh.AddFace(1, 2, 6, 5); // +X
        mesh.AddFace(3, 0, 4, 7); // -X
        mesh.RecalculateAll();
        return mesh;
    }

    public static EditableMesh Plane(float width, float length)
    {
        width = MathF.Max(width, 0.001f);
        length = MathF.Max(length, 0.001f);
        var hx = width * 0.5f;
        var hy = length * 0.5f;
        var mesh = new EditableMesh();
        mesh.AddVertex(new Vector3(-hx, -hy, 0f), new Vector2(0, 0));
        mesh.AddVertex(new Vector3(hx, -hy, 0f), new Vector2(1, 0));
        mesh.AddVertex(new Vector3(hx, hy, 0f), new Vector2(1, 1));
        mesh.AddVertex(new Vector3(-hx, hy, 0f), new Vector2(0, 1));
        mesh.AddFace(0, 1, 2, 3);
        mesh.RecalculateAll();
        return mesh;
    }

    public static EditableMesh Cylinder(float radius, float height, int segments = 24)
    {
        radius = MathF.Max(radius, 0.001f);
        height = MathF.Max(height, 0.001f);
        segments = Math.Clamp(segments, 3, 128);
        var mesh = new EditableMesh();
        var bottomCenter = mesh.AddVertex(new Vector3(0, 0, 0), new Vector2(0.5f, 0.5f));
        var topCenter = mesh.AddVertex(new Vector3(0, 0, height), new Vector2(0.5f, 0.5f));
        var bottom = new int[segments];
        var top = new int[segments];
        for (var i = 0; i < segments; i++)
        {
            var ang = MathF.Tau * i / segments;
            var x = MathF.Cos(ang) * radius;
            var y = MathF.Sin(ang) * radius;
            var u = 0.5f + 0.5f * MathF.Cos(ang);
            var v = 0.5f + 0.5f * MathF.Sin(ang);
            bottom[i] = mesh.AddVertex(new Vector3(x, y, 0f), new Vector2(u, v));
            top[i] = mesh.AddVertex(new Vector3(x, y, height), new Vector2(u, v));
        }

        for (var i = 0; i < segments; i++)
        {
            var j = (i + 1) % segments;
            mesh.AddFace(bottom[i], bottom[j], top[j], top[i]);
            mesh.AddFace(bottomCenter, bottom[j], bottom[i]); // -Z
            mesh.AddFace(topCenter, top[i], top[j]); // +Z
        }
        mesh.RecalculateAll();
        return mesh;
    }
}
