// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public sealed class CabinEnvelope
{
    public float FloorZ { get; set; }
    public float RoofZ { get; set; }
    public float HalfWidth { get; set; }
    public float FirewallY { get; set; }
    public float RearY { get; set; }
    public float WindshieldBaseY { get; set; }
    public float APillarY { get; set; }
    public float BPillarY { get; set; }
    public float CPillarY { get; set; }
}

public sealed class InteriorRequest
{
    public CabinEnvelope Cabin { get; set; } = new();
    public string Seating { get; set; } = "FourFiveSeat";
    public bool RightHandDrive { get; set; }
    public string Style { get; set; } = "Street";
    public bool ManualTransmission { get; set; } = true;
    public string Color { get; set; } = "#2A2D32";
    public float WallThickness { get; set; } = 0.04f;
}

/// <summary>
/// Measures a cabin from an exterior body shell and builds editable interior meshes sized to that envelope.
/// Every part is generated at call time. No cabin model is loaded from disk.
/// </summary>
public static class ParametricInterior
{
    public static CabinEnvelope Measure(EditableMesh body)
    {
        body.RecalculateBounds();
        var bounds = body.Bounds;
        var env = new CabinEnvelope();
        if (bounds.IsEmpty)
        {
            env.FloorZ = 0.18f;
            env.RoofZ = 1.25f;
            env.HalfWidth = 0.7f;
            env.FirewallY = -0.7f;
            env.RearY = 0.9f;
            env.WindshieldBaseY = -0.55f;
            env.APillarY = -0.45f;
            env.BPillarY = 0.15f;
            env.CPillarY = 0.7f;
            return env;
        }

        var height = Math.Max(0.4f, bounds.Size.Z);
        var roofCut = bounds.Min.Z + height * 0.72f;
        var cabinVerts = body.Vertices.Where(v => v.Position.Z >= roofCut).Select(v => v.Position).ToList();
        if (cabinVerts.Count < 4)
            cabinVerts = body.Vertices.Select(v => v.Position).ToList();

        var cabinMinY = cabinVerts.Min(p => p.Y);
        var cabinMaxY = cabinVerts.Max(p => p.Y);
        env.RoofZ = cabinVerts.Max(p => p.Z) - 0.03f;
        env.FloorZ = Math.Max(bounds.Min.Z + 0.08f, bounds.Min.Z + height * 0.12f);
        env.HalfWidth = Math.Max(0.35f, cabinVerts.Max(p => MathF.Abs(p.X)) - 0.05f);
        env.FirewallY = cabinMinY;
        env.RearY = cabinMaxY;
        env.WindshieldBaseY = cabinMinY + (cabinMaxY - cabinMinY) * 0.08f;
        env.APillarY = cabinMinY + (cabinMaxY - cabinMinY) * 0.12f;
        env.BPillarY = cabinMinY + (cabinMaxY - cabinMinY) * 0.48f;
        env.CPillarY = cabinMinY + (cabinMaxY - cabinMinY) * 0.82f;
        return env;
    }

