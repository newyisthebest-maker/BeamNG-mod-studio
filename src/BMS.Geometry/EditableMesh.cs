// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using System.Text.Json.Serialization;

namespace BMS.Geometry;

/// <summary>One editable mesh vertex. Positions are meters in the object's local space.</summary>
public sealed class MeshVertex
{
    public Vector3 Position { get; set; }
    public Vector3 Normal { get; set; } = Vector3.UnitZ;
    public Vector2 Uv { get; set; }
    public Vector3 Color { get; set; } = Vector3.One;
    public bool HasVertexColor { get; set; }
    public bool Selected { get; set; }

    public MeshVertex Clone() => new()
    {
        Position = Position,
        Normal = Normal,
        Uv = Uv,
        Color = Color,
        HasVertexColor = HasVertexColor,
        Selected = Selected
    };
}

/// <summary>Triangle or quad (or n-gon) face. Indices refer to <see cref="EditableMesh.Vertices"/>.</summary>
public sealed class MeshFace
{
    public List<int> Indices { get; set; } = new();
    public bool Selected { get; set; }

    [JsonIgnore]
    public Vector3 Normal { get; set; }

    public MeshFace Clone() => new()
    {
        Indices = new List<int>(Indices),
        Selected = Selected,
        Normal = Normal
    };
}

/// <summary>Undirected edge derived from faces. Not persisted; rebuilt on load.</summary>
public readonly record struct MeshEdge(int A, int B);

/// <summary>
/// Editable polygon mesh: vertices, faces, derived edges, normals, UVs, and bounds.
/// This is the only geometry representation in the studio. There are no premade vehicle meshes.
/// </summary>
public sealed class EditableMesh
{
    public List<MeshVertex> Vertices { get; set; } = new();
    public List<MeshFace> Faces { get; set; } = new();

    [JsonIgnore]
    public List<MeshEdge> Edges { get; private set; } = new();

    [JsonIgnore]
    public Aabb Bounds { get; private set; } = Aabb.Empty;

    /// <summary>Increments whenever geometry changes so the viewport can keep GPU buffers until the mesh is edited.</summary>
    [JsonIgnore]
    public int Version { get; private set; } = 1;

    public void MarkDirty() => Version++;

    public int TriangleCount
    {
        get
        {
            var n = 0;
            foreach (var face in Faces)
                if (face.Indices.Count >= 3)
                    n += face.Indices.Count - 2;
            return n;
        }
    }

    public int AddVertex(Vector3 position, Vector2 uv = default)
    {
        Vertices.Add(new MeshVertex { Position = position, Uv = uv });
        return Vertices.Count - 1;
    }

    public void AddFace(params int[] indices)
    {
        if (indices.Length < 3) return;
        Faces.Add(new MeshFace { Indices = indices.ToList() });
    }

    public void AddFace(IEnumerable<int> indices)
    {
        var list = indices.ToList();
        if (list.Count < 3) return;
        Faces.Add(new MeshFace { Indices = list });
    }

    /// <summary>Rebuilds edges, face normals, vertex normals, and the bounding box.</summary>
    public void RecalculateAll()
    {
        RecalculateNormals();
        RecalculateEdges();
        RecalculateBounds();
        MarkDirty();
    }

    public void RecalculateBounds()
    {
        Bounds = Aabb.FromPoints(Vertices.Select(v => v.Position));
        MarkDirty();
    }

