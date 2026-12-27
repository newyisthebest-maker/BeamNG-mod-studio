// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Blueprint;
using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>
/// Builds a smooth Class-A multi-panel car from extracted blueprint splines.
/// The mesh is generated at call time. No stock BeamNG body is loaded.
/// </summary>
public static class PrecisionBlueprintCarBuilder
{
    public static BlueprintBodySurface? LastSurface { get; private set; }

    public static void Build(BmsProject project, BlueprintDetail detail)
    {
        project.Objects.Clear();
        project.WheelHubs.Clear();
        project.BodyClass = detail.BodyClass;
        project.Name = "Blueprint " + detail.BodyClass;

        var surface = new BlueprintBodySurface(detail);
        LastSurface = surface;

        AddLowerBody(project, surface);
        AddFasciaCaps(project, surface);
        AddGreenhouse(project, surface);
        AddInterior(project, surface);
        AddWheelWells(project, surface);
        AddFrontDetails(project, surface);
        AddRearDetails(project, surface);
        AddSideDetails(project, surface);
        AddSpoiler(project, surface);
        if (detail.RoofRails) AddRoofRails(project, surface);
        AddArchLips(project, surface);
        AddPanelSeams(project, surface);

        var frontY = surface.Y(detail.FrontAxleT);
        var rearY = surface.Y(detail.RearAxleT);
        var frontHalf = Math.Max(0.55f, surface.HalfWidth(detail.FrontAxleT));
        var rearHalf = Math.Max(0.55f, surface.HalfWidth(detail.RearAxleT));
        var frontX = Math.Max(0.54f, frontHalf - detail.WheelWidth * 0.28f);
        var rearX = Math.Max(0.54f, rearHalf - detail.WheelWidth * 0.28f);
        project.WheelHubs =
        [
            new WheelHubMark { Corner = "FL", X = frontX, Y = frontY, Z = detail.WheelRadius },
            new WheelHubMark { Corner = "FR", X = -frontX, Y = frontY, Z = detail.WheelRadius },
            new WheelHubMark { Corner = "RL", X = rearX, Y = rearY, Z = detail.WheelRadius },
            new WheelHubMark { Corner = "RR", X = -rearX, Y = rearY, Z = detail.WheelRadius }
        ];
    }

    public static (Vector3 Point, Vector3 Normal) ProjectOntoBodySurface(float x, float y, float z)
    {
        if (LastSurface == null) return (new Vector3(x, y, z), Vector3.UnitZ);
        return LastSurface.ProjectOntoBodySurface(x, y, z);
    }

    public static void MountWheels(BmsProject project, BlueprintDetail detail, IReadOnlyList<AssetPart> wheelParts)
    {
        project.Objects.RemoveAll(o => o.FixtureId == "beamng_wheel");
        foreach (var hub in project.WheelHubs)
        {
            var left = hub.Corner is "FL" or "RL";
            var mirror = !left;
            var group = Guid.NewGuid().ToString("N");
            foreach (var part in wheelParts)
            {
                var mesh = Clone(part.Mesh);
                foreach (var v in mesh.Vertices)
                {
                    var p = v.Position;
                    if (mirror) p.X = -p.X;
                    v.Position = new Vector3(p.X + hub.X, p.Y + hub.Y, p.Z + hub.Z);
                }
                if (mirror)
                {
                    foreach (var face in mesh.Faces)
                        face.Indices.Reverse();
                }
                mesh.RecalculateAll();
                var obj = Make(project, "Wheel " + hub.Corner + " " + part.Name, mesh, ComponentCategory.Wheel, part.Surface, StudioAssets.Hex(part.BaseColor), part.Metallic, part.Roughness, part.Clearcoat, 1f);
                obj.FixtureId = "beamng_wheel";
                obj.FixtureGroup = group;
                obj.TwoSided = false;
            }
        }

        if (!string.IsNullOrWhiteSpace(detail.CaliperHex))
        {
            foreach (var caliper in project.Objects.Where(o => o.FixtureId == "beamng_wheel" && o.Name.Contains("Caliper", StringComparison.OrdinalIgnoreCase)))
                caliper.BaseColor = detail.CaliperHex;
        }
    }

    private static void AddLowerBody(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        var sections = new Vector3[BlueprintBodySurface.Stations][];
        for (var i = 0; i < BlueprintBodySurface.Stations; i++)
            sections[i] = surface.Section(i / (float)(BlueprintBodySurface.Stations - 1));

        void Panel(string name, ComponentCategory category, float t0, float t1)
        {
            var mesh = Loft(sections, t0, t1);
            if (mesh.Faces.Count > 0)
                AddPaint(project, name, mesh, category, detail.PaintHex);
        }

        var cabin0 = surface.CabinStart;
        var cabin1 = surface.CabinEnd;
        Panel("Front bumper", ComponentCategory.Bumper, 0f, 0.10f);
        Panel("Hood and front fenders", ComponentCategory.Hood, 0.10f, cabin0);
        Panel("Doors", ComponentCategory.Door, cabin0, Math.Min(cabin1, 0.62f));
        Panel("Rear quarters", ComponentCategory.BodyShell, Math.Min(cabin1, 0.62f), cabin1);
        if (detail.ThreeBox)
            Panel("Trunk lid", ComponentCategory.Trunk, cabin1, 0.90f);
        else
            Panel("Tailgate", ComponentCategory.Trunk, Math.Min(cabin1, 0.84f), 0.90f);
        Panel("Rear bumper", ComponentCategory.Bumper, 0.90f, 1f);
    }

    private static void AddFasciaCaps(BmsProject project, BlueprintBodySurface surface)
    {
        AddPaint(project, "Front fascia", FasciaCap(surface, nose: true), ComponentCategory.Bumper, surface.Detail.PaintHex);
        AddPaint(project, "Rear fascia", FasciaCap(surface, nose: false), ComponentCategory.Bumper, surface.Detail.PaintHex);
        AddTrim(project, "Chin lip", ChinLip(surface), ComponentCategory.Bumper, "#141618");
        AddTrim(project, "Lower air dam", AirDam(surface), ComponentCategory.Bumper, "#121418");
    }

