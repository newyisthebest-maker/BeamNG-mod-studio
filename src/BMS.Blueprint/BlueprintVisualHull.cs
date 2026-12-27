// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Geometry;

namespace BMS.Blueprint;

/// <summary>Meshes reconstructed from the four blueprint silhouettes.</summary>
public sealed class BlueprintHullResult
{
    public EditableMesh Body { get; set; } = new();
    public EditableMesh Glass { get; set; } = new();
    public EditableMesh Trim { get; set; } = new();
    public EditableMesh Roof { get; set; } = new();
    public BlueprintFourView Views { get; set; } = new();
    public BlueprintDetail Detail { get; set; } = new();
}

/// <summary>
/// Builds a car mesh by intersecting the four orthographic blueprint silhouettes.
/// The body comes from the uploaded sheet, not from a template.
/// </summary>
public static class BlueprintVisualHull
{
    public const int LengthCells = 220;
    public const int WidthCells = 96;
    public const int HeightCells = 96;

    public static BlueprintHullResult Build(string path)
    {
        var views = Blueprint4ViewSegmenter.Segment(path);
        var sdf = BuildSdf(views);
        CarveWheelArches(sdf, views);
        SmoothSdf(sdf);
        SmoothSdf(sdf);
        // Smoothing can soften the arch lip. Carve again so the wheel openings stay open.
        CarveWheelArches(sdf, views);
        var mesh = March(sdf, views);
        WeldAndSmooth(mesh);
        var split = SplitMaterials(mesh, views);
        var greenhouse = MeasureGreenhouse(views);
        FitGreenhouseToHull(mesh, views, greenhouse);
        AppendMesh(split.Glass, BuildSmoothGlass(mesh, views, greenhouse));
        split.Roof = views.CarbonRoof ? BuildCarbonRoof(mesh, views) : new EditableMesh();
        AppendWindowTrim(split.Trim, mesh, views, greenhouse);
        return new BlueprintHullResult
        {
            Body = split.Body,
            Glass = split.Glass,
            Trim = split.Trim,
            Roof = split.Roof,
            Views = views,
            Detail = ToDetail(path, views)
        };
    }

    private static float[] BuildSdf(BlueprintFourView views)
    {
        var nx = WidthCells;
        var ny = LengthCells;
        var nz = HeightCells;
        var sdf = new float[nx * ny * nz];
        var halfW = views.Width * 0.5f;
        var halfL = views.Length * 0.5f;
        var padX = views.Width * 0.04f;
        var padY = views.Length * 0.03f;
        var padZ = views.Height * 0.04f;
        const float k = 0.015f;

        for (var iz = 0; iz < nz; iz++)
        {
            var z = -padZ + (views.Height + 2f * padZ) * iz / (nz - 1);
            var vSide = 1f - z / Math.Max(0.01f, views.Height);
            for (var iy = 0; iy < ny; iy++)
            {
                // iy = 0 is the nose (-Y). Side and top were oriented nose-left.
                var y = -halfL - padY + (views.Length + 2f * padY) * iy / (ny - 1);
                var u = (y + halfL) / Math.Max(0.01f, views.Length);
                var sdfSide = SampleSdf(views.Side, u, vSide) * (views.Height / Math.Max(1, views.Side.Height));
                var frontWeight = SmoothStep(0.42f, 0.58f, 1f - u);
                for (var ix = 0; ix < nx; ix++)
                {
                    var x = -halfW - padX + (views.Width + 2f * padX) * ix / (nx - 1);
                    var ax = MathF.Abs(x);
                    var vTop = 0.5f - ax / Math.Max(0.01f, views.Width);
                    // Mirror: sample the +X half of the top and end views.
                    var uEnd = 0.5f + ax / Math.Max(0.01f, views.Width);
                    var sdfTop = SampleSdf(views.Top, u, vTop) * (views.Length / Math.Max(1, views.Top.Width));
                    var sdfFront = SampleSdf(views.Front, uEnd, vSide) * (views.Height / Math.Max(1, views.Front.Height));
                    var sdfRear = SampleSdf(views.Rear, uEnd, vSide) * (views.Height / Math.Max(1, views.Rear.Height));
                    var sdfEnd = sdfFront * frontWeight + sdfRear * (1f - frontWeight);
                    var hull = SmoothMax(sdfSide, SmoothMax(sdfTop, sdfEnd, k), k);
                    sdf[(iz * ny + iy) * nx + ix] = hull;
                }
            }
        }
        return sdf;
    }

    private static void CarveWheelArches(float[] sdf, BlueprintFourView views)
    {
        var nx = WidthCells;
        var ny = LengthCells;
        var nz = HeightCells;
        var halfW = views.Width * 0.5f;
        var halfL = views.Length * 0.5f;
        var padX = views.Width * 0.04f;
        var padY = views.Length * 0.03f;
        var padZ = views.Height * 0.04f;
        var frontY = -halfL + views.FrontAxleU * views.Length;
        var rearY = -halfL + views.RearAxleU * views.Length;
        var wheelZ = (1f - views.WheelCenterV) * views.Height;
        var radius = views.WheelRadius * 1.16f;
        var outer = views.Width * 0.22f;

        for (var iz = 0; iz < nz; iz++)
        {
            var z = -padZ + (views.Height + 2f * padZ) * iz / (nz - 1);
            for (var iy = 0; iy < ny; iy++)
            {
                var y = -halfL - padY + (views.Length + 2f * padY) * iy / (ny - 1);
                var dFront = MathF.Sqrt((y - frontY) * (y - frontY) + (z - wheelZ) * (z - wheelZ));
                var dRear = MathF.Sqrt((y - rearY) * (y - rearY) + (z - wheelZ) * (z - wheelZ));
                var d = MathF.Min(dFront, dRear);
                if (d > radius + 0.08f) continue;
                for (var ix = 0; ix < nx; ix++)
                {
                    var x = -halfW - padX + (views.Width + 2f * padX) * ix / (nx - 1);
                    if (MathF.Abs(x) < outer) continue;
                    var idx = (iz * ny + iy) * nx + ix;
                    // Positive outside: push the arch voxels out of the body.
                    sdf[idx] = MathF.Max(sdf[idx], radius - d);
                }
            }
        }
    }

