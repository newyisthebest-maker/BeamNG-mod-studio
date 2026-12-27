// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>Local-space triangle grid used for fixture hover and picking. Rebuilt only when the mesh version changes.</summary>
public sealed class MeshAccel
{
    public int Version { get; private set; }
    public Aabb Bounds { get; private set; } = Aabb.Empty;

    private Vector3[] _a = Array.Empty<Vector3>();
    private Vector3[] _b = Array.Empty<Vector3>();
    private Vector3[] _c = Array.Empty<Vector3>();
    private Vector3[] _n = Array.Empty<Vector3>();
    private int[] _cells = Array.Empty<int>();
    private int[] _starts = Array.Empty<int>();
    private int _nx, _ny, _nz;
    private Vector3 _origin;
    private Vector3 _invCell;

    public static MeshAccel Build(EditableMesh mesh)
    {
        var accel = new MeshAccel { Version = mesh.Version };
        // Never call RecalculateBounds here: that marks the mesh dirty and forces a GPU reupload every pick.
        accel.Bounds = mesh.Bounds.IsEmpty
            ? Aabb.FromPoints(mesh.Vertices.Select(v => v.Position))
            : mesh.Bounds;
        var tris = new List<(Vector3 A, Vector3 B, Vector3 C, Vector3 N)>();
        foreach (var (ia, ib, ic) in mesh.Triangulate())
        {
            if ((uint)ia >= (uint)mesh.Vertices.Count || (uint)ib >= (uint)mesh.Vertices.Count || (uint)ic >= (uint)mesh.Vertices.Count)
                continue;
            var a = mesh.Vertices[ia].Position;
            var b = mesh.Vertices[ib].Position;
            var c = mesh.Vertices[ic].Position;
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-16f) continue;
            tris.Add((a, b, c, Vector3.Normalize(n)));
        }

        accel._a = new Vector3[tris.Count];
        accel._b = new Vector3[tris.Count];
        accel._c = new Vector3[tris.Count];
        accel._n = new Vector3[tris.Count];
        for (var i = 0; i < tris.Count; i++)
        {
            accel._a[i] = tris[i].A;
            accel._b[i] = tris[i].B;
            accel._c[i] = tris[i].C;
            accel._n[i] = tris[i].N;
        }

        if (tris.Count == 0 || accel.Bounds.IsEmpty)
            return accel;

        var size = accel.Bounds.Size;
        var longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        var target = Math.Clamp((int)MathF.Ceiling(MathF.Pow(Math.Max(tris.Count, 1), 1f / 3f)), 4, 24);
        accel._nx = AxisCells(size.X, longest, target);
        accel._ny = AxisCells(size.Y, longest, target);
        accel._nz = AxisCells(size.Z, longest, target);
        accel._origin = accel.Bounds.Min;
        accel._invCell = new Vector3(
            accel._nx / MathF.Max(size.X, 1e-4f),
            accel._ny / MathF.Max(size.Y, 1e-4f),
            accel._nz / MathF.Max(size.Z, 1e-4f));

        var cellCount = accel._nx * accel._ny * accel._nz;
        var counts = new int[cellCount];
        var ranges = new List<(int Tri, int X0, int Y0, int Z0, int X1, int Y1, int Z1)>(tris.Count);
        for (var i = 0; i < tris.Count; i++)
        {
            var tmin = Vector3.Min(tris[i].A, Vector3.Min(tris[i].B, tris[i].C));
            var tmax = Vector3.Max(tris[i].A, Vector3.Max(tris[i].B, tris[i].C));
            var x0 = accel.Cell(tmin.X, accel._origin.X, accel._invCell.X, accel._nx);
            var y0 = accel.Cell(tmin.Y, accel._origin.Y, accel._invCell.Y, accel._ny);
            var z0 = accel.Cell(tmin.Z, accel._origin.Z, accel._invCell.Z, accel._nz);
            var x1 = accel.Cell(tmax.X, accel._origin.X, accel._invCell.X, accel._nx);
            var y1 = accel.Cell(tmax.Y, accel._origin.Y, accel._invCell.Y, accel._ny);
            var z1 = accel.Cell(tmax.Z, accel._origin.Z, accel._invCell.Z, accel._nz);
            ranges.Add((i, x0, y0, z0, x1, y1, z1));
            for (var z = z0; z <= z1; z++)
            for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                counts[accel.Index(x, y, z)]++;
        }