    public void RecalculateEdges()
    {
        var set = new HashSet<(int, int)>();
        var edges = new List<MeshEdge>();
        foreach (var face in Faces)
        {
            var idx = face.Indices;
            for (var i = 0; i < idx.Count; i++)
            {
                var a = idx[i];
                var b = idx[(i + 1) % idx.Count];
                if (a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                if (set.Add(key))
                    edges.Add(new MeshEdge(key.Item1, key.Item2));
            }
        }
        Edges = edges;
    }

    public void RecalculateNormals()
    {
        var accum = new Vector3[Vertices.Count];
        foreach (var face in Faces)
        {
            face.Normal = ComputeFaceNormal(face);
            var areaWeight = face.Normal; // unit normal; weight by a rough area below
            var area = FaceArea(face);
            var weighted = face.Normal * MathF.Max(area, 1e-8f);
            foreach (var i in face.Indices)
            {
                if ((uint)i < (uint)accum.Length)
                    accum[i] += weighted;
            }
            _ = areaWeight;
        }

        for (var i = 0; i < Vertices.Count; i++)
        {
            var n = accum[i];
            Vertices[i].Normal = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
        }
    }

    public Vector3 ComputeFaceNormal(MeshFace face)
    {
        var idx = face.Indices;
        if (idx.Count < 3) return Vector3.UnitZ;
        // Newell normal, stable for quads and slightly non-planar faces.
        var n = Vector3.Zero;
        for (var i = 0; i < idx.Count; i++)
        {
            var current = Vertices[idx[i]].Position;
            var next = Vertices[idx[(i + 1) % idx.Count]].Position;
            n.X += (current.Y - next.Y) * (current.Z + next.Z);
            n.Y += (current.Z - next.Z) * (current.X + next.X);
            n.Z += (current.X - next.X) * (current.Y + next.Y);
        }
        return n.LengthSquared() > 1e-16f ? Vector3.Normalize(n) : Vector3.UnitZ;
    }

    public Vector3 FaceCenter(MeshFace face)
    {
        if (face.Indices.Count == 0) return Vector3.Zero;
        var c = Vector3.Zero;
        foreach (var i in face.Indices)
            c += Vertices[i].Position;
        return c / face.Indices.Count;
    }

    public float FaceArea(MeshFace face)
    {
        if (face.Indices.Count < 3) return 0f;
        var origin = Vertices[face.Indices[0]].Position;
        var area = 0f;
        for (var i = 1; i < face.Indices.Count - 1; i++)
        {
            var a = Vertices[face.Indices[i]].Position - origin;
            var b = Vertices[face.Indices[i + 1]].Position - origin;
            area += Vector3.Cross(a, b).Length() * 0.5f;
        }
        return area;
    }

    /// <summary>Flips any face whose normal points toward the mesh centroid. Safe for mostly convex shells.</summary>
    public void OrientOutward()
    {
        RecalculateBounds();
        if (Bounds.IsEmpty) return;
        var center = Bounds.Center;
        foreach (var face in Faces)
        {
            var n = ComputeFaceNormal(face);
            var fc = FaceCenter(face);
            if (Vector3.Dot(n, fc - center) < 0f)
                face.Indices.Reverse();
        }
        RecalculateNormals();
    }

    public EditableMesh Clone()
    {
        var copy = new EditableMesh
        {
            Vertices = Vertices.Select(v => v.Clone()).ToList(),
            Faces = Faces.Select(f => f.Clone()).ToList()
        };
        copy.Edges = Edges.ToList();
        copy.Bounds = Bounds;
        copy.Version = Version;
        copy.MarkDirty();
        return copy;
    }

    /// <summary>Yields triangle index triples. Quads and n-gons are fan-triangulated.</summary>
    public IEnumerable<(int A, int B, int C)> Triangulate()
    {
        foreach (var face in Faces)
        {
            var idx = face.Indices;
            for (var i = 1; i < idx.Count - 1; i++)
                yield return (idx[0], idx[i], idx[i + 1]);
        }
    }

    public void ClearSelection()
    {
        foreach (var v in Vertices) v.Selected = false;
        foreach (var f in Faces) f.Selected = false;
    }

    public void SelectAllVertices(bool selected = true)
    {
        foreach (var v in Vertices) v.Selected = selected;
    }

    public IReadOnlyList<int> SelectedVertexIndices()
    {
        var list = new List<int>();
        for (var i = 0; i < Vertices.Count; i++)
            if (Vertices[i].Selected) list.Add(i);
        return list;
    }

    public IReadOnlyList<int> SelectedFaceIndices()
    {
        var list = new List<int>();
        for (var i = 0; i < Faces.Count; i++)
            if (Faces[i].Selected) list.Add(i);
        return list;
    }

    /// <summary>Selects faces whose normal points mostly upward (+Z).</summary>
    public int SelectTopFaces(float minDot = 0.55f)
    {
        RecalculateNormals();
        var count = 0;
        foreach (var face in Faces)
        {
            face.Selected = face.Normal.Z >= minDot;
            if (face.Selected) count++;
        }
        return count;
    }

    public void Translate(Vector3 delta, bool selectedOnly)
    {
        foreach (var v in Vertices)
        {
            if (selectedOnly && !v.Selected) continue;
            v.Position += delta;
        }
        RecalculateAll();
    }

    public void TransformPositions(Matrix4x4 matrix)
    {
        foreach (var v in Vertices)
            v.Position = Vector3.Transform(v.Position, matrix);
        RecalculateAll();
    }

    /// <summary>Average edge length in local space. Used by the JBeam baseline preview.</summary>
    public float AverageEdgeLength()
    {
        if (Edges.Count == 0) RecalculateEdges();
        if (Edges.Count == 0) return 0.1f;
        double sum = 0;
        foreach (var e in Edges)
            sum += Vector3.Distance(Vertices[e.A].Position, Vertices[e.B].Position);
        return (float)(sum / Edges.Count);
    }

    /// <summary>Rough enclosed volume from the bounding box, never zero.</summary>
    public float BoundingVolume()
    {
        RecalculateBounds();
        if (Bounds.IsEmpty) return 0.001f;
        var s = Bounds.Size;
        return MathF.Max(0.0001f, MathF.Abs(s.X * s.Y * s.Z));
    }
}
