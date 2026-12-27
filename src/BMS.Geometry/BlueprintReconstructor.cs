// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public sealed class ReconstructionStation
{
    public float Station { get; set; }
    public float RoofZ { get; set; }
    public float FloorZ { get; set; }
    public float HalfWidth { get; set; }
}

public sealed class ReconstructionHeight
{
    public float Height01 { get; set; }
    public float HalfWidth { get; set; }
}

public sealed class ReconstructionWheel
{
    public float CenterY { get; set; }
    public float CenterZ { get; set; }
    public float Radius { get; set; }
}

public sealed class ReconstructionRequest
{
    public float Length { get; set; } = 4.6f;
    public float Width { get; set; } = 1.8f;
    public float Height { get; set; } = 1.45f;
    public float Wheelbase { get; set; } = 2.65f;
    public float Track { get; set; } = 1.54f;
    public List<ReconstructionStation> Side { get; set; } = new();
    public List<ReconstructionStation> Top { get; set; } = new();
    public List<ReconstructionHeight> Front { get; set; } = new();
    public List<ReconstructionHeight> Rear { get; set; } = new();
    public ReconstructionWheel FrontWheel { get; set; } = new();
    public ReconstructionWheel RearWheel { get; set; } = new();
}

public sealed class ReconstructedPart
{
    public string Name { get; set; } = "Part";
    public string Category { get; set; } = "Unclassified";
    public string Side { get; set; } = "Center";
    public EditableMesh Mesh { get; set; } = new();
    public string Color { get; set; } = "";
}

/// <summary>
/// Builds an editable body from measured blueprint silhouettes.
/// Cross-sections are lofted from the side roof/floor, top width, and front/rear tumblehome.
/// </summary>
public static class BlueprintReconstructor
{
    public static EditableMesh ReconstructBody(ReconstructionRequest request)
    {
        if (request.Side.Count < 4)
            throw new InvalidOperationException("Side silhouette needs at least four stations.");

        var length = Math.Clamp(request.Length, 1.5f, 12f);
        var width = Math.Clamp(request.Width, 0.8f, 3.2f);
        var height = Math.Clamp(request.Height, 0.6f, 3.5f);
        var stations = request.Side.OrderBy(s => s.Station).ToList();
        var mesh = new EditableMesh();
        var rings = new List<int[]>();
        const int ring = 12;

        foreach (var station in stations)
        {
            var y = -length * 0.5f + station.Station * length;
            var roof = Math.Clamp(station.RoofZ, 0.2f, height);
            var floor = Math.Clamp(station.FloorZ, 0.04f, roof - 0.08f);
            var half = HalfWidthAt(request, station.Station, width);
            var belt = floor + (roof - floor) * 0.48f;
            var tumbleRoof = half * Tumblehome(request, station.Station, 0.92f);
            var tumbleBelt = half * Tumblehome(request, station.Station, 0.55f);
            var loop = BuildRing(y, half, tumbleBelt, tumbleRoof, floor, belt, roof);
            var ids = new int[ring];
            for (var i = 0; i < ring; i++)
                ids[i] = mesh.AddVertex(loop[i]);
            rings.Add(ids);
        }

        for (var s = 0; s < rings.Count - 1; s++)
        {
            for (var i = 0; i < ring; i++)
            {
                var j = (i + 1) % ring;
                mesh.AddFace(rings[s][i], rings[s][j], rings[s + 1][j], rings[s + 1][i]);
            }
        }
        mesh.AddFace(rings[0].Reverse());
        mesh.AddFace(rings[^1]);
        mesh.OrientOutward();
        mesh.RecalculateAll();
        return mesh;
    }

    public static EditableMesh CutArches(EditableMesh body, ReconstructionRequest request)
    {
        var cut = body;
        foreach (var wheel in new[] { request.FrontWheel, request.RearWheel })
        {
            if (wheel.Radius < 0.08f) continue;
            var radius = wheel.Radius * 1.08f;
            var z = wheel.CenterZ > 0.05f ? wheel.CenterZ : wheel.Radius;
            cut = MeshCutter.CutWheelArch(cut, wheel.CenterY, z, radius, MathF.Max(request.Width, 0.6f) + 0.25f);
        }
        return cut;
    }

    public static EditableMesh BuildWheel(float radius, float tireWidth)
    {
        radius = Math.Clamp(radius, 0.14f, 0.6f);
        tireWidth = Math.Clamp(tireWidth, 0.12f, 0.42f);
        var mesh = new EditableMesh();
        const int segments = 20;
        var half = tireWidth * 0.5f;
        var rim = radius * 0.62f;
        var outerL = new int[segments];
        var outerR = new int[segments];
        var innerL = new int[segments];
        var innerR = new int[segments];
        for (var i = 0; i < segments; i++)
        {
            var a = i * MathF.Tau / segments;
            var y = MathF.Cos(a);
            var z = MathF.Sin(a);
            outerL[i] = mesh.AddVertex(new Vector3(-half, y * radius, z * radius + radius));
            outerR[i] = mesh.AddVertex(new Vector3(half, y * radius, z * radius + radius));
            innerL[i] = mesh.AddVertex(new Vector3(-half * 0.72f, y * rim, z * rim + radius));
            innerR[i] = mesh.AddVertex(new Vector3(half * 0.72f, y * rim, z * rim + radius));
        }
        for (var i = 0; i < segments; i++)
        {
            var j = (i + 1) % segments;
            mesh.AddFace(outerL[i], outerL[j], outerR[j], outerR[i]);
            mesh.AddFace(innerL[j], innerL[i], innerR[i], innerR[j]);
            mesh.AddFace(outerL[j], outerL[i], innerL[i], innerL[j]);
            mesh.AddFace(outerR[i], outerR[j], innerR[j], innerR[i]);
        }
        mesh.OrientOutward();
        mesh.RecalculateAll();
        return mesh;
    }