    public static List<ReconstructedPart> Build(EditableMesh body, InteriorRequest request)
    {
        var cabin = request.Cabin.RoofZ > request.Cabin.FloorZ ? request.Cabin : Measure(body);
        var inset = Math.Clamp(request.WallThickness, 0.02f, 0.08f);
        var half = Math.Max(0.28f, cabin.HalfWidth - inset);
        var floor = cabin.FloorZ + 0.01f;
        var roof = Math.Max(floor + 0.55f, cabin.RoofZ - inset);
        var front = cabin.FirewallY + 0.04f;
        var rear = cabin.RearY - 0.04f;
        if (rear <= front + 0.4f)
        {
            front = cabin.FirewallY;
            rear = front + 1.2f;
        }

        var parts = new List<ReconstructedPart>
        {
            Part("Cabin Shell", "Unclassified", CabinShell(half, floor, roof, front, rear), request.Color),
            Part("Dashboard", "Dashboard", Dashboard(half, floor, roof, front, request.Style), request.Color),
            Part("Center Console", "Dashboard", Console(floor, front, rear, request.ManualTransmission), request.Color),
            Part("Rearview Mirror", "Mirror", Mirror(roof, front), "#1A1C1F")
        };

        var driverX = request.RightHandDrive ? -half * 0.42f : half * 0.42f;
        var passengerX = -driverX;
        parts.Add(Part("Seat Driver", "Seat", Seat(driverX, floor, roof, cabin.BPillarY - 0.15f, request.Style), request.Color));
        parts.Add(Part("Seat Passenger", "Seat", Seat(passengerX, floor, roof, cabin.BPillarY - 0.15f, request.Style), request.Color));

        if (request.Seating is "FourFiveSeat" or "TruckCab")
            parts.Add(Part("Rear Bench", "Seat", Bench(half * 0.85f, floor, roof, Math.Min(rear - 0.15f, cabin.CPillarY)), request.Color));

        parts.Add(Part("Steering Wheel", "SteeringWheel", SteeringWheel(driverX, floor, roof, front + 0.28f), "#1C1E22"));
        parts.Add(Part("Steering Column", "SteeringWheel", Column(driverX, floor, roof, front + 0.18f), "#2A2D32"));
        parts.Add(Part("Pedals", "Unclassified", Pedals(driverX, floor, front + 0.08f, request.ManualTransmission), "#3A3F46"));
        parts.Add(Part("Door Card Left", "Door", DoorCard(half - 0.01f, floor, roof, cabin.APillarY, cabin.CPillarY), request.Color));
        parts.Add(Part("Door Card Right", "Door", DoorCard(-(half - 0.01f), floor, roof, cabin.APillarY, cabin.CPillarY), request.Color));

        foreach (var part in parts)
            ClampInside(part.Mesh, half + 0.01f, floor - 0.01f, roof + 0.01f, front - 0.02f, rear + 0.02f);
        return parts;
    }

    private static ReconstructedPart Part(string name, string category, EditableMesh mesh, string color) => new()
    {
        Name = name,
        Category = category,
        Mesh = mesh,
        Color = color
    };