    private static EditableMesh FasciaCap(BlueprintBodySurface surface, bool nose)
    {
        var mesh = new EditableMesh();
        const int steps = 6;
        var ring = surface.Section(nose ? 0f : 1f);
        var rings = new int[steps + 1][];
        rings[0] = ring.Select(p => mesh.AddVertex(p)).ToArray();
        for (var s = 1; s <= steps; s++)
        {
            var k = Smooth(s / (float)steps);
            rings[s] = new int[ring.Length];
            for (var i = 0; i < ring.Length; i++)
            {
                var src = ring[i];
                var wrapped = surface.FasciaPoint(nose, src.X * (1f - 0.08f * k), src.Z);
                // Close onto the fascia without pushing a snout past the bumper lip.
                var p = Vector3.Lerp(src, wrapped, k);
                rings[s][i] = mesh.AddVertex(p);
            }
        }
        for (var s = 0; s < steps; s++)
        {
            for (var i = 0; i < ring.Length; i++)
            {
                var a = rings[s][i];
                var b = rings[s][(i + 1) % ring.Length];
                var c = rings[s + 1][(i + 1) % ring.Length];
                var d = rings[s + 1][i];
                if (nose) mesh.AddFace(a, d, c, b);
                else mesh.AddFace(a, b, c, d);
            }
        }

        var last = rings[steps];
        var centerZ = 0f;
        foreach (var id in last) centerZ += mesh.Vertices[id].Position.Z;
        centerZ /= last.Length;
        var face = surface.FasciaPoint(nose, 0f, centerZ);
        var cId = mesh.AddVertex(face);
        for (var i = 0; i < last.Length; i++)
        {
            var a = last[i];
            var b = last[(i + 1) % last.Length];
            if (nose) mesh.AddFace(cId, b, a);
            else mesh.AddFace(cId, a, b);
        }
        OrientOutward(mesh, nose ? new Vector3(0f, 0.35f, centerZ) : new Vector3(0f, -0.35f, centerZ));
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh ChinLip(BlueprintBodySurface surface)
    {
        var mesh = new EditableMesh();
        const int steps = 16;
        var ids = new int[steps + 1, 2];
        var half = surface.HalfWidth(0.04f) * 0.86f;
        for (var i = 0; i <= steps; i++)
        {
            var u = i / (float)steps * 2f - 1f;
            var x = u * half;
            var lip = surface.FasciaPoint(true, x, 0.15f);
            ids[i, 0] = mesh.AddVertex(lip + new Vector3(0f, 0.004f, 0.006f));
            ids[i, 1] = mesh.AddVertex(lip + new Vector3(0f, -0.012f, -0.010f));
        }
        for (var i = 0; i < steps; i++)
            mesh.AddFace(ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh AirDam(BlueprintBodySurface surface)
    {
        var mesh = new EditableMesh();
        var half = surface.HalfWidth(0.05f) * 0.46f;
        var y = surface.FasciaPoint(true, 0f, 0.28f).Y + 0.010f;
        mesh.AddVertex(new Vector3(-half, y, 0.20f));
        mesh.AddVertex(new Vector3(half, y, 0.20f));
        mesh.AddVertex(new Vector3(half * 0.92f, y + 0.006f, 0.33f));
        mesh.AddVertex(new Vector3(-half * 0.92f, y + 0.006f, 0.33f));
        mesh.AddFace(0, 1, 2, 3);
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddGreenhouse(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        var roof0 = Math.Clamp(detail.RoofStartT, surface.CabinStart + 0.05f, 0.56f);
        var roof1 = detail.ThreeBox
            ? Math.Clamp(detail.RoofEndT, roof0 + 0.16f, 0.76f)
            : Math.Clamp(detail.RoofEndT, roof0 + 0.22f, 0.90f);

        AddPaint(project, "Roof", RoofPanel(surface, roof0, roof1), ComponentCategory.BodyShell, detail.PaintHex);
        AddPaint(project, "Cowl", CowlPanel(surface), ComponentCategory.BodyShell, detail.PaintHex);

        void Pillar(string name, float tBottom, float tTop, float width)
        {
            AddPaint(project, name + " L", PillarMesh(surface, tBottom, tTop, 1f, width), ComponentCategory.BodyShell, detail.PaintHex);
            AddPaint(project, name + " R", PillarMesh(surface, tBottom, tTop, -1f, width), ComponentCategory.BodyShell, detail.PaintHex);
        }

        Pillar("A pillar", detail.WindshieldT, roof0, 0.042f);
        var bT = roof0 + (roof1 - roof0) * 0.48f;
        Pillar("B pillar", bT, bT, 0.036f);
        Pillar("C pillar", roof1, detail.ThreeBox ? Math.Min(0.86f, roof1 + 0.10f) : Math.Min(0.94f, roof1 + 0.06f), 0.040f);
        if (!detail.ThreeBox)
            Pillar("D pillar", Math.Min(0.93f, roof1 + 0.04f), Math.Min(0.97f, roof1 + 0.08f), 0.040f);

        AddGlassSheet(project, "Windshield", WindshieldMesh(surface, detail.WindshieldT, roof0, forward: true));
        var rear0 = roof1;
        var rear1 = detail.ThreeBox ? Math.Min(0.86f, roof1 + 0.09f) : Math.Min(0.97f, roof1 + 0.10f);
        AddGlassSheet(project, "Rear glass", WindshieldMesh(surface, rear0, rear1, forward: false));
        AddGlassSheet(project, "Side glass L", SideGlassMesh(surface, roof0, roof1, 1f));
        AddGlassSheet(project, "Side glass R", SideGlassMesh(surface, roof0, roof1, -1f));
    }

    private static EditableMesh RoofPanel(BlueprintBodySurface surface, float t0, float t1)
    {
        var mesh = new EditableMesh();
        const int steps = 28;
        const int across = 14;
        var grid = new int[steps + 1, across + 1];
        var skirtL = new int[steps + 1];
        var skirtR = new int[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var t = t0 + (t1 - t0) * (i / (float)steps);
            var y = surface.Y(t);
            var roof = surface.Roof(t);
            var cabin = surface.CabinHalf(t);
            for (var j = 0; j <= across; j++)
            {
                var u = j / (float)across * 2f - 1f;
                grid[i, j] = mesh.AddVertex(new Vector3(u * cabin * 0.98f, y, roof - 0.018f * u * u));
            }
            skirtL[i] = mesh.AddVertex(new Vector3(cabin * 0.99f, y, roof - 0.048f));
            skirtR[i] = mesh.AddVertex(new Vector3(-cabin * 0.99f, y, roof - 0.048f));
        }
        for (var i = 0; i < steps; i++)
        {
            for (var j = 0; j < across; j++)
                AddOutward(mesh, grid[i, j], grid[i, j + 1], grid[i + 1, j + 1], grid[i + 1, j]);
            mesh.AddFace(grid[i, across], skirtL[i], skirtL[i + 1], grid[i + 1, across]);
            mesh.AddFace(grid[i, 0], grid[i + 1, 0], skirtR[i + 1], skirtR[i]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh CowlPanel(BlueprintBodySurface surface)
    {
        var mesh = new EditableMesh();
        const int steps = 8;
        const int across = 12;
        var t0 = Math.Max(0.10f, surface.Detail.WindshieldT - 0.05f);
        var t1 = surface.Detail.WindshieldT + 0.012f;
        var grid = new int[steps + 1, across + 1];
        for (var i = 0; i <= steps; i++)
        {
            var k = Smooth(i / (float)steps);
            var t = t0 + (t1 - t0) * (i / (float)steps);
            var y = surface.Y(t);
            var hood = surface.Roof(t0);
            var belt = surface.Belt(surface.Detail.WindshieldT);
            var z = hood + (belt - hood) * k;
            var half = surface.HalfWidth(t) * 0.88f;
            for (var j = 0; j <= across; j++)
            {
                var u = j / (float)across * 2f - 1f;
                grid[i, j] = mesh.AddVertex(new Vector3(u * half, y, z + 0.010f * (1f - u * u)));
            }
        }
        for (var i = 0; i < steps; i++)
        for (var j = 0; j < across; j++)
            AddOutward(mesh, grid[i, j], grid[i, j + 1], grid[i + 1, j + 1], grid[i + 1, j]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh PillarMesh(BlueprintBodySurface surface, float tBottom, float tTop, float sign, float width)
    {
        var mesh = new EditableMesh();
        const int steps = 12;
        var rings = new int[steps + 1][];
        for (var i = 0; i <= steps; i++)
        {
            var k = i / (float)steps;
            var t = tBottom + (tTop - tBottom) * k;
            var y = surface.Y(t);
            var z0 = surface.Belt(tBottom);
            var z1 = surface.Roof(Math.Max(tTop, tBottom)) - 0.02f;
            var z = z0 + (z1 - z0) * k;
            var cabin = surface.CabinHalf(t);
            var x = sign * cabin * 0.97f;
            rings[i] =
            [
                mesh.AddVertex(new Vector3(x - sign * width, y - width * 0.65f, z)),
                mesh.AddVertex(new Vector3(x + sign * width * 0.22f, y - width * 0.65f, z)),
                mesh.AddVertex(new Vector3(x + sign * width * 0.22f, y + width * 0.65f, z)),
                mesh.AddVertex(new Vector3(x - sign * width, y + width * 0.65f, z))
            ];
        }
        for (var i = 0; i < steps; i++)
        for (var k = 0; k < 4; k++)
            mesh.AddFace(rings[i][k], rings[i][(k + 1) % 4], rings[i + 1][(k + 1) % 4], rings[i + 1][k]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh WindshieldMesh(BlueprintBodySurface surface, float tA, float tB, bool forward)
    {
        var mesh = new EditableMesh();
        const int steps = 14;
        const int across = 14;
        var grid = new int[steps + 1, across + 1];
        for (var i = 0; i <= steps; i++)
        {
            var k = i / (float)steps;
            var t = tA + (tB - tA) * k;
            var y = surface.Y(t);
            var zBottom = surface.Belt(forward ? tA : tB) + 0.012f;
            var zTop = surface.Roof(forward ? tB : tA) - 0.026f;
            var z = zBottom + (zTop - zBottom) * k;
            var cabin = surface.CabinHalf(t) * 0.90f;
            for (var j = 0; j <= across; j++)
            {
                var u = j / (float)across * 2f - 1f;
                var bow = 0.024f * (1f - u * u);
                grid[i, j] = mesh.AddVertex(new Vector3(u * cabin * (0.97f - 0.03f * k), y + (forward ? bow : -bow), z));
            }
        }
        for (var i = 0; i < steps; i++)
        for (var j = 0; j < across; j++)
            mesh.AddFace(grid[i, j], grid[i, j + 1], grid[i + 1, j + 1], grid[i + 1, j]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh SideGlassMesh(BlueprintBodySurface surface, float t0, float t1, float sign)
    {
        var mesh = new EditableMesh();
        const int steps = 20;
        var ids = new int[steps + 1, 2];
        for (var i = 0; i <= steps; i++)
        {
            var t = t0 + (t1 - t0) * (i / (float)steps);
            var y = surface.Y(t);
            var sill = surface.Belt(t) + 0.01f;
            var roof = surface.Roof(t) - 0.055f;
            var cabin = surface.CabinHalf(t) * 0.93f;
            ids[i, 0] = mesh.AddVertex(new Vector3(sign * cabin, y, sill));
            ids[i, 1] = mesh.AddVertex(new Vector3(sign * cabin * 0.94f, y, roof));
        }
        for (var i = 0; i < steps; i++)
        {
            if (sign > 0f) mesh.AddFace(ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]);
            else mesh.AddFace(ids[i, 0], ids[i, 1], ids[i + 1, 1], ids[i + 1, 0]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddGlassSheet(BmsProject project, string name, EditableMesh mesh)
    {
        var glass = Make(project, name, mesh, ComponentCategory.Window, "Glass", "#6E8A9A", 0.04f, 0.06f, 0.85f, 0.42f);
        glass.TwoSided = true;
    }

    private static void AddInterior(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        var floor = Math.Max(0.22f, detail.GroundClearance + 0.10f);
        var cabinY0 = surface.Y(detail.WindshieldT + 0.05f);
        var cabinY1 = surface.Y(Math.Max(surface.CabinEnd - 0.04f, detail.WindshieldT + 0.30f));
        var mid = (cabinY0 + cabinY1) * 0.5f;
        var half = Math.Max(0.40f, detail.Width * 0.28f);
        var belt = surface.Belt(0.50f);

        AddTrim(project, "Dashboard", Box(half * 1.65f, 0.26f, 0.14f, 0f, cabinY0 + 0.02f, Math.Min(belt - 0.18f, floor + 0.48f)), ComponentCategory.Dashboard, "#1A1C20");
        AddTrim(project, "Instrument hood", Box(0.28f, 0.12f, 0.05f, 0.28f, cabinY0 + 0.10f, Math.Min(belt - 0.12f, floor + 0.54f)), ComponentCategory.Dashboard, "#121418");
        AddTrim(project, "Steering wheel", Torus(0.16f, 0.016f, 0.30f, cabinY0 + 0.20f, Math.Min(belt - 0.14f, floor + 0.50f)), ComponentCategory.SteeringWheel, "#1A1C20");
        AddTrim(project, "Center console", Box(0.16f, Math.Max(0.36f, (cabinY1 - cabinY0) * 0.40f), 0.12f, 0f, mid, floor + 0.22f), ComponentCategory.Dashboard, "#16181C");
        AddTrim(project, "Carpet", Box(half * 1.7f, Math.Max(0.55f, cabinY1 - cabinY0), 0.025f, 0f, mid, floor), ComponentCategory.Seat, "#1C1E22");

        void Seat(string name, float x, float y)
        {
            AddTrim(project, name, ContouredSeat(x, y, floor + 0.18f, belt), ComponentCategory.Seat, "#6A564C");
            AddTrim(project, name + " headrest", Box(0.20f, 0.08f, 0.15f, x, y + 0.18f, belt + 0.10f), ComponentCategory.Seat, "#7A655A");
        }
        Seat("Front seat L", 0.32f, cabinY0 + 0.52f);
        Seat("Front seat R", -0.32f, cabinY0 + 0.52f);
        AddTrim(project, "Rear bench", Box(half * 1.55f, 0.42f, 0.12f, 0f, cabinY1 - 0.28f, floor + 0.18f), ComponentCategory.Seat, "#3A3330");
        AddTrim(project, "Rear back", Box(half * 1.55f, 0.10f, 0.42f, 0f, cabinY1 - 0.10f, belt - 0.14f), ComponentCategory.Seat, "#3A3330");
        AddTrim(project, "Rear headrest L", Box(0.20f, 0.07f, 0.14f, 0.28f, cabinY1 - 0.10f, belt + 0.08f), ComponentCategory.Seat, "#463E3A");
        AddTrim(project, "Rear headrest R", Box(0.20f, 0.07f, 0.14f, -0.28f, cabinY1 - 0.10f, belt + 0.08f), ComponentCategory.Seat, "#463E3A");
        AddTrim(project, "Door panel L", Box(0.04f, Math.Max(0.45f, (cabinY1 - cabinY0) * 0.62f), 0.28f, half * 0.95f, mid, floor + 0.30f), ComponentCategory.Door, "#1E2126");
        AddTrim(project, "Door panel R", Box(0.04f, Math.Max(0.45f, (cabinY1 - cabinY0) * 0.62f), 0.28f, -half * 0.95f, mid, floor + 0.30f), ComponentCategory.Door, "#1E2126");
    }

    private static EditableMesh ContouredSeat(float x, float y, float z, float belt)
    {
        var mesh = new EditableMesh();
        // Cushion plus a slightly reclined back, still readable through the glass.
        AddBoxInto(mesh, 0.40f, 0.44f, 0.11f, x, y, z);
        AddBoxInto(mesh, 0.40f, 0.10f, 0.46f, x, y + 0.18f, belt - 0.16f);
        AddBoxInto(mesh, 0.08f, 0.40f, 0.16f, x + 0.18f, y, z + 0.10f);
        AddBoxInto(mesh, 0.08f, 0.40f, 0.16f, x - 0.18f, y, z + 0.10f);
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddWheelWells(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        foreach (var axle in new[] { detail.FrontAxleT, detail.RearAxleT })
        {
            foreach (var sign in new[] { 1f, -1f })
            {
                var mesh = WheelWellMesh(surface, axle, sign);
                AddTrim(project, "Wheel well", mesh, ComponentCategory.Fender, "#121418");
            }
        }
    }

    private static EditableMesh WheelWellMesh(BlueprintBodySurface surface, float axleT, float sign)
    {
        var mesh = new EditableMesh();
        const int steps = 18;
        var radius = surface.Detail.WheelRadius * 1.05f;
        var axleY = surface.Y(axleT);
        var outer = surface.HalfWidth(axleT) - 0.01f;
        var inner = outer - 0.10f;
        var ids = new int[steps + 1, 2];
        for (var i = 0; i <= steps; i++)
        {
            var a = MathF.PI * (0.08f + 0.84f * (i / (float)steps));
            var y = axleY + MathF.Cos(a) * radius;
            var z = surface.Detail.WheelRadius + MathF.Sin(a) * radius;
            ids[i, 0] = mesh.AddVertex(new Vector3(sign * outer, y, z));
            ids[i, 1] = mesh.AddVertex(new Vector3(sign * inner, y, z));
        }
        for (var i = 0; i < steps; i++)
        {
            if (sign > 0f) mesh.AddFace(ids[i, 0], ids[i, 1], ids[i + 1, 1], ids[i + 1, 0]);
            else mesh.AddFace(ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddFrontDetails(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        var hood = surface.Roof(0.10f);
        var grilleZ = Math.Clamp(hood * 0.62f, 0.40f, detail.BodyClass is "SUV" or "Pickup" ? 0.78f : 0.62f);
        var noseHalf = surface.HalfWidth(0.05f);
        var vehicle = VehicleLabel(detail);

        if (detail.GrilleType == "twin-kidney")
        {
            var surround = detail.AccentHex;
            var start = project.Objects.Count;
            AddKidney(project, surface, "Kidney grille L", noseHalf * 0.20f, grilleZ, surround);
            TagFrom(project, start, CustomId(vehicle, "twin-kidney-l"), vehicle + " — Twin Kidney Grille (" + AccentName(surround) + ")");
            start = project.Objects.Count;
            AddKidney(project, surface, "Kidney grille R", -noseHalf * 0.20f, grilleZ, surround);
            TagFrom(project, start, CustomId(vehicle, "twin-kidney-r"), vehicle + " — Twin Kidney Grille (" + AccentName(surround) + ")");
            var divider = ConformBox(surface, 0.030f, 0.028f, 0.18f, 0f, surface.Y(0.02f), grilleZ, nose: true);
            AddPaint(project, "Kidney divider", divider, ComponentCategory.Radiator, detail.PaintHex);
            Tag(AddBadge(project, surface, 0f, surface.Y(0.12f), hood + 0.01f, 0.055f, round: true), CustomId(vehicle, "hood-badge"), vehicle + " — Hood Badge");
        }
        else if (detail.GrilleType == "split-sport")
        {
            var start = project.Objects.Count;
            AddSportGrille(project, surface, noseHalf, grilleZ);
            TagFrom(project, start, CustomId(vehicle, "sport-grille"), vehicle + " — Sport Upper Grille");
            AddHexIntake(project, surface, noseHalf * 0.92f, grilleZ - 0.18f);
            start = project.Objects.Count;
            AddFogPod(project, surface, noseHalf * 0.62f);
            TagFrom(project, start, CustomId(vehicle, "fog-l"), vehicle + " — Fog Light Pod");
            AddFogPod(project, surface, -noseHalf * 0.62f);
        }
        else
        {
            var start = project.Objects.Count;
            AddDoubleArchGrille(project, surface, noseHalf, grilleZ);
            TagFrom(project, start, CustomId(vehicle, "double-arch-grille"), vehicle + " — Double-Arch Grille");
            Tag(AddBadge(project, surface, 0f, surface.Y(0.02f), grilleZ, 0.048f, round: false), CustomId(vehicle, "grille-badge"), vehicle + " — Grille Badge");
        }

        var lampStart = project.Objects.Count;
        AddWrapLamp(project, surface, "Headlight L", detail.HeadlightLeft, front: true, left: true);
        TagFrom(project, lampStart, CustomId(vehicle, "headlight-l"), vehicle + " — Headlight");
        AddWrapLamp(project, surface, "Headlight R", detail.HeadlightRight, front: true, left: false);
        AddTrim(project, "Front plate", ConformBox(surface, 0.32f, 0.014f, 0.09f, 0f, surface.Y(0.02f), 0.34f, nose: true), ComponentCategory.Bumper, "#E8EEF2");

        if (detail.HoodFeature == "scoop")
        {
            var t = Math.Clamp(detail.WindshieldT * 0.52f, 0.16f, 0.28f);
            var scoopStart = project.Objects.Count;
            AddScoop(project, surface, t);
            TagFrom(project, scoopStart, CustomId(vehicle, "hood-scoop"), vehicle + " — Hood Scoop");
        }
        else if (detail.HoodFeature == "dual-vents")
        {
            var t = Math.Clamp(detail.WindshieldT * 0.50f, 0.16f, 0.28f);
            Tag(AddVent(project, surface, 0.26f, t), CustomId(vehicle, "hood-vent-l"), vehicle + " — Hood Vent");
            AddVent(project, surface, -0.26f, t);
        }
    }

    private static void AddRearDetails(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        var vehicle = VehicleLabel(detail);
        var tailStart = project.Objects.Count;
        AddWrapLamp(project, surface, "Taillight L", detail.TaillightLeft, front: false, left: true);
        TagFrom(project, tailStart, CustomId(vehicle, "taillight-l"), vehicle + " — Taillight");
        AddWrapLamp(project, surface, "Taillight R", detail.TaillightRight, front: false, left: false);
        AddTrim(project, "Rear plate", ConformBox(surface, 0.30f, 0.014f, 0.09f, 0f, surface.Y(0.98f), 0.42f, nose: false), ComponentCategory.Bumper, "#E8EEF2");
        var diffStart = project.Objects.Count;
        AddDiffuser(project, surface);
        TagFrom(project, diffStart, CustomId(vehicle, "diffuser"), vehicle + " — Rear Diffuser");
        var tips = detail.ExhaustCount >= 4 ? new[] { -0.42f, -0.28f, 0.28f, 0.42f } : new[] { -0.32f, 0.32f };
        var exhaustStart = project.Objects.Count;
        foreach (var x in tips)
        {
            var px = x * detail.Width * 0.5f;
            var seat = surface.FasciaPoint(false, px, 0.23f);
            AddChrome(project, "Exhaust", ExhaustTip(0.034f, 0.07f, px, seat.Y - 0.012f, seat.Z));
        }
        TagFrom(project, exhaustStart, CustomId(vehicle, "exhaust"), vehicle + (detail.ExhaustCount >= 4 ? " — Quad Exhaust Tips" : " — Dual Exhaust Tips"));
    }

    private static void AddSideDetails(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        var mirrorT = detail.WindshieldT + 0.015f;
        var mirrorY = surface.Y(mirrorT);
        var mirrorZ = surface.Belt(mirrorT) + 0.04f;
        var half = surface.HalfWidth(mirrorT);
        AddMirror(project, surface, "Mirror L", half, mirrorY, mirrorZ, 1f);
        AddMirror(project, surface, "Mirror R", -half, mirrorY, mirrorZ, -1f);

        var handleZ = surface.Belt(0.48f) - 0.08f;
        AddHandle(project, surface, 0.44f, handleZ, 1f);
        AddHandle(project, surface, 0.44f, handleZ, -1f);
        AddHandle(project, surface, 0.58f, handleZ, 1f);
        AddHandle(project, surface, 0.58f, handleZ, -1f);

        if (detail.ArchCladding)
        {
            foreach (var t in new[] { detail.FrontAxleT, detail.RearAxleT })
            {
                var hx = surface.HalfWidth(t) + 0.010f;
                AddTrim(project, "Arch cladding L", ArchClad(surface, t, hx, 1f), ComponentCategory.Fender, "#1A1C20");
                AddTrim(project, "Arch cladding R", ArchClad(surface, t, hx, -1f), ComponentCategory.Fender, "#1A1C20");
            }
        }
    }

    private static void AddSpoiler(BmsProject project, BlueprintBodySurface surface)
    {
        var detail = surface.Detail;
        if (detail.SpoilerType == "none") return;
        var vehicle = VehicleLabel(detail);
        if (detail.SpoilerType == "tall-wing")
        {
            var start = project.Objects.Count;
            var y = surface.Y(0.90f);
            var deck = surface.Deck(0.90f);
            var blade = AddPaintObj(project, "Wing blade", WingBlade(detail.Width * 0.78f, y, deck + 0.20f), ComponentCategory.Wing, detail.PaintHex);
            AddPaint(project, "Wing post L", Box(0.026f, 0.032f, 0.18f, 0.28f, y, deck + 0.10f), ComponentCategory.Wing, detail.PaintHex);
            AddPaint(project, "Wing post R", Box(0.026f, 0.032f, 0.18f, -0.28f, y, deck + 0.10f), ComponentCategory.Wing, detail.PaintHex);
            AddPaint(project, "Wing endplate L", Box(0.014f, 0.16f, 0.08f, detail.Width * 0.38f, y, deck + 0.20f), ComponentCategory.Wing, detail.PaintHex);
            AddPaint(project, "Wing endplate R", Box(0.014f, 0.16f, 0.08f, -detail.Width * 0.38f, y, deck + 0.20f), ComponentCategory.Wing, detail.PaintHex);
            TagFrom(project, start, CustomId(vehicle, "sti-wing"), vehicle + " — STI Rear Wing");
            _ = blade;
            return;
        }
        if (detail.SpoilerType == "roof")
        {
            var t = Math.Min(0.94f, Math.Max(detail.RoofEndT, 0.86f));
            var y = surface.Y(t);
            var roof = surface.Roof(Math.Min(0.90f, t));
            AddPaint(project, "Roof spoiler", Box(surface.CabinHalf(t) * 1.55f, 0.10f, 0.028f, 0f, y, roof + 0.012f), ComponentCategory.Wing, detail.PaintHex);
            return;
        }
        var lipY = surface.Y(Math.Clamp(detail.TrunkT, 0.84f, 0.93f));
        var lipZ = surface.Roof(0.90f);
        var lip = AddPaintObj(project, "Lip spoiler", Box(detail.Width * 0.50f, 0.045f, 0.016f, 0f, lipY, lipZ + 0.008f), ComponentCategory.Wing, detail.PaintHex);
        Tag(lip, CustomId(vehicle, "lip-spoiler"), vehicle + " — Lip Spoiler");
    }

    private static void AddRoofRails(BmsProject project, BlueprintBodySurface surface)
    {
        var t0 = surface.Detail.RoofStartT;
        var t1 = surface.Detail.ThreeBox ? surface.Detail.RoofEndT : Math.Max(surface.Detail.RoofEndT, 0.84f);
        AddChrome(project, "Roof rail L", RailMesh(surface, t0, t1, 1f), "#C5CED6");
        AddChrome(project, "Roof rail R", RailMesh(surface, t0, t1, -1f), "#C5CED6");
    }

    private static EditableMesh RailMesh(BlueprintBodySurface surface, float t0, float t1, float sign)
    {
        var mesh = new EditableMesh();
        const int steps = 16;
        var ids = new int[steps + 1, 4];
        for (var i = 0; i <= steps; i++)
        {
            var t = t0 + (t1 - t0) * (i / (float)steps);
            var y = surface.Y(t);
            var z = surface.Roof(t) + 0.028f;
            var x = sign * surface.CabinHalf(t) * 0.72f;
            ids[i, 0] = mesh.AddVertex(new Vector3(x - 0.012f, y, z));
            ids[i, 1] = mesh.AddVertex(new Vector3(x + 0.012f, y, z));
            ids[i, 2] = mesh.AddVertex(new Vector3(x + 0.012f, y, z + 0.016f));
            ids[i, 3] = mesh.AddVertex(new Vector3(x - 0.012f, y, z + 0.016f));
        }
        for (var i = 0; i < steps; i++)
        for (var k = 0; k < 4; k++)
            mesh.AddFace(ids[i, k], ids[i, (k + 1) % 4], ids[i + 1, (k + 1) % 4], ids[i + 1, k]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddArchLips(BmsProject project, BlueprintBodySurface surface)
    {
        foreach (var axle in new[] { surface.Detail.FrontAxleT, surface.Detail.RearAxleT })
        {
            AddPaint(project, "Arch lip L", ArchLipMesh(surface, axle, 1f), ComponentCategory.Fender, surface.Detail.PaintHex);
            AddPaint(project, "Arch lip R", ArchLipMesh(surface, axle, -1f), ComponentCategory.Fender, surface.Detail.PaintHex);
        }
    }

    private static EditableMesh ArchLipMesh(BlueprintBodySurface surface, float axleT, float sign)
    {
        var mesh = new EditableMesh();
        const int steps = 26;
        var radius = surface.Detail.WheelRadius * 1.13f;
        var axleY = surface.Y(axleT);
        var half = surface.HalfWidth(axleT);
        var ids = new int[steps + 1, 3];
        for (var i = 0; i <= steps; i++)
        {
            var a = MathF.PI * (0.05f + 0.90f * (i / (float)steps));
            var y = axleY + MathF.Cos(a) * radius;
            var z = surface.Detail.WheelRadius + MathF.Sin(a) * radius;
            ids[i, 0] = mesh.AddVertex(new Vector3(sign * (half - 0.006f), y, z));
            ids[i, 1] = mesh.AddVertex(new Vector3(sign * (half + 0.018f), y, z + 0.004f));
            ids[i, 2] = mesh.AddVertex(new Vector3(sign * (half + 0.010f), y, z - 0.012f));
        }
        for (var i = 0; i < steps; i++)
        {
            if (sign > 0f)
            {
                mesh.AddFace(ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]);
                mesh.AddFace(ids[i, 1], ids[i + 1, 1], ids[i + 1, 2], ids[i, 2]);
            }
            else
            {
                mesh.AddFace(ids[i, 0], ids[i, 1], ids[i + 1, 1], ids[i + 1, 0]);
                mesh.AddFace(ids[i, 1], ids[i, 2], ids[i + 1, 2], ids[i + 1, 1]);
            }
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh ArchClad(BlueprintBodySurface surface, float axleT, float half, float sign)
    {
        var mesh = new EditableMesh();
        const int steps = 18;
        var radius = surface.Detail.WheelRadius * 1.16f;
        var axleY = surface.Y(axleT);
        var ids = new int[steps + 1, 2];
        for (var i = 0; i <= steps; i++)
        {
            var a = MathF.PI * (0.10f + 0.80f * (i / (float)steps));
            var y = axleY + MathF.Cos(a) * radius;
            var z = surface.Detail.WheelRadius + MathF.Sin(a) * radius;
            ids[i, 0] = mesh.AddVertex(new Vector3(sign * (half - 0.01f), y, z));
            ids[i, 1] = mesh.AddVertex(new Vector3(sign * (half + 0.020f), y, z));
        }
        for (var i = 0; i < steps; i++)
        {
            if (sign > 0f) mesh.AddFace(ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]);
            else mesh.AddFace(ids[i, 0], ids[i, 1], ids[i + 1, 1], ids[i + 1, 0]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddPanelSeams(BmsProject project, BlueprintBodySurface surface)
    {
        AddSeam(project, surface, 0.10f);
        AddSeam(project, surface, surface.CabinStart);
        AddSeam(project, surface, surface.CabinEnd);
        AddCharacterLine(project, surface);
    }

    private static void AddCharacterLine(BmsProject project, BlueprintBodySurface surface)
    {
        var meshL = new EditableMesh();
        var meshR = new EditableMesh();
        const int steps = 36;
        var prevL = -1;
        var prevR = -1;
        for (var i = 0; i <= steps; i++)
        {
            var t = 0.12f + 0.76f * (i / (float)steps);
            var y = surface.Y(t);
            var belt = surface.InCabin(t) ? surface.Belt(t) : surface.Deck(t) - 0.04f;
            var z = Math.Max(belt - 0.05f, surface.ArchLip(y) + 0.04f);
            var hitL = surface.ProjectOntoBodySurface(surface.HalfWidth(t), y, z);
            var hitR = surface.ProjectOntoBodySurface(-surface.HalfWidth(t), y, z);
            var a = meshL.AddVertex(hitL.Point + hitL.Normal * 0.003f);
            var b = meshL.AddVertex(hitL.Point + hitL.Normal * 0.003f + new Vector3(0f, 0f, 0.007f));
            var c = meshR.AddVertex(hitR.Point + hitR.Normal * 0.003f);
            var d = meshR.AddVertex(hitR.Point + hitR.Normal * 0.003f + new Vector3(0f, 0f, 0.007f));
            if (prevL >= 0)
            {
                meshL.AddFace(prevL, a, b, prevL + 1);
                meshR.AddFace(prevR, prevR + 1, d, c);
            }
            prevL = a;
            prevR = c;
        }
        meshL.RecalculateAll();
        meshR.RecalculateAll();
        AddTrim(project, "Character line L", meshL, ComponentCategory.BodyShell, "#1A1C20");
        AddTrim(project, "Character line R", meshR, ComponentCategory.BodyShell, "#1A1C20");
    }

    private static void AddSeam(BmsProject project, BlueprintBodySurface surface, float t)
    {
        var half = surface.HalfWidth(t) * 0.82f;
        var z = surface.Deck(t) + 0.004f;
        var y = surface.Y(t);
        AddTrim(project, "Panel seam", Box(half * 1.65f, 0.005f, 0.004f, 0f, y, z), ComponentCategory.BodyShell, "#101214");
    }

    private static SceneObject AddKidney(BmsProject project, BlueprintBodySurface surface, string name, float x, float z, string surround)
    {
        var seat = surface.FasciaPoint(true, x, z);
        var normal = surface.FasciaNormal(true, x, z);
        var mesh = KidneyAssembly(seat + normal * 0.006f, normal, surround == "#C4A46A" ? 0.188f : 0.180f);
        AddChrome(project, name + " surround", mesh.Surround, surround);
        AddTrim(project, name, mesh.Well, ComponentCategory.Radiator, "#101214");
        foreach (var slat in mesh.Slats)
            AddTrim(project, name + " slat", slat, ComponentCategory.Radiator, "#2A2E34");
        return project.Objects[^1];
    }

    private static (EditableMesh Surround, EditableMesh Well, List<EditableMesh> Slats) KidneyAssembly(Vector3 origin, Vector3 normal, float rx)
    {
        var surround = new EditableMesh();
        var well = new EditableMesh();
        var slats = new List<EditableMesh>();
        const int segs = 22;
        var rz = rx * 0.78f;
        var outer = new int[segs];
        var inner = new int[segs];
        var n = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : -Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, n));
        if (right.LengthSquared() < 1e-6f) right = Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(n, right));
        for (var i = 0; i < segs; i++)
        {
            var a = i * MathF.Tau / segs;
            // Wide-top kidney: stretch the upper half.
            var sx = MathF.Cos(a) * rx * (MathF.Sin(a) > 0f ? 1.08f : 0.96f);
            var sz = MathF.Sin(a) * rz;
            outer[i] = surround.AddVertex(origin + right * sx + up * sz + n * 0.004f);
            inner[i] = surround.AddVertex(origin + right * sx * 0.82f + up * sz * 0.82f - n * 0.012f);
        }
        for (var i = 0; i < segs; i++)
        {
            var k = (i + 1) % segs;
            surround.AddFace(outer[i], outer[k], inner[k], inner[i]);
        }
        surround.RecalculateAll();

        var wellIds = new int[segs];
        for (var i = 0; i < segs; i++)
        {
            var a = i * MathF.Tau / segs;
            wellIds[i] = well.AddVertex(origin + right * MathF.Cos(a) * rx * 0.78f + up * MathF.Sin(a) * rz * 0.78f - n * 0.018f);
        }
        var c = well.AddVertex(origin - n * 0.022f);
        for (var i = 0; i < segs; i++)
            well.AddFace(c, wellIds[i], wellIds[(i + 1) % segs]);
        well.RecalculateAll();

        for (var i = -4; i <= 4; i++)
        {
            var slat = new EditableMesh();
            var cx = origin + right * (i * rx * 0.16f) - n * 0.010f;
            slat.AddVertex(cx - right * 0.005f - up * rz * 0.62f);
            slat.AddVertex(cx + right * 0.005f - up * rz * 0.62f);
            slat.AddVertex(cx + right * 0.005f + up * rz * 0.62f);
            slat.AddVertex(cx - right * 0.005f + up * rz * 0.62f);
            slat.AddFace(0, 1, 2, 3);
            slat.RecalculateAll();
            slats.Add(slat);
        }
        return (surround, well, slats);
    }

    private static SceneObject AddDoubleArchGrille(BmsProject project, BlueprintBodySurface surface, float noseHalf, float z)
    {
        var seat = surface.FasciaPoint(true, 0f, z);
        var normal = surface.FasciaNormal(true, 0f, z);
        var surround = DoubleArchSurround(seat + normal * 0.010f, normal, Math.Min(noseHalf * 1.05f, 0.86f), surface.Detail.BodyClass is "SUV" ? 0.32f : 0.24f);
        AddChrome(project, "Front grille surround", surround, surface.Detail.AccentHex);
        AddTrim(project, "Front grille", FasciaPatch(surface, noseHalf * 0.62f, 0.16f, 0f, z, "#101214"), ComponentCategory.Radiator, "#101214");
        for (var row = -3; row <= 3; row++)
        for (var col = -6; col <= 6; col++)
        {
            var gx = col * 0.046f;
            var gz = z + row * 0.028f + (col & 1) * 0.010f;
            if (MathF.Abs(gx) > noseHalf * 0.52f) continue;
            var cell = surface.FasciaPoint(true, gx, gz) + surface.FasciaNormal(true, gx, gz) * 0.004f;
            AddTrim(project, "Front grille mesh", Box(0.016f, 0.008f, 0.012f, cell.X, cell.Y, cell.Z), ComponentCategory.Radiator, "#2C3138");
        }
        return project.Objects[^1];
    }

    private static EditableMesh HexSurround(Vector3 origin, Vector3 normal, float w, float h)
    {
        var mesh = new EditableMesh();
        var n = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : -Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, n));
        if (right.LengthSquared() < 1e-6f) right = Vector3.UnitX;
        var up = Vector3.UnitZ;
        var hw = w * 0.5f;
        var hh = h * 0.5f;
        Vector3[] outer =
        [
            origin + right * -hw * 0.70f + up * hh + n * 0.006f,
            origin + right * hw * 0.70f + up * hh + n * 0.006f,
            origin + right * hw + n * 0.006f,
            origin + right * hw * 0.76f - up * hh + n * 0.006f,
            origin + right * -hw * 0.76f - up * hh + n * 0.006f,
            origin + right * -hw + n * 0.006f
        ];
        var ids = outer.Select(p => mesh.AddVertex(p)).ToArray();
        var inner = outer.Select(p => mesh.AddVertex(origin + (p - origin) * 0.82f - n * 0.012f)).ToArray();
        for (var i = 0; i < outer.Length; i++)
            mesh.AddFace(ids[i], ids[(i + 1) % ids.Length], inner[(i + 1) % ids.Length], inner[i]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static SceneObject AddSportGrille(BmsProject project, BlueprintBodySurface surface, float noseHalf, float z)
    {
        var seat = surface.FasciaPoint(true, 0f, z + 0.06f);
        var normal = surface.FasciaNormal(true, 0f, z + 0.06f);
        AddChrome(project, "Upper grille surround", HexSurround(seat + normal * 0.008f, normal, noseHalf * 0.78f, 0.12f), surface.Detail.AccentHex);
        AddTrim(project, "Upper grille", FasciaPatch(surface, noseHalf * 0.56f, 0.08f, 0f, z + 0.06f, "#101214"), ComponentCategory.Radiator, "#101214");
        var bar = seat + normal * 0.012f;
        AddChrome(project, "Grille wing bar", Box(noseHalf * 0.52f, 0.012f, 0.014f, bar.X, bar.Y, bar.Z));
        AddBadge(project, surface, 0f, seat.Y, z + 0.06f, 0.036f, round: false);
        return project.Objects[^1];
    }

    private static void AddHexIntake(BmsProject project, BlueprintBodySurface surface, float w, float z)
    {
        AddTrim(project, "Lower intake", FasciaPatch(surface, w, 0.12f, 0f, z, "#101214"), ComponentCategory.Bumper, "#101214");
        for (var i = -3; i <= 3; i++)
        {
            var cell = surface.FasciaPoint(true, 0f, z + i * 0.014f) + surface.FasciaNormal(true, 0f, z) * 0.006f;
            AddTrim(project, "Lower intake slat", Box(w * 0.86f, 0.008f, 0.007f, cell.X, cell.Y, cell.Z), ComponentCategory.Bumper, "#2A2E34");
        }
    }

    private static SceneObject AddFogPod(BmsProject project, BlueprintBodySurface surface, float x)
    {
        var seat = surface.FasciaPoint(true, x, 0.30f);
        var normal = surface.FasciaNormal(true, x, 0.30f);
        var bezel = seat + normal * 0.006f;
        AddTrim(project, "Fog bezel", Cylinder(0.046f, 0.016f, bezel.X, bezel.Y, bezel.Z), ComponentCategory.Bumper, "#1A1C20");
        var lens = seat + normal * 0.014f;
        return AddTrimObj(project, "Fog lamp", Cylinder(0.030f, 0.012f, lens.X, lens.Y, lens.Z), ComponentCategory.Headlight, "#E8EEF5");
    }

    private static SceneObject AddBadge(BmsProject project, BlueprintBodySurface surface, float x, float y, float z, float radius, bool round)
    {
        Vector3 seat;
        Vector3 normal;
        if (round)
        {
            var hit = surface.ProjectOntoBodySurface(x, y, z);
            seat = hit.Point;
            normal = hit.Normal.Z < 0.2f ? Vector3.UnitZ : hit.Normal;
        }
        else
        {
            seat = surface.FasciaPoint(true, x, z);
            normal = surface.FasciaNormal(true, x, z);
        }
        var p = seat + normal * 0.008f;
        var mesh = Cylinder(radius, 0.012f, p.X, p.Y, p.Z);
        return AddChrome(project, round ? "Hood badge" : "Grille badge", mesh, surface.Detail.AccentHex);
    }

    private static SceneObject AddWrapLamp(BmsProject project, BlueprintBodySurface surface, string name, BlueprintDetailBox box, bool front, bool left)
    {
        var detail = surface.Detail;
        var detected = box.Width >= 0.06f && box.Height >= 0.03f && box.Width <= 0.40f;
        var w = front ? 0.32f : 0.30f;
        var h = front ? 0.11f : 0.12f;
        var half = surface.HalfWidth(front ? 0.08f : 0.92f);
        var sign = left ? 1f : -1f;
        var x = sign * half * 0.52f;
        var fasciaZ = front ? surface.Deck(0.04f) : surface.Deck(0.96f);
        // Keep lamps on the upright fascia. A mapped height near the hood edge collapses them into a slit.
        var fallbackZ = front
            ? Math.Clamp(fasciaZ * 0.62f, 0.48f, Math.Max(0.52f, fasciaZ - 0.10f))
            : Math.Clamp(fasciaZ * 0.72f, 0.58f, Math.Max(0.62f, fasciaZ - 0.08f));
        var z = fallbackZ;

        var housing = ConformLamp(surface, w, h, x, z, front, left, inset: 0.004f);
        AddTrim(project, name + " housing", housing, front ? ComponentCategory.Headlight : ComponentCategory.Taillight, front ? "#1A1E24" : "#6E1016");
        var lens = Make(project, name + " lens", ConformLamp(surface, w * 0.88f, h * 0.72f, x, z, front, left, inset: 0.010f),
            front ? ComponentCategory.Headlight : ComponentCategory.Taillight,
            front ? "Glass" : "Taillight",
            front ? "#E7F1F8" : "#D01822",
            0.04f, 0.08f, 0.55f, front ? 0.55f : 1f);
        lens.TwoSided = true;

        Vector3 Seat(float sx, float sz, float lift)
        {
            var hit = LampSeat(surface, sx, sz, front);
            return hit.Point + hit.Normal * lift;
        }

        if (front)
        {
            var pL = Seat(x + sign * -w * 0.12f, z, 0.016f);
            var pR = Seat(x + sign * w * 0.14f, z, 0.016f);
            var drl = Seat(x, z + h * 0.28f, 0.014f);
            AddTrim(project, name + " projector L", Cylinder(0.026f, 0.012f, pL.X, pL.Y, pL.Z), ComponentCategory.Headlight, "#D5DDE6");
            AddTrim(project, name + " projector R", Cylinder(0.026f, 0.012f, pR.X, pR.Y, pR.Z), ComponentCategory.Headlight, "#D5DDE6");
            AddTrim(project, name + " DRL", Box(w * 0.62f, 0.008f, 0.010f, drl.X, drl.Y, drl.Z), ComponentCategory.Headlight, "#F4F7FA");
        }
        else
        {
            var led = Seat(x, z + h * 0.16f, 0.012f);
            var rev = Seat(x - sign * w * 0.16f, z - h * 0.08f, 0.012f);
            AddTrim(project, name + " LED", Box(w * 0.62f, 0.008f, 0.010f, led.X, led.Y, led.Z), ComponentCategory.Taillight, "#FF3A3A");
            AddTrim(project, name + " reverse", Box(w * 0.16f, 0.008f, h * 0.22f, rev.X, rev.Y, rev.Z), ComponentCategory.Taillight, "#E8EEF2");
        }
        return project.Objects.First(o => o.Name.StartsWith(name + " housing", StringComparison.Ordinal));
    }

    private static (Vector3 Point, Vector3 Normal) LampSeat(BlueprintBodySurface surface, float x, float z, bool front)
    {
        var half = surface.HalfWidth(front ? 0.08f : 0.92f);
        var edge = Math.Clamp(MathF.Abs(x) / Math.Max(0.2f, half), 0f, 1f);
        if (edge < 0.92f)
        {
            var p = surface.FasciaPoint(front, x, z);
            return (p, surface.FasciaNormal(front, x, z));
        }
        // Outer lamp edge wraps onto the fender instead of floating past the corner.
        var t = front ? 0.045f + (edge - 0.78f) * 0.18f : 0.955f - (edge - 0.78f) * 0.18f;
        var y = surface.Y(t);
        var sideX = MathF.Sign(x == 0f ? 1f : x) * surface.HalfWidth(t);
        return surface.ProjectOntoBodySurface(sideX, y, z);
    }

    private static EditableMesh ConformLamp(BlueprintBodySurface surface, float w, float h, float cx, float cz, bool front, bool left, float inset)
    {
        var mesh = new EditableMesh();
        const int cols = 8;
        const int rows = 5;
        var sign = left ? 1f : -1f;
        var grid = new int[rows + 1, cols + 1];
        for (var r = 0; r <= rows; r++)
        {
            for (var c = 0; c <= cols; c++)
            {
                var u = c / (float)cols * 2f - 1f;
                var v = r / (float)rows * 2f - 1f;
                // Soft lamp outline, wider toward the outer corner.
                var ou = u * (0.92f + 0.08f * (sign * u > 0f ? 1f : 0f));
                var ov = v * (1f - 0.18f * u * u);
                var x = cx + ou * w * 0.5f;
                var z = cz + ov * h * 0.5f;
                var seat = LampSeat(surface, x, z, front);
                grid[r, c] = mesh.AddVertex(seat.Point + seat.Normal * inset);
            }
        }
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
        {
            if (front) mesh.AddFace(grid[r, c], grid[r, c + 1], grid[r + 1, c + 1], grid[r + 1, c]);
            else mesh.AddFace(grid[r, c], grid[r + 1, c], grid[r + 1, c + 1], grid[r, c + 1]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh FasciaPatch(BlueprintBodySurface surface, float width, float height, float cx, float cz, string _)
    {
        var mesh = new EditableMesh();
        const int cols = 10;
        const int rows = 4;
        var grid = new int[rows + 1, cols + 1];
        for (var r = 0; r <= rows; r++)
        for (var c = 0; c <= cols; c++)
        {
            var x = cx + (c / (float)cols * 2f - 1f) * width * 0.5f;
            var z = cz + (r / (float)rows * 2f - 1f) * height * 0.5f;
            var p = surface.FasciaPoint(true, x, z);
            var n = surface.FasciaNormal(true, x, z);
            grid[r, c] = mesh.AddVertex(p + n * 0.004f);
        }
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            mesh.AddFace(grid[r, c], grid[r, c + 1], grid[r + 1, c + 1], grid[r + 1, c]);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh DoubleArchSurround(Vector3 origin, Vector3 normal, float w, float h)
    {
        var mesh = new EditableMesh();
        var n = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : -Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, n));
        if (right.LengthSquared() < 1e-6f) right = Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(n, right));
        const int segs = 28;
        var outer = new int[segs];
        var inner = new int[segs];
        for (var i = 0; i < segs; i++)
        {
            var a = i * MathF.Tau / segs;
            var sx = MathF.Cos(a);
            var sz = MathF.Sin(a);
            // Double-arch: pinch the top center and lift the two shoulders.
            var arch = sz > 0f ? 0.10f * MathF.Cos(sx * MathF.PI) : 0f;
            var px = sx * w * 0.5f * (sz > 0.2f ? 0.92f : 1f);
            var pz = sz * h * 0.5f + arch * h;
            outer[i] = mesh.AddVertex(origin + right * px + up * pz);
            inner[i] = mesh.AddVertex(origin + right * px * 0.86f + up * (pz * 0.78f) - n * 0.016f);
        }
        for (var i = 0; i < segs; i++)
        {
            var k = (i + 1) % segs;
            mesh.AddFace(outer[i], outer[k], inner[k], inner[i]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static SceneObject AddScoop(BmsProject project, BlueprintBodySurface surface, float t)
    {
        var y = surface.Y(t);
        var z = surface.Roof(t);
        var hit = surface.ProjectOntoBodySurface(0f, y, z);
        var scoop = AddPaintObj(project, "Hood scoop", ScoopMesh(hit.Point.Y, hit.Point.Z), ComponentCategory.Hood, surface.Detail.PaintHex);
        AddTrim(project, "Scoop mouth", Box(0.24f, 0.03f, 0.045f, 0f, hit.Point.Y - 0.16f, hit.Point.Z + 0.045f), ComponentCategory.Hood, "#141618");
        return scoop;
    }

    private static SceneObject AddVent(BmsProject project, BlueprintBodySurface surface, float x, float t)
    {
        var hit = surface.ProjectOntoBodySurface(x, surface.Y(t), surface.Roof(t));
        var vent = AddTrimObj(project, "Hood vent", Box(0.15f, 0.20f, 0.012f, hit.Point.X, hit.Point.Y, hit.Point.Z + 0.004f), ComponentCategory.Hood, "#141618");
        AddTrim(project, "Hood vent lip", Box(0.16f, 0.016f, 0.016f, hit.Point.X, hit.Point.Y - 0.09f, hit.Point.Z + 0.010f), ComponentCategory.Hood, "#2A2E34");
        return vent;
    }

    private static SceneObject AddDiffuser(BmsProject project, BlueprintBodySurface surface)
    {
        var mesh = new EditableMesh();
        const int steps = 14;
        var half = surface.HalfWidth(0.96f) * 0.62f;
        var ids = new int[steps + 1, 2];
        for (var i = 0; i <= steps; i++)
        {
            var u = i / (float)steps * 2f - 1f;
            var x = u * half;
            var lower = surface.FasciaPoint(false, x, 0.16f);
            var upper = surface.FasciaPoint(false, x, 0.28f);
            ids[i, 0] = mesh.AddVertex(lower + new Vector3(0f, -0.006f, 0f));
            ids[i, 1] = mesh.AddVertex(upper + new Vector3(0f, 0.004f, 0f));
        }
        for (var i = 0; i < steps; i++)
            mesh.AddFace(ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]);
        mesh.RecalculateAll();
        var diffuser = AddTrimObj(project, "Diffuser", mesh, ComponentCategory.Bumper, "#141618");
        for (var i = -2; i <= 2; i++)
        {
            var x = i * half * 0.28f;
            var seat = surface.FasciaPoint(false, x, 0.22f);
            AddTrim(project, "Diffuser strake", Box(0.010f, 0.028f, 0.055f, x, seat.Y - 0.004f, seat.Z), ComponentCategory.Bumper, "#1C1E22");
        }
        return diffuser;
    }

    private static void AddMirror(BmsProject project, BlueprintBodySurface surface, string name, float x, float y, float z, float sign)
    {
        var hit = surface.ProjectOntoBodySurface(x, y, z);
        AddPaint(project, name + " sail", Box(0.05f, 0.06f, 0.04f, hit.Point.X + sign * 0.01f, hit.Point.Y, hit.Point.Z), ComponentCategory.Mirror, surface.Detail.PaintHex);
        AddPaint(project, name, RoundedBox(0.08f, 0.14f, 0.085f, hit.Point.X + sign * 0.09f, hit.Point.Y + 0.01f, hit.Point.Z + 0.01f), ComponentCategory.Mirror, surface.Detail.PaintHex);
        AddTrim(project, name + " glass", Box(0.008f, 0.11f, 0.058f, hit.Point.X + sign * 0.125f, hit.Point.Y + 0.02f, hit.Point.Z + 0.01f), ComponentCategory.Mirror, "#9AA7B2");
    }

    private static void AddHandle(BmsProject project, BlueprintBodySurface surface, float t, float z, float sign)
    {
        var hit = surface.ProjectOntoBodySurface(sign * surface.HalfWidth(t), surface.Y(t), z);
        AddChrome(project, "Handle", Box(0.012f, 0.09f, 0.018f, hit.Point.X + sign * 0.006f, hit.Point.Y, hit.Point.Z));
    }

    private static EditableMesh ConformBox(BlueprintBodySurface surface, float sx, float sy, float sz, float x, float y, float z, bool nose)
    {
        var hit = surface.ProjectOntoBodySurface(x, y, z);
        var mesh = Box(sx, sy, sz, hit.Point.X, hit.Point.Y + (nose ? -0.004f : 0.004f), hit.Point.Z);
        return mesh;
    }

    private static EditableMesh ScoopMesh(float y, float z)
    {
        var mesh = new EditableMesh();
        var w = 0.17f;
        var pts = new[]
        {
            new Vector3(-w, y - 0.16f, z + 0.006f), new Vector3(w, y - 0.16f, z + 0.006f),
            new Vector3(w, y + 0.15f, z + 0.014f), new Vector3(-w, y + 0.15f, z + 0.014f),
            new Vector3(-w * 0.80f, y - 0.18f, z + 0.078f), new Vector3(w * 0.80f, y - 0.18f, z + 0.078f),
            new Vector3(w * 0.80f, y + 0.15f, z + 0.055f), new Vector3(-w * 0.80f, y + 0.15f, z + 0.055f)
        };
        foreach (var p in pts) mesh.AddVertex(p);
        mesh.AddFace(4, 5, 6, 7);
        mesh.AddFace(0, 4, 7, 3);
        mesh.AddFace(1, 2, 6, 5);
        mesh.AddFace(0, 1, 5, 4);
        mesh.AddFace(3, 7, 6, 2);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh WingBlade(float width, float y, float z)
    {
        var mesh = new EditableMesh();
        var hw = width * 0.5f;
        mesh.AddVertex(new Vector3(-hw, y - 0.07f, z));
        mesh.AddVertex(new Vector3(hw, y - 0.07f, z));
        mesh.AddVertex(new Vector3(hw, y + 0.06f, z + 0.012f));
        mesh.AddVertex(new Vector3(-hw, y + 0.06f, z + 0.012f));
        mesh.AddVertex(new Vector3(-hw, y - 0.07f, z + 0.016f));
        mesh.AddVertex(new Vector3(hw, y - 0.07f, z + 0.016f));
        mesh.AddVertex(new Vector3(hw, y + 0.06f, z + 0.028f));
        mesh.AddVertex(new Vector3(-hw, y + 0.06f, z + 0.028f));
        mesh.AddFace(4, 5, 6, 7);
        mesh.AddFace(0, 3, 2, 1);
        mesh.AddFace(0, 1, 5, 4);
        mesh.AddFace(3, 7, 6, 2);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh ExhaustTip(float radius, float depth, float x, float y, float z)
    {
        var mesh = new EditableMesh();
        const int segs = 16;
        var a = new int[segs];
        var b = new int[segs];
        var inner = new int[segs];
        for (var i = 0; i < segs; i++)
        {
            var ang = i * MathF.Tau / segs;
            var cx = MathF.Cos(ang);
            var cz = MathF.Sin(ang);
            a[i] = mesh.AddVertex(new Vector3(x + cx * radius, y - depth * 0.35f, z + cz * radius));
            b[i] = mesh.AddVertex(new Vector3(x + cx * radius, y + depth * 0.45f, z + cz * radius));
            inner[i] = mesh.AddVertex(new Vector3(x + cx * radius * 0.62f, y + depth * 0.45f, z + cz * radius * 0.62f));
        }
        for (var i = 0; i < segs; i++)
        {
            var n = (i + 1) % segs;
            mesh.AddFace(a[i], a[n], b[n], b[i]);
            mesh.AddFace(b[i], b[n], inner[n], inner[i]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Loft(Vector3[][] rings, float t0, float t1)
    {
        var mesh = new EditableMesh();
        var stations = rings.Length;
        var i0 = Math.Clamp((int)Math.Round(t0 * (stations - 1)), 0, stations - 2);
        var i1 = Math.Clamp((int)Math.Round(t1 * (stations - 1)), i0 + 1, stations - 1);
        var ring = rings[0].Length;
        for (var i = i0; i <= i1; i++)
        {
            foreach (var p in rings[i])
                mesh.AddVertex(p);
        }
        var rows = i1 - i0;
        for (var r = 0; r < rows; r++)
        {
            for (var k = 0; k < ring; k++)
            {
                var a = r * ring + k;
                var b = r * ring + (k + 1) % ring;
                var c = (r + 1) * ring + (k + 1) % ring;
                var d = (r + 1) * ring + k;
                AddOutward(mesh, a, d, c, b);
            }
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static void OrientOutward(EditableMesh mesh, Vector3 inside)
    {
        foreach (var face in mesh.Faces)
        {
            if (face.Indices.Count < 3) continue;
            var p0 = mesh.Vertices[face.Indices[0]].Position;
            var p1 = mesh.Vertices[face.Indices[1]].Position;
            var p2 = mesh.Vertices[face.Indices[2]].Position;
            var normal = Vector3.Cross(p1 - p0, p2 - p0);
            var centroid = (p0 + p1 + p2) / 3f;
            if (Vector3.Dot(normal, centroid - inside) < 0f) face.Indices.Reverse();
        }
    }

    private static void AddPaint(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, string hex) =>
        AddPaintObj(project, name, mesh, category, hex);

    private static SceneObject AddPaintObj(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, string hex) =>
        Make(project, name, mesh, category, "Paint", hex, 0.38f, 0.24f, 1f, 1f);

    private static void AddTrim(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, string hex) =>
        AddTrimObj(project, name, mesh, category, hex);

    private static SceneObject AddTrimObj(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, string hex) =>
        Make(project, name, mesh, category, "Trim", hex, 0.08f, 0.55f, 0.08f, 1f);

    private static SceneObject AddChrome(BmsProject project, string name, EditableMesh mesh, string hex = "#D4DAE2") =>
        Make(project, name, mesh, ComponentCategory.Unclassified, "Chrome", hex, 0.92f, 0.16f, 0.25f, 1f);

    private static SceneObject Make(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, string surface, string hex, float metallic, float roughness, float clearcoat, float opacity)
    {
        mesh.RecalculateAll();
        var obj = new SceneObject
        {
            Name = SceneGraph.UniqueName(project, name),
            Mesh = mesh,
            Category = category,
            CategoryManuallySet = true,
            Properties = ComponentPropertyFactory.Create(category),
            ClassificationReason = "Built from the uploaded blueprint silhouette.",
            Surface = surface,
            BaseColor = hex,
            Metallic = metallic,
            Roughness = roughness,
            Clearcoat = clearcoat,
            Opacity = opacity,
            Gloss = 1f - roughness,
            TwoSided = surface == "Glass"
        };
        project.Objects.Add(obj);
        return obj;
    }

    private static void Tag(SceneObject obj, string id, string label)
    {
        obj.FixtureId = id;
        obj.ClassificationReason = label;
    }

    private static void TagFrom(BmsProject project, int start, string id, string label)
    {
        for (var i = start; i < project.Objects.Count; i++)
            Tag(project.Objects[i], id, label);
    }

    private static string VehicleLabel(BlueprintDetail detail)
    {
        var name = Path.GetFileNameWithoutExtension(detail.SourcePath ?? "").Replace('_', ' ').Trim();
        if (name.Contains("m5", StringComparison.OrdinalIgnoreCase)) return "BMW M5 CS";
        if (name.Contains("alpina", StringComparison.OrdinalIgnoreCase)) return "Alpina B5";
        if (name.Contains("qx60", StringComparison.OrdinalIgnoreCase) || name.Contains("infiniti", StringComparison.OrdinalIgnoreCase)) return "Infiniti QX60";
        if (name.Contains("wrx", StringComparison.OrdinalIgnoreCase) || name.Contains("subaru", StringComparison.OrdinalIgnoreCase)) return "Subaru WRX STi";
        return string.IsNullOrWhiteSpace(name) ? "Blueprint " + detail.BodyClass : name;
    }

    private static string CustomId(string vehicle, string part) =>
        "custom_" + vehicle.ToLowerInvariant().Replace(' ', '_') + "_" + part;

    private static string AccentName(string hex) =>
        hex.Contains("C4A46A", StringComparison.OrdinalIgnoreCase) || hex.Contains("C4", StringComparison.OrdinalIgnoreCase) && hex.Contains("A4", StringComparison.OrdinalIgnoreCase)
            ? "Gold"
            : "Chrome";

    private static void AddOutward(EditableMesh mesh, int a, int b, int c, int d)
    {
        var p0 = mesh.Vertices[a].Position;
        var p1 = mesh.Vertices[b].Position;
        var p2 = mesh.Vertices[c].Position;
        var n = Vector3.Cross(p1 - p0, p2 - p0);
        var center = (p0 + p1 + p2 + mesh.Vertices[d].Position) * 0.25f;
        var outward = new Vector3(center.X, 0f, center.Z - 0.42f);
        if (Vector3.Dot(n, outward) < 0f) mesh.AddFace(a, d, c, b);
        else mesh.AddFace(a, b, c, d);
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static EditableMesh RoundedBox(float sx, float sy, float sz, float x, float y, float z) =>
        Box(sx, sy, sz, x, y, z);

    private static EditableMesh Box(float sx, float sy, float sz, float x, float y, float z)
    {
        var mesh = new EditableMesh();
        AddBoxInto(mesh, sx, sy, sz, x, y, z);
        mesh.RecalculateAll();
        return mesh;
    }

    private static void AddBoxInto(EditableMesh mesh, float sx, float sy, float sz, float x, float y, float z)
    {
        var hx = sx * 0.5f;
        var hy = sy * 0.5f;
        var hz = sz * 0.5f;
        var start = mesh.Vertices.Count;
        Vector3[] p =
        [
            new(x - hx, y - hy, z - hz), new(x + hx, y - hy, z - hz), new(x + hx, y + hy, z - hz), new(x - hx, y + hy, z - hz),
            new(x - hx, y - hy, z + hz), new(x + hx, y - hy, z + hz), new(x + hx, y + hy, z + hz), new(x - hx, y + hy, z + hz)
        ];
        foreach (var v in p) mesh.AddVertex(v);
        mesh.AddFace(start + 0, start + 3, start + 2, start + 1);
        mesh.AddFace(start + 4, start + 5, start + 6, start + 7);
        mesh.AddFace(start + 0, start + 1, start + 5, start + 4);
        mesh.AddFace(start + 1, start + 2, start + 6, start + 5);
        mesh.AddFace(start + 2, start + 3, start + 7, start + 6);
        mesh.AddFace(start + 3, start + 0, start + 4, start + 7);
    }

    private static EditableMesh Cylinder(float radius, float depth, float x, float y, float z)
    {
        var mesh = new EditableMesh();
        const int segs = 16;
        var a = new int[segs];
        var b = new int[segs];
        for (var i = 0; i < segs; i++)
        {
            var ang = i * MathF.Tau / segs;
            a[i] = mesh.AddVertex(new Vector3(x + MathF.Cos(ang) * radius, y - depth * 0.5f, z + MathF.Sin(ang) * radius));
            b[i] = mesh.AddVertex(new Vector3(x + MathF.Cos(ang) * radius, y + depth * 0.5f, z + MathF.Sin(ang) * radius));
        }
        for (var i = 0; i < segs; i++)
        {
            var n = (i + 1) % segs;
            mesh.AddFace(a[i], a[n], b[n], b[i]);
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Torus(float radius, float tube, float x, float y, float z)
    {
        var mesh = new EditableMesh();
        const int seg = 18;
        const int tubeSeg = 8;
        var ids = new int[seg, tubeSeg];
        for (var i = 0; i < seg; i++)
        {
            var a = i * MathF.Tau / seg;
            for (var j = 0; j < tubeSeg; j++)
            {
                var b = j * MathF.Tau / tubeSeg;
                ids[i, j] = mesh.AddVertex(new Vector3(
                    x + MathF.Cos(a) * (radius + MathF.Cos(b) * tube),
                    y + MathF.Sin(b) * tube,
                    z + MathF.Sin(a) * (radius + MathF.Cos(b) * tube)));
            }
        }
        for (var i = 0; i < seg; i++)
        {
            var ni = (i + 1) % seg;
            for (var j = 0; j < tubeSeg; j++)
            {
                var nj = (j + 1) % tubeSeg;
                mesh.AddFace(ids[i, j], ids[ni, j], ids[ni, nj], ids[i, nj]);
            }
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Clone(EditableMesh source)
    {
        var copy = new EditableMesh
        {
            Vertices = source.Vertices.Select(v => v.Clone()).ToList(),
            Faces = source.Faces.Select(f => f.Clone()).ToList()
        };
        copy.RecalculateAll();
        return copy;
    }
}