    public static EditableMesh Panel(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var mesh = new EditableMesh();
        mesh.AddVertex(a);
        mesh.AddVertex(b);
        mesh.AddVertex(c);
        mesh.AddVertex(d);
        mesh.AddFace(0, 1, 2, 3);
        mesh.RecalculateAll();
        return mesh;
    }

    public static EditableMesh ExtractFaces(EditableMesh source, Func<Vector3, bool> keep, bool removeFromSource)
    {
        var mesh = new EditableMesh();
        var map = new Dictionary<int, int>();
        var remain = new List<MeshFace>();
        foreach (var face in source.Faces)
        {
            var center = FaceCenter(source, face);
            if (!keep(center))
            {
                remain.Add(face);
                continue;
            }
            var ids = new int[face.Indices.Count];
            for (var i = 0; i < face.Indices.Count; i++)
            {
                var src = face.Indices[i];
                if (!map.TryGetValue(src, out var dst))
                {
                    dst = mesh.AddVertex(source.Vertices[src].Position, source.Vertices[src].Uv);
                    map[src] = dst;
                }
                ids[i] = dst;
            }
            mesh.AddFace(ids);
            if (!removeFromSource)
                remain.Add(face);
        }
        if (removeFromSource)
            source.Faces = remain;
        mesh.RecalculateAll();
        source.RecalculateAll();
        return mesh;
    }

    private static Vector3[] BuildRing(float y, float half, float beltHalf, float roofHalf, float floor, float belt, float roof)
    {
        return new[]
        {
            new Vector3(0f, y, floor),
            new Vector3(half * 0.92f, y, floor + 0.03f),
            new Vector3(half, y, belt * 0.72f + floor * 0.28f),
            new Vector3(beltHalf, y, belt),
            new Vector3(roofHalf, y, roof - 0.03f),
            new Vector3(roofHalf * 0.35f, y, roof),
            new Vector3(0f, y, roof),
            new Vector3(-roofHalf * 0.35f, y, roof),
            new Vector3(-roofHalf, y, roof - 0.03f),
            new Vector3(-beltHalf, y, belt),
            new Vector3(-half, y, belt * 0.72f + floor * 0.28f),
            new Vector3(-half * 0.92f, y, floor + 0.03f)
        };
    }

    private static float HalfWidthAt(ReconstructionRequest request, float station, float width)
    {
        if (request.Top.Count == 0) return width * 0.5f;
        return SampleLength(request.Top, station, s => s.HalfWidth, width * 0.5f);
    }

    private static float Tumblehome(ReconstructionRequest request, float station, float height01)
    {
        var front = SampleHeight(request.Front, height01, 1f);
        var rear = SampleHeight(request.Rear, height01, 1f);
        var maxFront = SampleHeight(request.Front, 0.35f, 1f);
        var maxRear = SampleHeight(request.Rear, 0.35f, 1f);
        var frontRatio = maxFront < 1e-4f ? 1f : front / maxFront;
        var rearRatio = maxRear < 1e-4f ? 1f : rear / maxRear;
        var blend = Math.Clamp(station, 0f, 1f);
        return Math.Clamp(frontRatio * (1f - blend) + rearRatio * blend, 0.45f, 1.05f);
    }

    private static float SampleLength(List<ReconstructionStation> samples, float station, Func<ReconstructionStation, float> pick, float fallback)
    {
        if (samples.Count == 0) return fallback;
        var ordered = samples.OrderBy(s => s.Station).ToList();
        if (station <= ordered[0].Station) return pick(ordered[0]);
        if (station >= ordered[^1].Station) return pick(ordered[^1]);
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Station < station) continue;
            var a = ordered[i - 1];
            var b = ordered[i];
            var span = Math.Max(1e-5f, b.Station - a.Station);
            var t = (station - a.Station) / span;
            return pick(a) + (pick(b) - pick(a)) * t;
        }
        return fallback;
    }

    private static float SampleHeight(List<ReconstructionHeight> samples, float height01, float fallback)
    {
        if (samples.Count == 0) return fallback;
        var ordered = samples.OrderBy(s => s.Height01).ToList();
        if (height01 <= ordered[0].Height01) return Math.Max(fallback * 0.2f, ordered[0].HalfWidth);
        if (height01 >= ordered[^1].Height01) return Math.Max(fallback * 0.2f, ordered[^1].HalfWidth);
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Height01 < height01) continue;
            var a = ordered[i - 1];
            var b = ordered[i];
            var span = Math.Max(1e-5f, b.Height01 - a.Height01);
            var t = (height01 - a.Height01) / span;
            return a.HalfWidth + (b.HalfWidth - a.HalfWidth) * t;
        }
        return fallback;
    }

    private static Vector3 FaceCenter(EditableMesh mesh, MeshFace face)
    {
        var sum = Vector3.Zero;
        foreach (var i in face.Indices)
            sum += mesh.Vertices[i].Position;
        return sum / Math.Max(1, face.Indices.Count);
    }
}