        accel._starts = new int[cellCount + 1];
        for (var i = 0; i < cellCount; i++)
            accel._starts[i + 1] = accel._starts[i] + counts[i];
        accel._cells = new int[accel._starts[cellCount]];
        var cursor = new int[cellCount];
        Array.Copy(accel._starts, cursor, cellCount);
        foreach (var range in ranges)
        {
            for (var z = range.Z0; z <= range.Z1; z++)
            for (var y = range.Y0; y <= range.Y1; y++)
            for (var x = range.X0; x <= range.X1; x++)
            {
                var cell = accel.Index(x, y, z);
                accel._cells[cursor[cell]++] = range.Tri;
            }
        }
        return accel;
    }

    public bool Raycast(Vector3 origin, Vector3 direction, out float t, out Vector3 normal)
    {
        t = float.MaxValue;
        normal = Vector3.UnitZ;
        if (_a.Length == 0) return false;
        if (!HitAabb(origin, direction, Bounds, out var tEnter, out var tExit)) return false;

        var hit = false;
        var seen = _a.Length <= 48 ? null : new HashSet<int>();
        if (_starts.Length == 0 || seen == null)
        {
            for (var i = 0; i < _a.Length; i++)
            {
                if (!RayTriangle(origin, direction, _a[i], _b[i], _c[i], out var ht) || ht >= t || ht < 0f) continue;
                t = ht;
                normal = _n[i];
                hit = true;
            }
            return hit;
        }

        var start = origin + direction * MathF.Max(tEnter, 0f);
        var end = origin + direction * MathF.Max(tExit, tEnter);
        var steps = Math.Max(_nx, Math.Max(_ny, _nz)) * 3;
        for (var s = 0; s <= steps; s++)
        {
            var p = Vector3.Lerp(start, end, s / (float)steps);
            var x = Cell(p.X, _origin.X, _invCell.X, _nx);
            var y = Cell(p.Y, _origin.Y, _invCell.Y, _ny);
            var z = Cell(p.Z, _origin.Z, _invCell.Z, _nz);
            for (var dz = -1; dz <= 1; dz++)
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var cx = x + dx; var cy = y + dy; var cz = z + dz;
                if ((uint)cx >= (uint)_nx || (uint)cy >= (uint)_ny || (uint)cz >= (uint)_nz) continue;
                var cell = Index(cx, cy, cz);
                for (var k = _starts[cell]; k < _starts[cell + 1]; k++)
                {
                    var tri = _cells[k];
                    if (!seen.Add(tri)) continue;
                    if (!RayTriangle(origin, direction, _a[tri], _b[tri], _c[tri], out var ht) || ht >= t || ht < 0f) continue;
                    t = ht;
                    normal = _n[tri];
                    hit = true;
                }
            }
            if (hit && t < tEnter + (tExit - tEnter) * (s / (float)steps) + 0.05f)
                break;
        }
        return hit;
    }

    private int Index(int x, int y, int z) => (z * _ny + y) * _nx + x;

    private int Cell(float v, float origin, float inv, int count)
    {
        var i = (int)MathF.Floor((v - origin) * inv);
        if (i < 0) return 0;
        if (i >= count) return count - 1;
        return i;
    }

    private static int AxisCells(float size, float longest, int target)
    {
        if (longest < 1e-5f) return 1;
        return Math.Clamp((int)MathF.Round(target * (size / longest)), 1, target);
    }

    private static bool HitAabb(Vector3 origin, Vector3 dir, Aabb box, out float tEnter, out float tExit)
    {
        tEnter = 0f;
        tExit = float.MaxValue;
        if (box.IsEmpty) return false;
        return Slab(origin.X, dir.X, box.Min.X, box.Max.X, ref tEnter, ref tExit)
            && Slab(origin.Y, dir.Y, box.Min.Y, box.Max.Y, ref tEnter, ref tExit)
            && Slab(origin.Z, dir.Z, box.Min.Z, box.Max.Z, ref tEnter, ref tExit)
            && tExit >= MathF.Max(tEnter, 0f);
    }

    private static bool Slab(float origin, float dir, float min, float max, ref float tEnter, ref float tExit)
    {
        if (MathF.Abs(dir) < 1e-8f)
            return origin >= min && origin <= max;
        var t0 = (min - origin) / dir;
        var t1 = (max - origin) / dir;
        if (t0 > t1) (t0, t1) = (t1, t0);
        tEnter = MathF.Max(tEnter, t0);
        tExit = MathF.Min(tExit, t1);
        return tEnter <= tExit;
    }

    public static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(dir, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-8f) return false;
        var inv = 1f / det;
        var tv = origin - a;
        var u = Vector3.Dot(tv, p) * inv;
        if (u < 0f || u > 1f) return false;
        var q = Vector3.Cross(tv, e1);
        var v = Vector3.Dot(dir, q) * inv;
        if (v < 0f || u + v > 1f) return false;
        t = Vector3.Dot(e2, q) * inv;
        return t > 1e-5f;
    }
}