    private static EditableMesh March(float[] sdf, BlueprintFourView views)
    {
        var nx = WidthCells;
        var ny = LengthCells;
        var nz = HeightCells;
        var halfW = views.Width * 0.5f;
        var halfL = views.Length * 0.5f;
        var padX = views.Width * 0.04f;
        var padY = views.Length * 0.03f;
        var padZ = views.Height * 0.04f;

        Vector3 Point(int ix, int iy, int iz) => new(
            -halfW - padX + (views.Width + 2f * padX) * ix / (nx - 1),
            -halfL - padY + (views.Length + 2f * padY) * iy / (ny - 1),
            -padZ + (views.Height + 2f * padZ) * iz / (nz - 1));

        float Sample(int ix, int iy, int iz) => sdf[(iz * ny + iy) * nx + ix];

        var mesh = new EditableMesh();
        var edgeVert = new Dictionary<long, int>();
        int EdgeVertex(int ax, int ay, int az, int bx, int by, int bz)
        {
            long Key(int x, int y, int z) => ((long)z * ny + y) * nx + x;
            var ka = Key(ax, ay, az);
            var kb = Key(bx, by, bz);
            var key = ka < kb ? (ka << 32) | kb : (kb << 32) | ka;
            if (edgeVert.TryGetValue(key, out var existing)) return existing;
            var va = Sample(ax, ay, az);
            var vb = Sample(bx, by, bz);
            var t = MathF.Abs(vb - va) < 1e-6f ? 0.5f : va / (va - vb);
            t = Math.Clamp(t, 0f, 1f);
            var p = Vector3.Lerp(Point(ax, ay, az), Point(bx, by, bz), t);
            var id = mesh.Vertices.Count;
            mesh.Vertices.Add(new MeshVertex { Position = p });
            edgeVert[key] = id;
            return id;
        }

        // Corner order matches the classic marching-cubes tables.
        int[] cx = { 0, 1, 1, 0, 0, 1, 1, 0 };
        int[] cy = { 0, 0, 1, 1, 0, 0, 1, 1 };
        int[] cz = { 0, 0, 0, 0, 1, 1, 1, 1 };
        int[,] edges = { { 0, 1 }, { 1, 2 }, { 2, 3 }, { 3, 0 }, { 4, 5 }, { 5, 6 }, { 6, 7 }, { 7, 4 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };

        for (var iz = 0; iz < nz - 1; iz++)
        for (var iy = 0; iy < ny - 1; iy++)
        for (var ix = 0; ix < nx - 1; ix++)
        {
            var cube = 0;
            var val = new float[8];
            for (var c = 0; c < 8; c++)
            {
                val[c] = Sample(ix + cx[c], iy + cy[c], iz + cz[c]);
                if (val[c] < 0f) cube |= 1 << c;
            }
            if (cube == 0 || cube == 255) continue;
            var vert = new int[12];
            for (var e = 0; e < 12; e++)
            {
                if ((MarchingCubesTables.Edge[cube] & (1 << e)) == 0) continue;
                var a = edges[e, 0];
                var b = edges[e, 1];
                vert[e] = EdgeVertex(ix + cx[a], iy + cy[a], iz + cz[a], ix + cx[b], iy + cy[b], iz + cz[b]);
            }
            var row = cube * 16;
            for (var t = 0; MarchingCubesTables.Tri[row + t] >= 0; t += 3)
            {
                var i0 = vert[MarchingCubesTables.Tri[row + t]];
                var i1 = vert[MarchingCubesTables.Tri[row + t + 1]];
                var i2 = vert[MarchingCubesTables.Tri[row + t + 2]];
                if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                // Tables wind inward for a negative-inside field. Flip so the outside is the front face.
                mesh.AddFace(new[] { i0, i2, i1 });
            }
        }
        return mesh;
    }

    private static void WeldAndSmooth(EditableMesh mesh)
    {
        // Marching cubes already shares edge vertices. Drop unused ones, then Taubin-smooth.
        var used = new bool[mesh.Vertices.Count];
        foreach (var face in mesh.Faces)
        foreach (var i in face.Indices)
            used[i] = true;
        var remap = new int[mesh.Vertices.Count];
        var kept = new List<MeshVertex>();
        for (var i = 0; i < mesh.Vertices.Count; i++)
        {
            if (!used[i]) { remap[i] = -1; continue; }
            remap[i] = kept.Count;
            kept.Add(mesh.Vertices[i]);
        }
        mesh.Vertices.Clear();
        mesh.Vertices.AddRange(kept);
        foreach (var face in mesh.Faces)
            for (var i = 0; i < face.Indices.Count; i++)
                face.Indices[i] = remap[face.Indices[i]];

        var neighbors = new List<int>[mesh.Vertices.Count];
        for (var i = 0; i < neighbors.Length; i++) neighbors[i] = new List<int>();
        foreach (var face in mesh.Faces)
        {
            var idx = face.Indices;
            for (var i = 0; i < idx.Count; i++)
            {
                var a = idx[i];
                var b = idx[(i + 1) % idx.Count];
                if (!neighbors[a].Contains(b)) neighbors[a].Add(b);
                if (!neighbors[b].Contains(a)) neighbors[b].Add(a);
            }
        }

        void Step(float amount)
        {
            var next = new Vector3[mesh.Vertices.Count];
            for (var i = 0; i < mesh.Vertices.Count; i++)
            {
                var p = mesh.Vertices[i].Position;
                if (neighbors[i].Count == 0) { next[i] = p; continue; }
                var avg = Vector3.Zero;
                foreach (var n in neighbors[i]) avg += mesh.Vertices[n].Position;
                avg /= neighbors[i].Count;
                next[i] = p + (avg - p) * amount;
            }
            for (var i = 0; i < next.Length; i++)
                mesh.Vertices[i].Position = next[i];
        }

        // Gentle Taubin: enough to take the marching-cubes stair steps off the panels
        // without shrinking the nose or closing the wheel arches.
        for (var i = 0; i < 7; i++)
        {
            Step(0.28f);
            Step(-0.29f);
        }
        SplitCreases(mesh, 58f * MathF.PI / 180f);
        mesh.RecalculateAll();
    }

    private static void SmoothSdf(float[] sdf)
    {
        var nx = WidthCells;
        var ny = LengthCells;
        var nz = HeightCells;
        var tmp = new float[sdf.Length];
        // One gentle separable Gaussian. Wide enough to calm marching-cubes stair steps,
        // light enough to keep the sheet silhouette and the wheel-arch openings.
        BlurAxis(sdf, tmp, nx, ny, nz, 1, 0, 0);
        BlurAxis(tmp, sdf, nx, ny, nz, 0, 1, 0);
        BlurAxis(sdf, tmp, nx, ny, nz, 0, 0, 1);
        Array.Copy(tmp, sdf, sdf.Length);
    }

    private static void BlurAxis(float[] src, float[] dst, int nx, int ny, int nz, int dx, int dy, int dz)
    {
        // [1 4 6 4 1] / 16
        ReadOnlySpan<float> kernel = stackalloc float[] { 1f, 4f, 6f, 4f, 1f };
        for (var iz = 0; iz < nz; iz++)
        for (var iy = 0; iy < ny; iy++)
        for (var ix = 0; ix < nx; ix++)
        {
            var sum = 0f;
            var weight = 0f;
            for (var k = -2; k <= 2; k++)
            {
                var sx = ix + dx * k;
                var sy = iy + dy * k;
                var sz = iz + dz * k;
                if ((uint)sx >= (uint)nx || (uint)sy >= (uint)ny || (uint)sz >= (uint)nz) continue;
                var w = kernel[k + 2];
                sum += src[(sz * ny + sy) * nx + sx] * w;
                weight += w;
            }
            dst[(iz * ny + iy) * nx + ix] = weight > 0f ? sum / weight : src[(iz * ny + iy) * nx + ix];
        }
    }

    private static void SplitCreases(EditableMesh mesh, float creaseRadians)
    {
        var faceNormals = new Vector3[mesh.Faces.Count];
        for (var f = 0; f < mesh.Faces.Count; f++)
            faceNormals[f] = mesh.ComputeFaceNormal(mesh.Faces[f]);

        var vertexFaces = new List<int>[mesh.Vertices.Count];
        for (var i = 0; i < vertexFaces.Length; i++) vertexFaces[i] = new List<int>();
        for (var f = 0; f < mesh.Faces.Count; f++)
        foreach (var i in mesh.Faces[f].Indices)
            if ((uint)i < (uint)vertexFaces.Length)
                vertexFaces[i].Add(f);

        var cosLimit = MathF.Cos(creaseRadians);
        for (var v = 0; v < vertexFaces.Length; v++)
        {
            var faces = vertexFaces[v];
            if (faces.Count < 2) continue;
            var groups = new List<List<int>>();
            foreach (var f in faces)
            {
                var placed = false;
                foreach (var group in groups)
                {
                    if (Vector3.Dot(faceNormals[f], faceNormals[group[0]]) >= cosLimit)
                    {
                        group.Add(f);
                        placed = true;
                        break;
                    }
                }
                if (!placed) groups.Add(new List<int> { f });
            }
            if (groups.Count < 2) continue;
            for (var g = 1; g < groups.Count; g++)
            {
                var copy = mesh.Vertices[v].Clone();
                var id = mesh.Vertices.Count;
                mesh.Vertices.Add(copy);
                foreach (var f in groups[g])
                {
                    var idx = mesh.Faces[f].Indices;
                    for (var k = 0; k < idx.Count; k++)
                        if (idx[k] == v) idx[k] = id;
                }
            }
        }
    }

    private static (EditableMesh Body, EditableMesh Glass, EditableMesh Trim, EditableMesh Roof) SplitMaterials(EditableMesh mesh, BlueprintFourView views)
    {
        var body = new EditableMesh();
        var glass = new EditableMesh();
        var trim = new EditableMesh();
        var roof = new EditableMesh();
        var maps = new Dictionary<int, Dictionary<int, int>>
        {
            [0] = new(),
            [1] = new(),
            [2] = new(),
            [3] = new()
        };
        int Key(EditableMesh target) => target == glass ? 1 : target == trim ? 2 : target == roof ? 3 : 0;
        var halfL = views.Length * 0.5f;
        var greenhouse = MeasureGreenhouse(views);
        FitGreenhouseToHull(mesh, views, greenhouse);

        foreach (var face in mesh.Faces)
        {
            if (face.Indices.Count < 3) continue;
            var center = Vector3.Zero;
            var normal = Vector3.Zero;
            foreach (var i in face.Indices)
            {
                center += mesh.Vertices[i].Position;
                normal += mesh.Vertices[i].Normal;
            }
            center /= face.Indices.Count;
            normal = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : Vector3.UnitZ;
            var zone = ClassifyFace(views, greenhouse, center, normal, halfL);
            var target = zone switch
            {
                1 => glass,
                2 => trim,
                3 => roof,
                _ => body
            };
            var ids = new int[face.Indices.Count];
            for (var i = 0; i < face.Indices.Count; i++)
            {
                var srcIndex = face.Indices[i];
                if (!maps[Key(target)].TryGetValue(srcIndex, out var id))
                {
                    var src = mesh.Vertices[srcIndex];
                    id = target.Vertices.Count;
                    var copy = src.Clone();
                    copy.HasVertexColor = false;
                    copy.Color = Vector3.One;
                    target.Vertices.Add(copy);
                    maps[Key(target)][srcIndex] = id;
                }
                ids[i] = id;
            }
            target.AddFace(ids);
        }
        if (body.Faces.Count > 0) body.RecalculateAll();
        if (glass.Faces.Count > 0) glass.RecalculateAll();
        if (trim.Faces.Count > 0) trim.RecalculateAll();
        if (roof.Faces.Count > 0) roof.RecalculateAll();
        return (body, glass, trim, roof);
    }

    /// <summary>0 paint, 1 glass, 2 trim, 3 carbon roof. Windows are geometric, not per-pixel.</summary>
    private static int ClassifyFace(BlueprintFourView views, Greenhouse greenhouse, Vector3 p, Vector3 n, float halfL)
    {
        var u = Math.Clamp((p.Y + halfL) / Math.Max(0.01f, views.Length), 0f, 1f);
        var roofZ = RoofAt(greenhouse, u);

        // Studio up is +Z. Roof faces stay solid paint. The request's upward axis is this +Z.
        var onRoof = n.Z > 0.65f || (p.Z > roofZ - 0.04f && n.Z > 0.28f);
        if (onRoof)
            return 0;

        if (OnPillar(greenhouse, p, n, roofZ))
            return 0;

        if (InSideGlass(greenhouse, p, n, roofZ) || InWindshield(greenhouse, p, n) || InRearGlass(greenhouse, p, n))
            return 1;

        // Lower sill, rocker, and valance.
        if (p.Z < views.WheelRadius * 0.78f)
            return 2;

        return 0;
    }

    private static bool InSideGlass(Greenhouse g, Vector3 p, Vector3 n, float roofZ)
    {
        if (MathF.Abs(n.X) < 0.38f || n.Z > 0.48f) return false;
        if (p.Z < g.BeltZ + 0.018f || p.Z > roofZ - 0.045f) return false;
        if (p.Y < g.SideY0 + 0.03f || p.Y > g.SideY1 - 0.03f) return false;
        if (MathF.Abs(p.Y - g.BPillarY) < 0.028f) return false;
        if (g.CPillarY > g.BPillarY + 0.08f && MathF.Abs(p.Y - g.CPillarY) < 0.026f) return false;
        return true;
    }

    private static bool InWindshield(Greenhouse g, Vector3 p, Vector3 n)
    {
        if (n.Y > -0.22f || n.Z > 0.62f) return false;
        if (p.Y < g.WindshieldY0 || p.Y > g.WindshieldY1) return false;
        if (p.Z < g.WindshieldZ0 || p.Z > g.WindshieldZ1) return false;
        var t = (p.Z - g.WindshieldZ0) / MathF.Max(0.02f, g.WindshieldZ1 - g.WindshieldZ0);
        var half = g.WindshieldHalfBottom + (g.WindshieldHalfTop - g.WindshieldHalfBottom) * t;
        return MathF.Abs(p.X) < half;
    }

    private static bool InRearGlass(Greenhouse g, Vector3 p, Vector3 n)
    {
        if (n.Y < 0.22f || n.Z > 0.62f) return false;
        if (p.Y < g.RearY0 || p.Y > g.RearY1) return false;
        if (p.Z < g.RearZ0 || p.Z > g.RearZ1) return false;
        var t = (p.Z - g.RearZ0) / MathF.Max(0.02f, g.RearZ1 - g.RearZ0);
        var half = g.RearHalfBottom + (g.RearHalfTop - g.RearHalfBottom) * t;
        return MathF.Abs(p.X) < half;
    }

    private static bool OnPillar(Greenhouse g, Vector3 p, Vector3 n, float roofZ)
    {
        if (p.Z < g.BeltZ - 0.01f || p.Z > roofZ + 0.01f) return false;
        if (MathF.Abs(n.X) < 0.28f && MathF.Abs(n.Y) < 0.28f) return false;
        if (MathF.Abs(p.Y - g.SideY0) < 0.034f) return true;
        if (MathF.Abs(p.Y - g.SideY1) < 0.034f) return true;
        if (MathF.Abs(p.Y - g.BPillarY) < 0.030f) return true;
        if (g.CPillarY > g.BPillarY + 0.08f && MathF.Abs(p.Y - g.CPillarY) < 0.028f) return true;
        return false;
    }

    private static bool OnWindowEdge(Greenhouse g, Vector3 p, Vector3 n, float roofZ)
    {
        if (MathF.Abs(n.X) > 0.38f && p.Y > g.SideY0 && p.Y < g.SideY1 && n.Z < 0.55f)
        {
            if (p.Z > g.BeltZ - 0.012f && p.Z < g.BeltZ + 0.022f) return true;
            if (p.Z < roofZ && p.Z > roofZ - 0.050f) return true;
        }
        if (n.Y < -0.18f && p.Y > g.WindshieldY0 - 0.02f && p.Y < g.WindshieldY1 + 0.02f)
        {
            if (MathF.Abs(p.Z - g.WindshieldZ0) < 0.025f || MathF.Abs(p.Z - g.WindshieldZ1) < 0.025f) return true;
        }
        if (n.Y > 0.18f && p.Y > g.RearY0 - 0.02f && p.Y < g.RearY1 + 0.02f)
        {
            if (MathF.Abs(p.Z - g.RearZ0) < 0.025f || MathF.Abs(p.Z - g.RearZ1) < 0.025f) return true;
        }
        return false;
    }

    private static float RoofAt(Greenhouse g, float u)
    {
        var x = Math.Clamp(u, 0f, 1f) * (g.RoofZ.Length - 1);
        var i = Math.Clamp((int)MathF.Floor(x), 0, g.RoofZ.Length - 2);
        var t = x - i;
        return g.RoofZ[i] * (1f - t) + g.RoofZ[i + 1] * t;
    }

    private sealed class Greenhouse
    {
        public float BeltZ;
        public float SideY0;
        public float SideY1;
        public float BPillarY;
        public float CPillarY;
        public float[] RoofZ = [];
        public float WindshieldY0, WindshieldY1, WindshieldZ0, WindshieldZ1, WindshieldHalfBottom, WindshieldHalfTop;
        public float RearY0, RearY1, RearZ0, RearZ1, RearHalfBottom, RearHalfTop;
    }

    private static Greenhouse MeasureGreenhouse(BlueprintFourView views)
    {
        var g = new Greenhouse();
        var halfL = views.Length * 0.5f;
        var side = views.Side;
        g.RoofZ = new float[48];
        for (var i = 0; i < g.RoofZ.Length; i++)
        {
            var u = i / (float)(g.RoofZ.Length - 1);
            g.RoofZ[i] = SilhouetteZ(side, u, views.Height);
        }
        SmoothCurve(g.RoofZ);

        var glassCols = new int[side.Width];
        var glassBottom = new List<float>();
        for (var x = 0; x < side.Width; x++)
        {
            var count = 0;
            var lowest = -1;
            for (var y = 0; y < side.Height; y++)
            {
                if (!IsGlassPixel(side, x, y)) continue;
                if (y > side.Height * 0.62f) continue;
                count++;
                lowest = y;
            }
            glassCols[x] = count;
            if (count >= Math.Max(4, side.Height / 28) && lowest >= 0)
                glassBottom.Add((1f - lowest / (float)Math.Max(1, side.Height - 1)) * views.Height);
        }

        var minRun = Math.Max(6, side.Width / 40);
        var first = -1;
        var last = -1;
        for (var x = 0; x < side.Width; x++)
        {
            if (glassCols[x] < Math.Max(4, side.Height / 28)) continue;
            if (first < 0) first = x;
            last = x;
        }
        if (first < 0 || last - first < minRun)
        {
            first = (int)(side.Width * 0.30f);
            last = (int)(side.Width * 0.78f);
        }

        g.SideY0 = -halfL + first / (float)Math.Max(1, side.Width - 1) * views.Length;
        g.SideY1 = -halfL + last / (float)Math.Max(1, side.Width - 1) * views.Length;
        g.BeltZ = glassBottom.Count > 4 ? Percentile(glassBottom, 0.35f) : views.Height * 0.54f;
        g.BeltZ = Math.Clamp(g.BeltZ, views.Height * 0.46f, views.Height * 0.64f);

        // B pillar is the widest dark gap between the side windows. C pillar is the rear divider when a second gap exists.
        var gaps = new List<(int Start, int End)>();
        var gapStart = -1;
        for (var x = first; x <= last; x++)
        {
            var open = glassCols[x] < Math.Max(3, side.Height / 36);
            if (open && gapStart < 0) gapStart = x;
            if ((!open || x == last) && gapStart >= 0)
            {
                var gapEnd = open ? x : x - 1;
                if (gapEnd - gapStart >= 2) gaps.Add((gapStart, gapEnd));
                gapStart = -1;
            }
        }
        gaps.Sort((a, b) => (b.End - b.Start).CompareTo(a.End - a.Start));
        var bCol = gaps.Count > 0 ? (gaps[0].Start + gaps[0].End) / 2 : (first + last) / 2;
        g.BPillarY = -halfL + bCol / (float)Math.Max(1, side.Width - 1) * views.Length;
        g.CPillarY = g.SideY1;
        if (gaps.Count > 1)
        {
            var rearGap = gaps.Where(gap => (gap.Start + gap.End) / 2 > bCol + side.Width / 16).OrderByDescending(gap => gap.End - gap.Start).FirstOrDefault();
            if (rearGap.End > rearGap.Start)
                g.CPillarY = -halfL + (rearGap.Start + rearGap.End) * 0.5f / Math.Max(1, side.Width - 1) * views.Length;
        }

        MeasurePane(views.Front, views, front: true, g);
        MeasurePane(views.Rear, views, front: false, g);
        g.WindshieldY0 = Math.Min(g.WindshieldY0, g.SideY0 - 0.02f);
        g.WindshieldY1 = g.SideY0 + 0.04f;
        g.RearY0 = g.SideY1 - 0.04f;
        g.RearY1 = Math.Max(g.RearY1, g.SideY1 + 0.02f);
        g.WindshieldZ0 = Math.Max(g.WindshieldZ0, g.BeltZ - 0.02f);
        g.RearZ0 = Math.Max(g.RearZ0, g.BeltZ - 0.02f);
        g.WindshieldZ1 = Math.Min(g.WindshieldZ1, RoofAt(g, 0.28f) - 0.03f);
        g.RearZ1 = Math.Min(g.RearZ1, RoofAt(g, 0.78f) - 0.03f);
        if (g.SideY0 < g.WindshieldY1)
            g.SideY0 = g.WindshieldY1;
        return g;
    }

    private static void FitGreenhouseToHull(EditableMesh hull, BlueprintFourView views, Greenhouse g)
    {
        FitWindshieldFromSide(views, g);
        FitRearFromSide(views, g);
        if (g.SideY0 < g.WindshieldY1)
            g.SideY0 = g.WindshieldY1;
        if (g.SideY1 > g.RearY0)
            g.SideY1 = g.RearY0;
        _ = hull;
    }

    private static void FitWindshieldFromSide(BlueprintFourView views, Greenhouse g)
    {
        var z = SideSilhouette(views);
        var hood = MedianRange(z, 0.12f, 0.24f);
        var roof = MaxRange(z, 0.45f, 0.68f);
        var cowl = 0.28f;
        for (var i = 1; i < z.Length; i++)
        {
            var u = i / (float)(z.Length - 1);
            if (u < 0.18f || u > 0.42f) continue;
            if (z[i] > hood + 0.05f && z[i] > z[i - 1] + 0.012f)
            {
                cowl = Math.Max(0.20f, (i - 1) / (float)(z.Length - 1));
                break;
            }
        }
        var header = 0.50f;
        for (var i = 0; i < z.Length; i++)
        {
            var u = i / (float)(z.Length - 1);
            if (u <= cowl + 0.06f) continue;
            if (z[i] >= roof - 0.035f)
            {
                header = u;
                break;
            }
        }
        var halfL = views.Length * 0.5f;
        g.WindshieldY0 = -halfL + cowl * views.Length;
        g.WindshieldY1 = -halfL + header * views.Length;
        g.WindshieldZ0 = hood;
        g.WindshieldZ1 = Math.Min(roof - 0.02f, SampleCurve(z, header));
    }

    private static void FitRearFromSide(BlueprintFourView views, Greenhouse g)
    {
        var z = SideSilhouette(views);
        var roof = MaxRange(z, 0.45f, 0.68f);
        var header = 0.72f;
        for (var i = z.Length - 1; i >= 0; i--)
        {
            var u = i / (float)(z.Length - 1);
            if (u < 0.55f) break;
            if (z[i] >= roof - 0.04f)
            {
                header = u;
                break;
            }
        }
        var deck = header;
        for (var i = (int)(header * (z.Length - 1)) + 1; i < z.Length; i++)
        {
            var u = i / (float)(z.Length - 1);
            if (z[i] < roof - 0.10f)
            {
                deck = u;
                break;
            }
        }
        var halfL = views.Length * 0.5f;
        g.RearY0 = -halfL + header * views.Length;
        g.RearY1 = -halfL + Math.Min(0.92f, deck + 0.02f) * views.Length;
        g.RearZ1 = roof - 0.02f;
        g.RearZ0 = Math.Max(g.BeltZ, SampleCurve(z, deck) );
    }

    private static float[] SideSilhouette(BlueprintFourView views)
    {
        var z = new float[48];
        for (var i = 0; i < z.Length; i++)
            z[i] = SilhouetteZ(views.Side, i / (float)(z.Length - 1), views.Height);
        SmoothCurve(z);
        return z;
    }

    private static float MedianRange(float[] z, float u0, float u1)
    {
        var vals = new List<float>();
        for (var i = 0; i < z.Length; i++)
        {
            var u = i / (float)(z.Length - 1);
            if (u >= u0 && u <= u1) vals.Add(z[i]);
        }
        vals.Sort();
        return vals.Count == 0 ? 0.9f : vals[vals.Count / 2];
    }

    private static float MaxRange(float[] z, float u0, float u1)
    {
        var best = 0f;
        for (var i = 0; i < z.Length; i++)
        {
            var u = i / (float)(z.Length - 1);
            if (u >= u0 && u <= u1) best = Math.Max(best, z[i]);
        }
        return best;
    }

    private static float SampleCurve(float[] z, float u)
    {
        var x = Math.Clamp(u, 0f, 1f) * (z.Length - 1);
        var i = Math.Clamp((int)MathF.Floor(x), 0, z.Length - 2);
        var t = x - i;
        return z[i] * (1f - t) + z[i + 1] * t;
    }

    private static void FitNoseSpan(EditableMesh hull, Greenhouse g, bool front)
    {
        var z0 = front ? g.WindshieldZ0 : g.RearZ0;
        var z1 = front ? g.WindshieldZ1 : g.RearZ1;
        var half = front ? g.WindshieldHalfBottom : g.RearHalfBottom;
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        var count = 0;
        foreach (var v in hull.Vertices)
        {
            var facing = front ? v.Normal.Y < -0.18f : v.Normal.Y > 0.18f;
            if (!facing || v.Normal.Z > 0.62f) continue;
            var p = v.Position;
            if (p.Z < z0 - 0.02f || p.Z > z1 + 0.02f) continue;
            if (MathF.Abs(p.X) > half + 0.04f) continue;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
            count++;
        }
        if (count < 12 || maxY - minY < 0.08f) return;
        if (front)
        {
            g.WindshieldY0 = minY;
            g.WindshieldY1 = maxY;
        }
        else
        {
            g.RearY0 = minY;
            g.RearY1 = maxY;
        }
    }

    private static void AppendMesh(EditableMesh target, EditableMesh src)
    {
        if (src.Faces.Count == 0) return;
        var start = target.Vertices.Count;
        foreach (var v in src.Vertices) target.Vertices.Add(v.Clone());
        foreach (var f in src.Faces) target.AddFace(f.Indices.Select(i => i + start));
        target.RecalculateAll();
    }

    private static EditableMesh BuildSmoothGlass(EditableMesh hull, BlueprintFourView views, Greenhouse g)
    {
        var glass = new EditableMesh();
        AddNosePane(glass, hull, g, front: true);
        AddNosePane(glass, hull, g, front: false);
        foreach (var sign in new[] { -1f, 1f })
        {
            AddSidePane(glass, hull, views, g, sign, g.SideY0 + 0.10f, g.BPillarY - 0.034f);
            var rearEnd = g.CPillarY > g.BPillarY + 0.10f ? g.CPillarY - 0.032f : g.SideY1 - 0.05f;
            AddSidePane(glass, hull, views, g, sign, g.BPillarY + 0.034f, rearEnd);
            if (g.CPillarY > g.BPillarY + 0.10f)
                AddSidePane(glass, hull, views, g, sign, g.CPillarY + 0.032f, g.SideY1 - 0.05f);
        }
        if (glass.Faces.Count > 0) glass.RecalculateAll();
        return glass;
    }

    private static void AppendWindowTrim(EditableMesh trim, EditableMesh hull, BlueprintFourView views, Greenhouse g)
    {
        AddNoseBorder(trim, hull, g, front: true);
        AddNoseBorder(trim, hull, g, front: false);
        foreach (var sign in new[] { -1f, 1f })
        {
            AddSideBorder(trim, hull, views, g, sign, g.SideY0 + 0.10f, g.BPillarY - 0.034f);
            var rearEnd = g.CPillarY > g.BPillarY + 0.10f ? g.CPillarY - 0.032f : g.SideY1 - 0.05f;
            AddSideBorder(trim, hull, views, g, sign, g.BPillarY + 0.034f, rearEnd);
            if (g.CPillarY > g.BPillarY + 0.10f)
                AddSideBorder(trim, hull, views, g, sign, g.CPillarY + 0.032f, g.SideY1 - 0.05f);
            AddPillarStrip(trim, hull, views, g, sign, g.SideY0);
            AddPillarStrip(trim, hull, views, g, sign, g.BPillarY);
            if (g.CPillarY > g.BPillarY + 0.10f)
                AddPillarStrip(trim, hull, views, g, sign, g.CPillarY);
            AddPillarStrip(trim, hull, views, g, sign, g.SideY1);
        }
        if (trim.Faces.Count > 0) trim.RecalculateAll();
    }

    private static void AddNosePane(EditableMesh glass, EditableMesh hull, Greenhouse g, bool front)
    {
        const int cols = 14;
        const int rows = 8;
        var y0 = front ? g.WindshieldY0 : g.RearY0;
        var y1 = front ? g.WindshieldY1 : g.RearY1;
        if (y1 < y0 + 0.08f) return;
        var ids = new int[rows + 1, cols + 1];
        for (var r = 0; r <= rows; r++)
        {
            var t = r / (float)rows;
            var y = y0 + (y1 - y0) * t;
            var half = front
                ? g.WindshieldHalfBottom + (g.WindshieldHalfTop - g.WindshieldHalfBottom) * t
                : g.RearHalfBottom + (g.RearHalfTop - g.RearHalfBottom) * t;
            half = Math.Max(0.12f, half * 0.92f);
            for (var c = 0; c <= cols; c++)
            {
                var x = -half + 2f * half * (c / (float)cols);
                var z = SampleUpperZ(hull, x, y) + 0.006f;
                ids[r, c] = glass.AddVertex(new Vector3(x, y, z));
            }
        }
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            glass.AddFace(ids[r, c], ids[r, c + 1], ids[r + 1, c + 1], ids[r + 1, c]);
    }

    private static float SampleUpperZ(EditableMesh hull, float x, float y)
    {
        var best = float.NegativeInfinity;
        foreach (var v in hull.Vertices)
        {
            var p = v.Position;
            if (MathF.Abs(p.X - x) > 0.07f || MathF.Abs(p.Y - y) > 0.05f) continue;
            if (p.Z > best) best = p.Z;
        }
        return float.IsNegativeInfinity(best) ? 1f : best;
    }

    private static void AddSidePane(EditableMesh glass, EditableMesh hull, BlueprintFourView views, Greenhouse g, float sign, float y0, float y1)
    {
        if (y1 < y0 + 0.08f) return;
        const int cols = 10;
        const int rows = 6;
        var ids = new int[rows + 1, cols + 1];
        var halfL = views.Length * 0.5f;
        var flank = new float[cols + 1];
        for (var c = 0; c <= cols; c++)
        {
            var y = y0 + (y1 - y0) * (c / (float)cols);
            var u = Math.Clamp((y + halfL) / Math.Max(0.01f, views.Length), 0f, 1f);
            var zMid = (g.BeltZ + RoofAt(g, u)) * 0.5f;
            flank[c] = SampleFlankX(hull, sign, y, zMid);
        }
        for (var c = 1; c <= cols; c++)
        {
            if (MathF.Abs(flank[c] - flank[c - 1]) > 0.045f)
                flank[c] = flank[c - 1];
        }
        for (var c = 0; c <= cols; c++)
        {
            var y = y0 + (y1 - y0) * (c / (float)cols);
            var u = Math.Clamp((y + halfL) / Math.Max(0.01f, views.Length), 0f, 1f);
            var zBot = g.BeltZ + 0.028f;
            var zTop = Math.Max(zBot + 0.06f, RoofAt(g, u) - 0.055f);
            var x = flank[c] + sign * 0.008f;
            for (var r = 0; r <= rows; r++)
            {
                var z = zBot + (zTop - zBot) * (r / (float)rows);
                ids[r, c] = glass.AddVertex(new Vector3(x, y, z));
            }
        }
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            glass.AddFace(ids[r, c], ids[r + 1, c], ids[r + 1, c + 1], ids[r, c + 1]);
    }

    private static void AddNoseBorder(EditableMesh trim, EditableMesh hull, Greenhouse g, bool front)
    {
        var y0 = front ? g.WindshieldY0 : g.RearY0;
        var y1 = front ? g.WindshieldY1 : g.RearY1;
        var halfB = (front ? g.WindshieldHalfBottom : g.RearHalfBottom) * 0.98f;
        var halfT = (front ? g.WindshieldHalfTop : g.RearHalfTop) * 0.98f;
        AddNoseStrip(trim, hull, y0, y0 + 0.018f, halfB, halfB);
        AddNoseStrip(trim, hull, y1 - 0.018f, y1, halfT, halfT);
    }

    private static EditableMesh BuildCarbonRoof(EditableMesh hull, BlueprintFourView views)
    {
        var roof = new EditableMesh();
        var halfL = views.Length * 0.5f;
        var y0 = -halfL + views.Length * 0.44f;
        var y1 = -halfL + views.Length * 0.64f;
        var halfW = views.Width * 0.24f;
        const int cols = 8;
        const int rows = 10;
        var ids = new int[rows + 1, cols + 1];
        for (var r = 0; r <= rows; r++)
        {
            var y = y0 + (y1 - y0) * (r / (float)rows);
            for (var c = 0; c <= cols; c++)
            {
                var x = -halfW + 2f * halfW * (c / (float)cols);
                var z = SampleRoofZ(hull, x, y) + 0.006f;
                ids[r, c] = roof.AddVertex(new Vector3(x, y, z));
            }
        }
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            roof.AddFace(ids[r, c], ids[r, c + 1], ids[r + 1, c + 1], ids[r + 1, c]);
        roof.RecalculateAll();
        return roof;
    }

    private static float SampleRoofZ(EditableMesh hull, float x, float y)
    {
        var best = float.NegativeInfinity;
        foreach (var v in hull.Vertices)
        {
            var p = v.Position;
            if (v.Normal.Z < 0.45f) continue;
            if (MathF.Abs(p.X - x) > 0.07f || MathF.Abs(p.Y - y) > 0.07f) continue;
            if (p.Z > best) best = p.Z;
        }
        return float.IsNegativeInfinity(best) ? 1.2f : best;
    }

    private static void AddNoseStrip(EditableMesh trim, EditableMesh hull, float y0, float y1, float half0, float half1)
    {
        const int cols = 12;
        var ids = new int[2, cols + 1];
        for (var r = 0; r < 2; r++)
        {
            var y = r == 0 ? y0 : y1;
            var half = r == 0 ? half0 : half1;
            for (var c = 0; c <= cols; c++)
            {
                var x = -half + 2f * half * (c / (float)cols);
                var z = SampleUpperZ(hull, x, y) + 0.004f;
                ids[r, c] = trim.AddVertex(new Vector3(x, y, z));
            }
        }
        for (var c = 0; c < cols; c++)
            trim.AddFace(ids[0, c], ids[0, c + 1], ids[1, c + 1], ids[1, c]);
    }

    private static void AddNosePost(EditableMesh trim, EditableMesh hull, bool front, float side, float z0, float z1, float halfB, float halfT)
    {
        const int rows = 6;
        var ids = new int[rows + 1, 2];
        for (var r = 0; r <= rows; r++)
        {
            var t = r / (float)rows;
            var z = z0 + (z1 - z0) * t;
            var half = halfB + (halfT - halfB) * t;
            for (var c = 0; c < 2; c++)
            {
                var x = side * (half + (c == 0 ? 0f : 0.016f));
                var y = SampleNoseY(hull, x, z, front) + (front ? -0.005f : 0.005f);
                ids[r, c] = trim.AddVertex(new Vector3(x, y, z));
            }
        }
        for (var r = 0; r < rows; r++)
            trim.AddFace(ids[r, 0], ids[r, 1], ids[r + 1, 1], ids[r + 1, 0]);
    }

    private static void AddSideBorder(EditableMesh trim, EditableMesh hull, BlueprintFourView views, Greenhouse g, float sign, float y0, float y1)
    {
        if (y1 < y0 + 0.08f) return;
        AddSideRail(trim, hull, views, g, sign, y0, y1, belt: true);
        AddSideRail(trim, hull, views, g, sign, y0, y1, belt: false);
    }

    private static void AddSideRail(EditableMesh trim, EditableMesh hull, BlueprintFourView views, Greenhouse g, float sign, float y0, float y1, bool belt)
    {
        const int cols = 10;
        var halfL = views.Length * 0.5f;
        var ids = new int[2, cols + 1];
        for (var c = 0; c <= cols; c++)
        {
            var y = y0 + (y1 - y0) * (c / (float)cols);
            var u = Math.Clamp((y + halfL) / Math.Max(0.01f, views.Length), 0f, 1f);
            var zEdge = belt ? g.BeltZ + 0.010f : RoofAt(g, u) - 0.040f;
            for (var r = 0; r < 2; r++)
            {
                var z = zEdge + (r == 0 ? -0.010f : 0.010f);
                var x = SampleFlankX(hull, sign, y, g.BeltZ + 0.08f) + sign * 0.005f;
                ids[r, c] = trim.AddVertex(new Vector3(x, y, z));
            }
        }
        for (var c = 0; c < cols; c++)
            trim.AddFace(ids[0, c], ids[1, c], ids[1, c + 1], ids[0, c + 1]);
    }

    private static void AddPillarStrip(EditableMesh trim, EditableMesh hull, BlueprintFourView views, Greenhouse g, float sign, float y)
    {
        const int rows = 6;
        var halfL = views.Length * 0.5f;
        var u = Math.Clamp((y + halfL) / Math.Max(0.01f, views.Length), 0f, 1f);
        var z0 = g.BeltZ + 0.01f;
        var z1 = Math.Max(z0 + 0.06f, RoofAt(g, u) - 0.02f);
        var ids = new int[rows + 1, 2];
        for (var r = 0; r <= rows; r++)
        {
            var z = z0 + (z1 - z0) * (r / (float)rows);
            for (var c = 0; c < 2; c++)
            {
                var yy = y + (c == 0 ? -0.014f : 0.014f);
                var x = SampleFlankX(hull, sign, y, (z0 + z1) * 0.5f) + sign * 0.005f;
                ids[r, c] = trim.AddVertex(new Vector3(x, yy, z));
            }
        }
        for (var r = 0; r < rows; r++)
            trim.AddFace(ids[r, 0], ids[r, 1], ids[r + 1, 1], ids[r + 1, 0]);
    }

    private static float ClampPaneY(float y, Greenhouse g, bool front)
    {
        if (front)
            return Math.Clamp(y, g.WindshieldY0 - 0.02f, g.WindshieldY1 + 0.06f);
        return Math.Clamp(y, g.RearY0 - 0.06f, g.RearY1 + 0.02f);
    }

    private static float SampleNoseY(EditableMesh hull, float x, float z, bool front)
    {
        // Match the greenhouse face at this height. Do not take the most forward Y:
        // the hood sits lower and further forward, and a wide search snaps the pane onto it.
        var bestY = front ? -1f : 1f;
        var bestScore = float.PositiveInfinity;
        var found = false;
        foreach (var v in hull.Vertices)
        {
            var facing = front ? v.Normal.Y < -0.16f : v.Normal.Y > 0.16f;
            if (!facing || v.Normal.Z > 0.62f) continue;
            var p = v.Position;
            var dx = MathF.Abs(p.X - x);
            var dz = MathF.Abs(p.Z - z);
            if (dx > 0.10f || dz > 0.05f) continue;
            var score = dx * dx + dz * dz * 2f;
            if (score < bestScore)
            {
                bestScore = score;
                bestY = p.Y;
                found = true;
            }
        }
        if (found) return bestY;
        foreach (var v in hull.Vertices)
        {
            var facing = front ? v.Normal.Y < -0.10f : v.Normal.Y > 0.10f;
            if (!facing || v.Normal.Z > 0.70f) continue;
            var p = v.Position;
            var dx = MathF.Abs(p.X - x);
            var dz = MathF.Abs(p.Z - z);
            if (dx > 0.16f || dz > 0.10f) continue;
            var score = dx * dx + dz * dz;
            if (score < bestScore)
            {
                bestScore = score;
                bestY = p.Y;
                found = true;
            }
        }
        return found ? bestY : (front ? -1f : 1f);
    }

    private static float SampleFlankX(EditableMesh hull, float sign, float y, float z)
    {
        var best = 0f;
        var found = false;
        foreach (var v in hull.Vertices)
        {
            var p = v.Position;
            if (sign * p.X < 0.04f) continue;
            if (sign * v.Normal.X < 0.25f) continue;
            if (MathF.Abs(p.Y - y) > 0.06f || MathF.Abs(p.Z - z) > 0.06f) continue;
            if (!found || sign * p.X > sign * best)
            {
                best = p.X;
                found = true;
            }
        }
        return found ? best : sign * 0.7f;
    }

    private static void MeasurePane(BlueprintAlignedView view, BlueprintFourView views, bool front, Greenhouse g)
    {
        var minX = view.Width;
        var maxX = 0;
        var minY = view.Height;
        var maxY = 0;
        var count = 0;
        for (var y = 0; y < view.Height; y++)
        for (var x = 0; x < view.Width; x++)
        {
            if (!IsGlassPixel(view, x, y) || y > view.Height * 0.58f) continue;
            count++;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        var zTop = count > 30 ? (1f - minY / (float)Math.Max(1, view.Height - 1)) * views.Height : views.Height * 0.90f;
        var zBot = count > 30 ? (1f - maxY / (float)Math.Max(1, view.Height - 1)) * views.Height : views.Height * 0.62f;
        zBot = Math.Clamp(zBot, views.Height * 0.52f, views.Height * 0.74f);
        zTop = Math.Clamp(Math.Max(zTop, zBot + 0.08f), views.Height * 0.70f, views.Height * 0.98f);
        var half = count > 30 ? Math.Clamp((maxX - minX) / (float)Math.Max(1, view.Width - 1) * views.Width * 0.46f, views.Width * 0.22f, views.Width * 0.42f) : views.Width * 0.32f;
        var yOuter = front ? -views.Length * 0.5f + views.Length * 0.16f : views.Length * 0.5f - views.Length * 0.10f;
        var yInner = front ? -views.Length * 0.5f + views.Length * 0.36f : views.Length * 0.5f - views.Length * 0.28f;
        if (front)
        {
            g.WindshieldY0 = Math.Min(yOuter, yInner);
            g.WindshieldY1 = Math.Max(yOuter, yInner);
            g.WindshieldZ0 = zBot;
            g.WindshieldZ1 = zTop;
            g.WindshieldHalfBottom = half;
            g.WindshieldHalfTop = half * 0.86f;
        }
        else
        {
            g.RearY0 = Math.Min(yOuter, yInner);
            g.RearY1 = Math.Max(yOuter, yInner);
            g.RearZ0 = zBot;
            g.RearZ1 = zTop;
            g.RearHalfBottom = half * 0.92f;
            g.RearHalfTop = half * 0.78f;
        }
    }

    private static bool IsGlassPixel(BlueprintAlignedView view, int x, int y)
    {
        var i = y * view.Width + x;
        if (!view.Mask[i]) return false;
        var r = view.Rgb[i * 3] / 255f;
        var g = view.Rgb[i * 3 + 1] / 255f;
        var b = view.Rgb[i * 3 + 2] / 255f;
        var bri = (r + g + b) / 3f;
        var max = MathF.Max(r, MathF.Max(g, b));
        var min = MathF.Min(r, MathF.Min(g, b));
        var sat = max <= 1e-4f ? 0f : (max - min) / max;
        return bri > 0.62f && sat < 0.26f;
    }

    private static float SilhouetteZ(BlueprintAlignedView side, float u, float height)
    {
        var x = Math.Clamp((int)MathF.Round(u * (side.Width - 1)), 0, side.Width - 1);
        for (var y = 0; y < side.Height; y++)
        {
            if (!side.Mask[y * side.Width + x]) continue;
            return (1f - y / (float)Math.Max(1, side.Height - 1)) * height;
        }
        return height * 0.7f;
    }

    private static void SmoothCurve(float[] curve)
    {
        var copy = (float[])curve.Clone();
        for (var i = 1; i < curve.Length - 1; i++)
            curve[i] = copy[i - 1] * 0.25f + copy[i] * 0.5f + copy[i + 1] * 0.25f;
    }

    private static float Percentile(List<float> values, float t)
    {
        values.Sort();
        var i = Math.Clamp((int)MathF.Round((values.Count - 1) * t), 0, values.Count - 1);
        return values[i];
    }

    /// <summary>Large bright low-saturation openings. Isolated watermark rings and lamp dots are dropped.</summary>
    private static bool[] BuildGlassMask(BlueprintAlignedView view)
    {
        var w = view.Width;
        var h = view.Height;
        var cand = new bool[w * h];
        for (var i = 0; i < cand.Length; i++)
        {
            if (!view.Mask[i]) continue;
            var r = view.Rgb[i * 3] / 255f;
            var g = view.Rgb[i * 3 + 1] / 255f;
            var b = view.Rgb[i * 3 + 2] / 255f;
            var bri = (r + g + b) / 3f;
            var max = MathF.Max(r, MathF.Max(g, b));
            var min = MathF.Min(r, MathF.Min(g, b));
            var sat = max <= 1e-4f ? 0f : (max - min) / max;
            cand[i] = bri > 0.58f && sat < 0.28f;
        }

        var keep = new bool[cand.Length];
        var seen = new bool[cand.Length];
        var qx = new int[cand.Length];
        var qy = new int[cand.Length];
        var cells = new int[cand.Length];
        var minCount = Math.Max(90, w * h / 80);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var start = y * w + x;
            if (!cand[start] || seen[start]) continue;
            var head = 0;
            var tail = 0;
            qx[tail] = x;
            qy[tail] = y;
            tail++;
            seen[start] = true;
            var count = 0;
            var sumY = 0;
            var minY = y;
            var maxY = y;
            while (head < tail)
            {
                var cx = qx[head];
                var cy = qy[head];
                head++;
                cells[count++] = cy * w + cx;
                sumY += cy;
                if (cy < minY) minY = cy;
                if (cy > maxY) maxY = cy;
                for (var oy = -1; oy <= 1; oy++)
                for (var ox = -1; ox <= 1; ox++)
                {
                    if (ox == 0 && oy == 0) continue;
                    var nx = cx + ox;
                    var ny = cy + oy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    var ni = ny * w + nx;
                    if (!cand[ni] || seen[ni]) continue;
                    seen[ni] = true;
                    qx[tail] = nx;
                    qy[tail] = ny;
                    tail++;
                }
            }
            var centroidV = (sumY / (float)Math.Max(1, count)) / Math.Max(1, h - 1);
            var tall = maxY - minY >= Math.Max(6, h / 18);
            if (count < minCount || centroidV > 0.64f || !tall) continue;
            for (var i = 0; i < count; i++) keep[cells[i]] = true;
        }

        // Close one-pixel gaps along the window edge without growing onto the doors.
        var grown = (bool[])keep.Clone();
        for (var y = 1; y < h - 1; y++)
        for (var x = 1; x < w - 1; x++)
        {
            var i = y * w + x;
            if (keep[i] || !view.Mask[i]) continue;
            if (keep[i - 1] || keep[i + 1] || keep[i - w] || keep[i + w])
                grown[i] = true;
        }
        return grown;
    }

    private static bool SampleMask(bool[] mask, BlueprintAlignedView view, float u, float v)
    {
        var x = Math.Clamp((int)MathF.Round(Math.Clamp(u, 0f, 1f) * (view.Width - 1)), 0, view.Width - 1);
        var y = Math.Clamp((int)MathF.Round(Math.Clamp(v, 0f, 1f) * (view.Height - 1)), 0, view.Height - 1);
        return mask[y * view.Width + x];
    }

    private static bool NearMask(bool[] mask, BlueprintAlignedView view, float u, float v, int radius)
    {
        var cx = Math.Clamp((int)MathF.Round(Math.Clamp(u, 0f, 1f) * (view.Width - 1)), 0, view.Width - 1);
        var cy = Math.Clamp((int)MathF.Round(Math.Clamp(v, 0f, 1f) * (view.Height - 1)), 0, view.Height - 1);
        for (var oy = -radius; oy <= radius; oy++)
        for (var ox = -radius; ox <= radius; ox++)
        {
            var x = cx + ox;
            var y = cy + oy;
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            if (mask[y * view.Width + x]) return true;
        }
        return false;
    }

    private static BlueprintDetail ToDetail(string path, BlueprintFourView views)
    {
        var heightClass = views.Height > 1.62f ? "SUV" : "Sedan";
        return new BlueprintDetail
        {
            SourcePath = path,
            BodyClass = heightClass,
            Length = views.Length,
            Width = views.Width,
            Height = views.Height,
            WheelRadius = views.WheelRadius,
            WheelWidth = views.WheelWidth,
            FrontAxleT = views.FrontAxleU,
            RearAxleT = views.RearAxleU,
            PaintHex = views.PaintHex,
            ThreeBox = views.Height < 1.62f,
            GroundClearance = Math.Max(0.08f, views.Height * 0.08f)
        };
    }

    private static float SampleSdf(BlueprintAlignedView view, float u, float v)
    {
        var x = Math.Clamp(u, 0f, 1f) * (view.Width - 1);
        var y = Math.Clamp(v, 0f, 1f) * (view.Height - 1);
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var x1 = Math.Min(view.Width - 1, x0 + 1);
        var y1 = Math.Min(view.Height - 1, y0 + 1);
        var tx = x - x0;
        var ty = y - y0;
        float At(int px, int py) => view.Sdf[py * view.Width + px];
        var a = At(x0, y0) * (1 - tx) + At(x1, y0) * tx;
        var b = At(x0, y1) * (1 - tx) + At(x1, y1) * tx;
        var pxSdf = a * (1 - ty) + b * ty;
        // Outside the cropped view, stay outside the car.
        if (u < 0f || u > 1f || v < 0f || v > 1f)
            pxSdf = MathF.Max(pxSdf, 1f);
        return pxSdf;
    }

    private static Vector3 SampleNeighborhood(BlueprintAlignedView view, float u, float v)
    {
        var cx = Math.Clamp((int)MathF.Round(Math.Clamp(u, 0f, 1f) * (view.Width - 1)), 0, view.Width - 1);
        var cy = Math.Clamp((int)MathF.Round(Math.Clamp(v, 0f, 1f) * (view.Height - 1)), 0, view.Height - 1);
        var sum = Vector3.Zero;
        var n = 0;
        for (var oy = -2; oy <= 2; oy++)
        for (var ox = -2; ox <= 2; ox++)
        {
            var x = cx + ox;
            var y = cy + oy;
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            if (!view.Mask[y * view.Width + x]) continue;
            var i = (y * view.Width + x) * 3;
            sum += new Vector3(view.Rgb[i] / 255f, view.Rgb[i + 1] / 255f, view.Rgb[i + 2] / 255f);
            n++;
        }
        return n > 0 ? sum / n : SampleRgb(view, u, v);
    }

    private static Vector3 SampleRgb(BlueprintAlignedView view, float u, float v)
    {
        var x = Math.Clamp((int)MathF.Round(Math.Clamp(u, 0f, 1f) * (view.Width - 1)), 0, view.Width - 1);
        var y = Math.Clamp((int)MathF.Round(Math.Clamp(v, 0f, 1f) * (view.Height - 1)), 0, view.Height - 1);
        if (!view.Mask[y * view.Width + x])
        {
            for (var radius = 1; radius <= 5; radius++)
            for (var oy = -radius; oy <= radius; oy++)
            for (var ox = -radius; ox <= radius; ox++)
            {
                var nx = x + ox;
                var ny = y + oy;
                if ((uint)nx >= (uint)view.Width || (uint)ny >= (uint)view.Height) continue;
                if (!view.Mask[ny * view.Width + nx]) continue;
                var ni = (ny * view.Width + nx) * 3;
                return new Vector3(view.Rgb[ni] / 255f, view.Rgb[ni + 1] / 255f, view.Rgb[ni + 2] / 255f);
            }
        }
        var i = (y * view.Width + x) * 3;
        return new Vector3(view.Rgb[i] / 255f, view.Rgb[i + 1] / 255f, view.Rgb[i + 2] / 255f);
    }

    private static Vector3 ParsePaint(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length < 7) return new Vector3(0.3f, 0.4f, 0.55f);
        var r = Convert.ToInt32(hex.Substring(1, 2), 16) / 255f;
        var g = Convert.ToInt32(hex.Substring(3, 2), 16) / 255f;
        var b = Convert.ToInt32(hex.Substring(5, 2), 16) / 255f;
        return new Vector3(r, g, b);
    }

    private static float SmoothMax(float a, float b, float k)
    {
        var h = MathF.Max(k - MathF.Abs(a - b), 0f) / k;
        return MathF.Max(a, b) + h * h * k * 0.25f;
    }

    private static float SmoothStep(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / Math.Max(1e-5f, b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
