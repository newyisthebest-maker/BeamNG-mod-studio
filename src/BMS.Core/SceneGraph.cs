// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>Parent-chain transforms, visibility, bounds, and naming helpers.</summary>
public static class SceneGraph
{
    public static Matrix4x4 WorldMatrix(BmsProject project, SceneObject obj)
    {
        var local = obj.Transform.ToMatrix();
        if (obj.ParentId is Guid parentId && project.Find(parentId) is { } parent && parent.Id != obj.Id)
            return local * WorldMatrix(project, parent);
        return local;
    }

    public static Aabb WorldBounds(BmsProject project, SceneObject obj)
    {
        if (obj.Mesh.Vertices.Count == 0) return Aabb.Empty;
        var local = obj.Mesh.Bounds;
        if (local.IsEmpty)
        {
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (var vertex in obj.Mesh.Vertices)
            {
                min = Vector3.Min(min, vertex.Position);
                max = Vector3.Max(max, vertex.Position);
            }
            local = new Aabb(min, max);
        }
        return local.Transformed(WorldMatrix(project, obj));
    }

    public static Aabb VehicleBounds(BmsProject project)
    {
        var box = Aabb.Empty;
        foreach (var obj in project.Objects)
        {
            if (!IsEffectivelyVisible(project, obj)) continue;
            box = Aabb.Union(box, WorldBounds(project, obj));
        }
        return box;
    }

    public static bool IsEffectivelyVisible(BmsProject project, SceneObject obj)
    {
        var guard = 0;
        SceneObject? current = obj;
        while (current != null && guard++ < 64)
        {
            if (!current.Visible) return false;
            current = current.ParentId is Guid id ? project.Find(id) : null;
        }
        return true;
    }

    public static string UniqueName(BmsProject project, string desired)
    {
        var baseName = string.IsNullOrWhiteSpace(desired) ? "Object" : desired.Trim();
        if (project.Objects.All(o => !string.Equals(o.Name, baseName, StringComparison.OrdinalIgnoreCase)))
            return baseName;
        for (var i = 2; i < 10000; i++)
        {
            var candidate = $"{baseName} {i}";
            if (project.Objects.All(o => !string.Equals(o.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return baseName + " " + Guid.NewGuid().ToString("N")[..6];
    }

    public static void DeleteWithChildren(BmsProject project, Guid id)
    {
        var remove = new HashSet<Guid> { id };
        var grew = true;
        while (grew)
        {
            grew = false;
            foreach (var obj in project.Objects)
            {
                if (obj.ParentId is Guid parent && remove.Contains(parent) && remove.Add(obj.Id))
                    grew = true;
            }
        }
        project.Objects.RemoveAll(o => remove.Contains(o.Id));
    }

    /// <summary>Adds an imported model, preserving names, hierarchy, and the aligned transforms.</summary>
    public static List<SceneObject> AddImported(BmsProject project, ImportedModel model)
    {
        var ids = model.Objects.Select(_ => Guid.NewGuid()).ToArray();
        var added = new List<SceneObject>();
        for (var i = 0; i < model.Objects.Count; i++)
        {
            var src = model.Objects[i];
            var obj = new SceneObject
            {
                Id = ids[i],
                ParentId = src.ParentIndex >= 0 && src.ParentIndex < ids.Length ? ids[src.ParentIndex] : null,
                Name = UniqueName(project, src.Name),
                Mesh = src.Mesh,
                Transform = src.Transform,
                BaseColor = src.BaseColor,
                Opacity = src.Opacity <= 0f ? 1f : src.Opacity,
                Metallic = src.Metallic,
                Roughness = src.Roughness > 0f ? src.Roughness : 0.45f
            };
            if (HasUsableNormals(obj.Mesh))
            {
                obj.Mesh.RecalculateEdges();
                obj.Mesh.RecalculateBounds();
            }
            else
                obj.Mesh.RecalculateAll();
            project.Objects.Add(obj);
            added.Add(obj);
        }
        return added;
    }

    public static Vector3 WorldPoint(BmsProject project, SceneObject obj, Vector3 local) =>
        Vector3.Transform(local, WorldMatrix(project, obj));

    private static bool HasUsableNormals(EditableMesh mesh)
    {
        var checkedCount = 0;
        foreach (var v in mesh.Vertices)
        {
            if (v.Normal.LengthSquared() > 0.01f) return true;
            if (++checkedCount >= 12) break;
        }
        return false;
    }
}
