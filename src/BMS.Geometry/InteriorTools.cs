// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>Interior modeling helpers. Guides are generated lines, never premade cabin parts.</summary>
public static class InteriorTools
{
    public static EditableMesh OffsetInward(EditableMesh source, float thickness)
    {
        thickness = Math.Clamp(thickness, 0.005f, 0.25f);
        var copy = source.Clone();
        copy.RecalculateNormals();
        foreach (var vertex in copy.Vertices)
            vertex.Position -= vertex.Normal * thickness;
        foreach (var face in copy.Faces)
            face.Indices.Reverse();
        copy.RecalculateAll();
        return copy;
    }

    public static List<int> PokingVertices(EditableMesh interior, Matrix4x4 interiorWorld, EditableMesh body, Matrix4x4 bodyWorld)
    {
        var poking = new List<int>();
        var bodyWorldMesh = Transformed(body, bodyWorld);
        bodyWorldMesh.RecalculateBounds();
        for (var i = 0; i < interior.Vertices.Count; i++)
        {
            var world = Vector3.Transform(interior.Vertices[i].Position, interiorWorld);
            if (!Contains(bodyWorldMesh, world))
                poking.Add(i);
        }
        return poking;
    }

    public static bool Contains(EditableMesh mesh, Vector3 point)
    {
        mesh.RecalculateBounds();
        if (mesh.Bounds.IsEmpty) return false;
        var pad = 0.002f;
        if (point.X < mesh.Bounds.Min.X - pad || point.X > mesh.Bounds.Max.X + pad ||
            point.Y < mesh.Bounds.Min.Y - pad || point.Y > mesh.Bounds.Max.Y + pad ||
            point.Z < mesh.Bounds.Min.Z - pad || point.Z > mesh.Bounds.Max.Z + pad)
            return false;

        var hits = 0;
        var dir = Vector3.UnitX;
        foreach (var (a, b, c) in mesh.Triangulate())
        {
            if (RayTriangle(point, dir, mesh.Vertices[a].Position, mesh.Vertices[b].Position, mesh.Vertices[c].Position))
                hits++;
        }
        return (hits % 2) == 1;
    }

    public static List<(Vector3 A, Vector3 B)> ErgonomicGuides(Vector3 seat, float scale)
    {
        scale = Math.Clamp(scale, 0.5f, 1.6f);
        var lines = new List<(Vector3 A, Vector3 B)>();
        var hip = seat;
        var chest = seat + new Vector3(0f, 0.02f, 0.42f * scale);
        var head = seat + new Vector3(0f, 0.04f, 0.72f * scale);
        var knee = seat + new Vector3(0f, -0.38f * scale, 0.08f * scale);
        var foot = seat + new Vector3(0f, -0.62f * scale, -0.28f * scale);
        var shoulderL = chest + new Vector3(0.18f * scale, 0f, 0.08f * scale);
        var shoulderR = chest + new Vector3(-0.18f * scale, 0f, 0.08f * scale);
        void Bone(Vector3 a, Vector3 b) => lines.Add((a, b));
        Bone(hip, chest);
        Bone(chest, head);
        Bone(hip, knee);
        Bone(knee, foot);
        Bone(shoulderL, shoulderR);
        Bone(chest, shoulderL);
        Bone(chest, shoulderR);
        Bone(head + new Vector3(0.08f * scale, 0f, 0f), head + new Vector3(-0.08f * scale, 0f, 0f));
        Bone(head + new Vector3(0f, 0f, 0.08f * scale), head + new Vector3(0f, 0f, -0.02f * scale));

        var eye = head + new Vector3(0f, -0.06f * scale, 0.04f * scale);
        var cone = 0.55f * scale;
        Bone(eye, eye + new Vector3(0f, -1.4f * scale, 0.15f * scale));
        Bone(eye, eye + new Vector3(cone, -1.3f * scale, 0.35f * scale));
        Bone(eye, eye + new Vector3(-cone, -1.3f * scale, 0.35f * scale));
        Bone(eye, eye + new Vector3(cone, -1.3f * scale, -0.15f * scale));
        Bone(eye, eye + new Vector3(-cone, -1.3f * scale, -0.15f * scale));

        Arc(lines, chest + new Vector3(0f, -0.15f * scale, -0.05f * scale), 0.38f * scale, 18);
        Arc(lines, hip + new Vector3(0f, -0.2f * scale, -0.05f * scale), 0.55f * scale, 18);
        return lines;
    }

    private static void Arc(List<(Vector3 A, Vector3 B)> lines, Vector3 center, float radius, int steps)
    {
        Vector3 prev = center + new Vector3(0f, -radius, 0f);
        for (var i = 1; i <= steps; i++)
        {
            var t = -MathF.PI * 0.15f - (MathF.PI * 0.7f) * i / steps;
            var next = center + new Vector3(0f, MathF.Sin(t) * radius, MathF.Cos(t) * radius * 0.35f);
            lines.Add((prev, next));
            prev = next;
        }
    }

    private static EditableMesh Transformed(EditableMesh mesh, Matrix4x4 world)
    {
        var copy = mesh.Clone();
        copy.TransformPositions(world);
        return copy;
    }

    private static bool RayTriangle(Vector3 orig, Vector3 dir, Vector3 v0, Vector3 v1, Vector3 v2)
    {
        var e1 = v1 - v0;
        var e2 = v2 - v0;
        var p = Vector3.Cross(dir, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-8f) return false;
        var inv = 1f / det;
        var s = orig - v0;
        var u = inv * Vector3.Dot(s, p);
        if (u < 0f || u > 1f) return false;
        var q = Vector3.Cross(s, e1);
        var v = inv * Vector3.Dot(dir, q);
        if (v < 0f || u + v > 1f) return false;
        var t = inv * Vector3.Dot(e2, q);
        return t > 1e-5f;
    }
}