    private static EditableMesh CabinShell(float half, float floor, float roof, float front, float rear)
    {
        var mesh = PrimitiveFactory.Box(half * 2f, Math.Max(0.4f, rear - front), 0.03f);
        Shift(mesh, new Vector3(0f, (front + rear) * 0.5f, floor));
        var head = PrimitiveFactory.Box(half * 1.9f, Math.Max(0.3f, rear - front) * 0.92f, 0.025f);
        Shift(head, new Vector3(0f, (front + rear) * 0.5f, roof - 0.03f));
        Append(mesh, head);
        var firewall = PrimitiveFactory.Box(half * 1.9f, 0.03f, Math.Max(0.3f, roof - floor));
        Shift(firewall, new Vector3(0f, front, floor));
        Append(mesh, firewall);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Dashboard(float half, float floor, float roof, float front, string style)
    {
        var depth = style is "Sport" or "Race" ? 0.28f : 0.34f;
        var height = style == "Classic" ? 0.22f : 0.26f;
        var mesh = PrimitiveFactory.Box(half * 1.85f, depth, height);
        Shift(mesh, new Vector3(0f, front + depth * 0.5f + 0.04f, floor + 0.42f));
        if (style is "Sport" or "Race")
        {
            var pod = PrimitiveFactory.Box(0.28f, 0.12f, 0.10f);
            Shift(pod, new Vector3(0f, front + 0.16f, floor + 0.42f + height));
            Append(mesh, pod);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Console(float floor, float front, float rear, bool manual)
    {
        var length = Math.Clamp((rear - front) * 0.42f, 0.35f, 0.8f);
        var mesh = PrimitiveFactory.Box(0.18f, length, 0.16f);
        Shift(mesh, new Vector3(0f, front + 0.45f, floor + 0.12f));
        var shifter = PrimitiveFactory.Cylinder(manual ? 0.018f : 0.03f, manual ? 0.16f : 0.08f, 10);
        Shift(shifter, new Vector3(0f, front + 0.38f, floor + 0.28f));
        Append(mesh, shifter);
        var brake = PrimitiveFactory.Box(0.03f, 0.16f, 0.04f);
        Shift(brake, new Vector3(0.08f, front + 0.55f, floor + 0.22f));
        Append(mesh, brake);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Seat(float x, float floor, float roof, float y, string style)
    {
        var bolster = style is "Sport" or "Race" ? 0.46f : 0.42f;
        var mesh = PrimitiveFactory.Box(bolster, 0.48f, 0.12f);
        Shift(mesh, new Vector3(x, y, floor + 0.16f));
        var backH = Math.Clamp(roof - floor - 0.42f, 0.38f, 0.62f);
        var back = PrimitiveFactory.Box(bolster * 0.92f, 0.12f, backH);
        Shift(back, new Vector3(x, y + 0.22f, floor + 0.28f));
        Append(mesh, back);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Bench(float half, float floor, float roof, float y)
    {
        var mesh = PrimitiveFactory.Box(half * 2f, 0.42f, 0.12f);
        Shift(mesh, new Vector3(0f, y, floor + 0.16f));
        var back = PrimitiveFactory.Box(half * 1.9f, 0.10f, Math.Clamp(roof - floor - 0.45f, 0.32f, 0.55f));
        Shift(back, new Vector3(0f, y + 0.18f, floor + 0.28f));
        Append(mesh, back);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh SteeringWheel(float x, float floor, float roof, float y)
    {
        var mesh = new EditableMesh();
        const int segments = 16;
        var radius = 0.17f;
        var z = floor + Math.Clamp((roof - floor) * 0.42f, 0.48f, 0.62f);
        var ring = new int[segments];
        for (var i = 0; i < segments; i++)
        {
            var a = i * MathF.Tau / segments;
            ring[i] = mesh.AddVertex(new Vector3(x + MathF.Cos(a) * radius, y, z + MathF.Sin(a) * radius));
        }
        var hub = mesh.AddVertex(new Vector3(x, y + 0.02f, z));
        for (var i = 0; i < segments; i++)
            mesh.AddFace(hub, ring[i], ring[(i + 1) % segments]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Column(float x, float floor, float roof, float y)
    {
        var mesh = PrimitiveFactory.Cylinder(0.025f, 0.22f, 10);
        Shift(mesh, new Vector3(x, y, floor + 0.38f));
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Pedals(float x, float floor, float y, bool manual)
    {
        var mesh = PrimitiveFactory.Box(0.05f, 0.08f, 0.02f);
        Shift(mesh, new Vector3(x - 0.06f, y, floor + 0.04f));
        var throttle = PrimitiveFactory.Box(0.04f, 0.10f, 0.02f);
        Shift(throttle, new Vector3(x + 0.07f, y, floor + 0.04f));
        Append(mesh, throttle);
        if (manual)
        {
            var clutch = PrimitiveFactory.Box(0.04f, 0.08f, 0.02f);
            Shift(clutch, new Vector3(x - 0.14f, y, floor + 0.04f));
            Append(mesh, clutch);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh DoorCard(float x, float floor, float roof, float front, float rear)
    {
        var mesh = PrimitiveFactory.Box(0.025f, Math.Max(0.3f, rear - front), Math.Max(0.25f, (roof - floor) * 0.55f));
        Shift(mesh, new Vector3(x, (front + rear) * 0.5f, floor + 0.12f));
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Mirror(float roof, float front)
    {
        var mesh = PrimitiveFactory.Box(0.22f, 0.04f, 0.07f);
        Shift(mesh, new Vector3(0f, front + 0.08f, roof - 0.10f));
        mesh.RecalculateAll();
        return mesh;
    }

    private static void ClampInside(EditableMesh mesh, float half, float floor, float roof, float front, float rear)
    {
        foreach (var v in mesh.Vertices)
        {
            v.Position = new Vector3(
                Math.Clamp(v.Position.X, -half, half),
                Math.Clamp(v.Position.Y, front, rear),
                Math.Clamp(v.Position.Z, floor, roof));
        }
        mesh.RecalculateAll();
    }

    private static void Shift(EditableMesh mesh, Vector3 delta)
    {
        foreach (var v in mesh.Vertices)
            v.Position += delta;
    }

    private static void Append(EditableMesh target, EditableMesh source)
    {
        var map = new int[source.Vertices.Count];
        for (var i = 0; i < source.Vertices.Count; i++)
            map[i] = target.AddVertex(source.Vertices[i].Position, source.Vertices[i].Uv);
        foreach (var face in source.Faces)
            target.AddFace(face.Indices.Select(i => map[i]));
    }
}
