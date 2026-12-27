// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Geometry;

namespace BMS.Map;

/// <summary>Generated map structures. Nothing is loaded from a premade vehicle or building pack.</summary>
public static class MapPropFactory
{
    public static EditableMesh Building()
    {
        var mesh = PrimitiveFactory.Box(8f, 10f, 6f);
        Append(mesh, PrimitiveFactory.Box(8.4f, 10.4f, 0.4f), new Vector3(0, 0, 6f));
        return mesh;
    }

    public static EditableMesh Garage()
    {
        var mesh = PrimitiveFactory.Box(6f, 7f, 3.2f);
        Append(mesh, PrimitiveFactory.Box(6.3f, 7.3f, 0.25f), new Vector3(0, 0, 3.2f));
        return mesh;
    }

    public static EditableMesh Tree()
    {
        var mesh = PrimitiveFactory.Cylinder(0.22f, 2.2f, 10);
        Append(mesh, PrimitiveFactory.Cylinder(1.4f, 2.4f, 12), new Vector3(0, 0, 1.8f));
        return mesh;
    }

    public static EditableMesh Barrier() => PrimitiveFactory.Box(0.35f, 2.4f, 0.9f);

    public static EditableMesh Lamp()
    {
        var mesh = PrimitiveFactory.Cylinder(0.08f, 4.2f, 8);
        Append(mesh, PrimitiveFactory.Box(0.5f, 0.5f, 0.18f), new Vector3(0, 0, 4.2f));
        return mesh;
    }

    public static EditableMesh Create(string kind) => kind switch
    {
        "Garage" => Garage(),
        "Tree" => Tree(),
        "Barrier" => Barrier(),
        "Lamp" => Lamp(),
        _ => Building()
    };

    private static void Append(EditableMesh target, EditableMesh source, Vector3 offset)
    {
        var start = target.Vertices.Count;
        foreach (var vertex in source.Vertices)
            target.AddVertex(vertex.Position + offset, vertex.Uv);
        foreach (var face in source.Faces)
            target.AddFace(face.Indices.Select(i => i + start));
        target.RecalculateAll();
    }
}
