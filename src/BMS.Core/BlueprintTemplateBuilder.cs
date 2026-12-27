// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Blueprint;
using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>
/// Builds a blueprint car by deforming a Blender starter body to the measured silhouettes,
/// then mounting Blender wheels and fixtures.
/// </summary>
public static class BlueprintTemplateBuilder
{
    public static string Build(BmsProject project, BlueprintAnalysis analysis, VehicleSpecs specs)
    {
        var request = VehicleBuilder.ToRequest(project.Blueprint, analysis, specs);
        var style = string.IsNullOrWhiteSpace(specs.BodyStyle) ? ClassifyStyle(analysis, specs, project.Blueprint?.SourceFileName) : specs.BodyStyle;
        var kind = KindFromStyle(style);
        var bodyFile = "body_" + kind + ".glb";
        if (!StudioAssets.Available(bodyFile))
            throw new InvalidOperationException("Starter body " + bodyFile + " is missing from this build.");

        project.Objects.RemoveAll(o => o.ClassificationReason == "Built by the Blueprint-to-Mod wizard.");
        var created = new List<SceneObject>();
        var parts = StudioAssets.Load(bodyFile);
        var complete = StudioAssets.IsCompleteVehicle(parts);
        foreach (var part in parts)
            created.Add(Add(project, PartName(part), CloneMesh(part.Mesh), CategoryFor(part), part, "Built by the Blueprint-to-Mod wizard."));

        if (!complete)
        {
            MountWheels(project, request, kind, created, "Built by the Blueprint-to-Mod wizard.");
            MountDefaultFixtures(project, created, "Built by the Blueprint-to-Mod wizard.");
        }
        var hasCabin = created.Any(o => o.Category == ComponentCategory.Seat || o.Name.Contains("interior", StringComparison.OrdinalIgnoreCase));
        if (specs.InteriorMode != InteriorBuildMode.EmptyCabin && !hasCabin)
            MountInterior(project, created);

        FitToBlueprint(project, specs, analysis.PaintHex);
        project.Specs = specs;
        project.ShowBlueprint = false;
        project.ShowJBeam = false;
        var body = created.Where(o => o.Category == ComponentCategory.BodyShell).OrderByDescending(o => o.Mesh.TriangleCount).FirstOrDefault();
        if (body != null) project.SelectOnly(body.Id);
        return $"Built a {style} from the blueprint using a clean {kind.Replace('_', ' ')} body, scaled to the measured size.";
    }

    public static string ClassifyStyle(BlueprintAnalysis analysis, VehicleSpecs specs, string? fileName)
    {
        var text = ((fileName ?? "") + " " + (specs.CarModelName ?? "")).ToLowerInvariant();
        if (ContainsAny(text, "citybus", "city bus", " bus")) return "Bus";
        if (ContainsAny(text, "sprinter", " van", "van ")) return "Van";
        if (ContainsAny(text, "f150", "f-150", "pickup", "truck")) return "Pickup";
        if (ContainsAny(text, "suv", "roamer")) return "SUV";
        if (ContainsAny(text, "lambo", "ferrari", "supercar")) return "Supercar";
        if (ContainsAny(text, "wrx", "impreza", "sedan", "civic", "pessima", "sunburst")) return "Sedan";
        if (ContainsAny(text, "coupe", "gtr", "mustang", "bx")) return "Coupe";
        if (ContainsAny(text, "hatch", "covet", "vivace")) return "Hatchback";

        var length = specs.LengthMm > 500 ? (float)(specs.LengthMm / 1000.0) : 4.6f;
        var height = specs.HeightMm > 400 ? (float)(specs.HeightMm / 1000.0) : 1.45f;
        if (analysis.SideSpanX > 8 && analysis.SideSpanY > 8)
        {
            // Prefer the cleaned pixel ratio when calibration still includes leftover sheet marks.
            var pixelRatio = analysis.SideSpanY / (float)analysis.SideSpanX;
            if (pixelRatio > 0.18f && pixelRatio < 0.7f)
            {
                length = 1f;
                height = pixelRatio;
            }
        }
        var ratio = height / Math.Max(0.2f, length);
        var threeBox = ThreeBox(analysis);
        var hatch = HatchFromSide(analysis);
        var bed = BedDrop(analysis);
        if (ratio < 0.27f) return "Supercar";
        if (ratio < 0.36f && threeBox) return hatch ? "Coupe" : "Sedan";
        if (ratio < 0.37f && hatch) return "Hatchback";
        if (ratio < 0.36f) return "Sedan";
        if (ratio < 0.44f) return bed ? "Pickup" : "SUV";
        return length > 6.2f ? "Bus" : "Van";
    }

    public static void FitToBlueprint(BmsProject project, VehicleSpecs specs, string? paintHex, bool keepNativeSize = false)
    {
        if (keepNativeSize)
        {
            GroundProject(project);
            ApplyBlueprintPaint(project, paintHex);
            return;
        }

        var length = specs.LengthMm > 500 ? (float)(specs.LengthMm / 1000.0) : 0f;
        var width = specs.WidthMm > 400 ? (float)(specs.WidthMm / 1000.0) : 0f;
        var height = specs.HeightMm > 400 ? (float)(specs.HeightMm / 1000.0) : 0f;
        var bounds = CombinedProjectBounds(project, wheels: false);
        if (!bounds.IsEmpty && length > 0.5f && width > 0.4f && height > 0.4f)
        {
            // Never swap length and width: the long horizontal axis is always length.
            var longIsY = bounds.Size.Y >= bounds.Size.X;
            var meshLength = MathF.Max(bounds.Size.X, bounds.Size.Y);
            var meshWidth = MathF.Min(bounds.Size.X, bounds.Size.Y);
            var sLength = ClampScale(length / Math.Max(0.05f, meshLength));
            var sWidth = ClampScale(width / Math.Max(0.05f, meshWidth));
            var sHeight = ClampScale(height / Math.Max(0.05f, bounds.Size.Z));
            var sx = longIsY ? sWidth : sLength;
            var sy = longIsY ? sLength : sWidth;
            var sz = sHeight;
            foreach (var obj in project.Objects)
            {
                if (IsWheelPart(obj)) continue;
                foreach (var v in obj.Mesh.Vertices)
                    v.Position = new Vector3(v.Position.X * sx, v.Position.Y * sy, v.Position.Z * sz);
                obj.Mesh.RecalculateNormals();
                obj.Mesh.MarkDirty();
                obj.Mesh.RecalculateBounds();
            }

            var wheelScale = (sLength + sHeight) * 0.5f;
            foreach (var obj in project.Objects.Where(IsWheelPart))
            {
                obj.Mesh.RecalculateBounds();
                var c = obj.Mesh.Bounds.Center;
                foreach (var v in obj.Mesh.Vertices)
                {
                    var p = c + (v.Position - c) * wheelScale;
                    p.X = c.X * sx + (p.X - c.X);
                    p.Y = c.Y * sy + (p.Y - c.Y);
                    p.Z = c.Z * sz + (p.Z - c.Z);
                    v.Position = p;
                }
                obj.Mesh.RecalculateNormals();
                obj.Mesh.MarkDirty();
                obj.Mesh.RecalculateBounds();
            }
        }

        GroundProject(project);
        ApplyBlueprintPaint(project, paintHex);
    }

    public static void ApplyBlueprintPaint(BmsProject project, string? paintHex)
    {
        if (string.IsNullOrWhiteSpace(paintHex)) return;
        foreach (var obj in project.Objects)
        {
            if (obj.Surface != "Paint" && obj.Category is not (ComponentCategory.BodyShell or ComponentCategory.Door or ComponentCategory.Hood or ComponentCategory.Trunk or ComponentCategory.Bumper or ComponentCategory.Fender))
                continue;
            obj.BaseColor = paintHex;
            obj.Surface = "Paint";
            obj.Clearcoat = 1f;
        }
    }

    public static string BuildStarter(BmsProject project, string style)
    {
        var kind = KindFromStyle(style);
        var bodyFile = "body_" + kind + ".glb";
        if (!StudioAssets.Available(bodyFile))
            throw new InvalidOperationException("Starter body " + bodyFile + " is missing from this build.");

        var created = PlaceAsset(project, bodyFile, "Created by the Automation Style builder.");
        var body = created.FirstOrDefault(o => o.Category == ComponentCategory.BodyShell) ?? created[0];
        project.ShowBlueprint = false;
        project.ShowJBeam = false;
        project.SelectOnly(body.Id);
        return style + " artist car with paint, glass, wheels, and cabin.";
    }

    public static string KindFromStyle(string style) => style switch
    {
        "Coupe" => "sports_coupe",
        "Muscle" => "muscle",
        "Hatchback" => "hatchback",
        "SUV" => "suv",
        "Pickup Truck" or "Pickup" => "pickup",
        "Supercar" => "supercar",
        "Van" => "van_bus",
        "Bus" => "van_bus",
        "Off-Road" => "offroad",
        _ => "sedan"
    };

    private static float ClampScale(float value) => Math.Clamp(value, 0.88f, 1.15f);

    private static bool IsWheelPart(SceneObject obj) =>
        obj.Category is ComponentCategory.Wheel or ComponentCategory.Tire or ComponentCategory.Rim
        || obj.Surface == "Rubber";

    private static bool ContainsAny(string text, params string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool ThreeBox(BlueprintAnalysis analysis)
    {
        if (analysis.Side.Count < 6) return true;
        var ordered = analysis.Side.OrderBy(s => s.Station).ToList();
        var hood = ordered.Where(s => s.Station < 0.28f).Select(s => s.RoofZ).DefaultIfEmpty(0).Average();
        var cabin = ordered.Where(s => s.Station > 0.38f && s.Station < 0.62f).Select(s => s.RoofZ).DefaultIfEmpty(0).Average();
        var trunk = ordered.Where(s => s.Station > 0.78f).Select(s => s.RoofZ).DefaultIfEmpty(0).Average();
        return cabin > hood + 0.08f && trunk < cabin - 0.04f && trunk > hood * 0.7f;
    }

    private static bool HatchFromSide(BlueprintAnalysis analysis)
    {
        if (analysis.Side.Count < 6) return false;
        var ordered = analysis.Side.OrderBy(s => s.Station).ToList();
        var cabin = ordered.Where(s => s.Station > 0.4f && s.Station < 0.6f).Select(s => s.RoofZ).DefaultIfEmpty(1).Average();
        var tail = ordered.Where(s => s.Station > 0.85f).Select(s => s.RoofZ).DefaultIfEmpty(0).Average();
        return tail > cabin * 0.78f;
    }

    private static bool BedDrop(BlueprintAnalysis analysis)
    {
        if (analysis.Side.Count < 6) return false;
        var ordered = analysis.Side.OrderBy(s => s.Station).ToList();
        var cabin = ordered.Where(s => s.Station > 0.3f && s.Station < 0.5f).Select(s => s.RoofZ).DefaultIfEmpty(1).Average();
        var bed = ordered.Where(s => s.Station > 0.7f).Select(s => s.RoofZ).DefaultIfEmpty(1).Average();
        return bed < cabin * 0.78f;
    }

    private static Aabb CombinedProjectBounds(BmsProject project, bool wheels)
    {
        var box = Aabb.Empty;
        foreach (var obj in project.Objects)
        {
            if (!wheels && IsWheelPart(obj)) continue;
            obj.Mesh.RecalculateBounds();
            if (obj.Mesh.Bounds.IsEmpty) continue;
            box = box.IsEmpty ? obj.Mesh.Bounds : Aabb.Union(box, obj.Mesh.Bounds);
        }
        return box;
    }

    private static void GroundProject(BmsProject project)
    {
        var box = CombinedProjectBounds(project, wheels: true);
        if (box.IsEmpty || MathF.Abs(box.Min.Z) < 0.002f) return;
        foreach (var obj in project.Objects)
        {
            foreach (var v in obj.Mesh.Vertices)
                v.Position = new Vector3(v.Position.X, v.Position.Y, v.Position.Z - box.Min.Z);
            obj.Mesh.RecalculateBounds();
        }
    }

    public static string Classify(ReconstructionRequest request)
    {
        var ratio = request.Height / Math.Max(0.5f, request.Length);
        var roofFlat = RoofFlatness(request);
        var hood = HoodShare(request);
        if (ratio > 0.36f && roofFlat > 0.62f) return "van_bus";
        if (request.Length > 5.0f && HasBedDrop(request)) return "pickup";
        if (ratio > 0.33f) return request.Height > 1.72f ? "offroad" : "suv";
        if (ratio < 0.27f && hood > 0.28f) return "supercar";
        if (ratio < 0.30f) return "sports_coupe";
        if (Hatch(request)) return "hatchback";
        if (hood > 0.34f && ratio < 0.31f) return "muscle";
        return "sedan";
    }

    public static List<SceneObject> PlaceFixture(BmsProject project, FixtureDef def, Vector3 point, Vector3 normal, bool mirror, string reason)
    {
        var created = new List<SceneObject>();
        PlaceFixtureSide(project, created, def, point, normal, ComponentSide.Left, false, reason);
        if (mirror && def.Paired)
        {
            var twin = new Vector3(-point.X, point.Y, point.Z);
            var twinNormal = new Vector3(-normal.X, normal.Y, normal.Z);
            PlaceFixtureSide(project, created, def, twin, twinNormal, ComponentSide.Right, true, reason);
        }
        return created;
    }

    public static void MountGeneratedWheels(BmsProject project, FixtureDef def, float frontStation, float rearStation, float track, float radius, string reason)
    {
        var body = project.Objects.FirstOrDefault(o => o.Category == ComponentCategory.BodyShell) ?? project.Objects.FirstOrDefault();
        if (body == null) return;
        body.Mesh.RecalculateBounds();
        var b = body.Mesh.Bounds;
        var length = MathF.Max(0.4f, b.Size.Y);
        var frontY = b.Min.Y + Math.Clamp(frontStation, 0.08f, 0.45f) * length;
        var rearY = b.Min.Y + Math.Clamp(rearStation, 0.55f, 0.92f) * length;
        var halfTrack = (track > 0.4f ? track : b.Size.X * 0.86f) * 0.5f;
        if (!FixtureAvailable(def.File)) return;
        var template = LoadFixtureParts(def.File).Select(p => p.Mesh).DefaultIfEmpty(new EditableMesh()).First();
        template.RecalculateBounds();
        var scale = (radius > 0.08f ? radius : 0.33f) / Math.Max(0.05f, template.Bounds.Size.Z * 0.5f);
        project.Objects.RemoveAll(o => o.Category == ComponentCategory.Wheel || o.Category == ComponentCategory.Tire || o.Category == ComponentCategory.Rim);
        PlaceWheel(project, def.File, "Wheel FL", +halfTrack, frontY, scale, ComponentSide.Left, false, reason);
        PlaceWheel(project, def.File, "Wheel FR", -halfTrack, frontY, scale, ComponentSide.Right, true, reason);
        PlaceWheel(project, def.File, "Wheel RL", +halfTrack, rearY, scale, ComponentSide.Left, false, reason);
        PlaceWheel(project, def.File, "Wheel RR", -halfTrack, rearY, scale, ComponentSide.Right, true, reason);
    }

    public static void ReplaceWheels(BmsProject project, FixtureDef def, float size, float offset, string reason)
    {
        var hubs = project.Objects.Where(o => o.Category == ComponentCategory.Wheel)
            .GroupBy(o => o.FixtureGroup.Length > 0 ? o.FixtureGroup : o.Name)
            .Select(g => g.First())
            .ToList();
        var positions = hubs.Select(h => (h.Name, h.Transform.Translation, h.Properties.Side, h.Transform.Translation.X < 0)).ToList();
        if (positions.Count == 0)
        {
            var body = project.Objects.FirstOrDefault(o => o.Category == ComponentCategory.BodyShell);
            if (body == null) return;
            body.Mesh.RecalculateBounds();
            var b = body.Mesh.Bounds;
            var track = b.Size.X * 0.86f;
            var yf = b.Min.Y + b.Size.Y * 0.22f;
            var yr = b.Max.Y - b.Size.Y * 0.22f;
            positions.Add(("Wheel FL", new Vector3(+track * 0.5f, yf, 0), ComponentSide.Left, false));
            positions.Add(("Wheel FR", new Vector3(-track * 0.5f, yf, 0), ComponentSide.Right, true));
            positions.Add(("Wheel RL", new Vector3(+track * 0.5f, yr, 0), ComponentSide.Left, false));
            positions.Add(("Wheel RR", new Vector3(-track * 0.5f, yr, 0), ComponentSide.Right, true));
        }

        project.Objects.RemoveAll(o => o.Category == ComponentCategory.Wheel || o.Category == ComponentCategory.Tire || o.Category == ComponentCategory.Rim);
        foreach (var slot in positions)
        {
            var x = slot.Translation.X + MathF.Sign(slot.Translation.X == 0 ? 1 : slot.Translation.X) * offset;
            PlaceWheel(project, def.File, slot.Name, x, slot.Translation.Y, size, slot.Side, slot.Item4, reason);
        }
    }

    public static Vector3 AlignEuler(Vector3 outwardLocal, Vector3 normal)
    {
        var from = outwardLocal.LengthSquared() < 1e-8f ? -Vector3.UnitY : Vector3.Normalize(outwardLocal);
        var to = normal.LengthSquared() < 1e-8f ? from : Vector3.Normalize(normal);
        var q = FromTo(from, to);
        return QuaternionToEulerDegrees(q);
    }

    /// <summary>Aligns a mount-normalized fixture so local +Z follows the body normal and local +Y follows world up as closely as possible.</summary>
    public static Vector3 AlignMountEuler(Vector3 hitNormal)
    {
        var z = hitNormal.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(hitNormal);
        var worldUp = Vector3.UnitZ;
        var y = worldUp - z * Vector3.Dot(worldUp, z);
        if (y.LengthSquared() < 1e-6f)
            y = -Vector3.UnitY - z * Vector3.Dot(-Vector3.UnitY, z);
        y = Vector3.Normalize(y);
        var x = Vector3.Normalize(Vector3.Cross(y, z));
        y = Vector3.Cross(z, x);
        var basis = new Matrix4x4(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            0, 0, 0, 1);
        return QuaternionToEulerDegrees(Quaternion.CreateFromRotationMatrix(basis));
    }

    public static Vector3 MountPoint(Vector3 hitPoint, Vector3 hitNormal)
    {
        var n = hitNormal.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(hitNormal);
        return hitPoint + n * 0.004f;
    }

    public static Matrix4x4 MountMatrix(Vector3 hitPoint, Vector3 hitNormal)
    {
        var transform = new ObjectTransform
        {
            Translation = MountPoint(hitPoint, hitNormal),
            RotationDegrees = AlignMountEuler(hitNormal)
        };
        return transform.ToMatrix();
    }

    public static Vector3 OutwardAxis(FixtureDef def, bool mirror) =>
        def.OutwardY == 0 ? (mirror ? -Vector3.UnitX : Vector3.UnitX) : new Vector3(0, def.OutwardY, 0);

    /// <summary>Moves every fixture part so the shared mount origin sits on the back face at (0,0,0) with +Z pointing out.</summary>
    public static void PrepareMountMeshes(IReadOnlyList<EditableMesh> meshes, FixtureDef def, bool mirror)
    {
        if (meshes.Count == 0) return;
        var outward = OutwardAxis(def, mirror);
        var q = FromTo(outward, Vector3.UnitZ);
        foreach (var mesh in meshes)
        {
            foreach (var v in mesh.Vertices)
            {
                v.Position = Vector3.Transform(v.Position, q);
                v.Normal = Vector3.Transform(v.Normal, q);
            }
        }

        var bounds = CombinedMeshBounds(meshes);
        if (bounds.IsEmpty) return;
        var scale = 1f;
        if (bounds.Diagonal > 20f) scale = 0.01f;
        else if (bounds.Diagonal > 0f && bounds.Diagonal < 0.008f) scale = 0.2f / MathF.Max(bounds.Diagonal, 1e-4f);
        var center = bounds.Center;
        var shift = new Vector3(-center.X * scale, -center.Y * scale, -bounds.Min.Z * scale);
        foreach (var mesh in meshes)
        {
            foreach (var v in mesh.Vertices)
                v.Position = v.Position * scale + shift;
            mesh.RecalculateAll();
        }
    }

    public static void PrepareMountMesh(EditableMesh mesh, FixtureDef def, bool mirror) =>
        PrepareMountMeshes(new[] { mesh }, def, mirror);

    private static Aabb CombinedMeshBounds(IReadOnlyList<EditableMesh> meshes)
    {
        var box = Aabb.Empty;
        foreach (var mesh in meshes)
        {
            mesh.RecalculateBounds();
            box = Aabb.Union(box, mesh.Bounds);
        }
        return box;
    }

    private static void PlaceFixtureSide(BmsProject project, List<SceneObject> created, FixtureDef def, Vector3 point, Vector3 normal, ComponentSide side, bool mirror, string reason)
    {
        if (!FixtureAvailable(def.File)) return;
        var group = Guid.NewGuid().ToString("N");
        var parts = LoadFixtureParts(def.File);
        var meshes = new List<EditableMesh>(parts.Count);
        foreach (var part in parts)
        {
            var mesh = CloneMesh(part.Mesh);
            if (mirror) MirrorX(mesh);
            meshes.Add(mesh);
        }
        PrepareMountMeshes(meshes, def, mirror);
        var euler = AlignMountEuler(normal);
        var mount = MountPoint(point, normal);
        for (var i = 0; i < parts.Count; i++)
        {
            var obj = Add(project, def.Label + (side == ComponentSide.Center ? "" : side == ComponentSide.Left ? " Left" : " Right") + " " + parts[i].Surface, meshes[i], def.Category, parts[i], reason);
            obj.Transform.Translation = mount;
            obj.Transform.RotationDegrees = euler;
            obj.Properties.Side = side;
            obj.FixtureId = def.Id;
            obj.FixtureGroup = group;
            obj.MountMesh = CloneMesh(meshes[i]);
            created.Add(obj);
        }
    }

    private static void Deform(EditableMesh mesh, Aabb source, List<ReconstructionStation> srcStations, ReconstructionRequest request)
    {
        if (source.IsEmpty)
            return;

        var side = Smooth(request.Side, request);
        var top = request.Top.Count >= 2 ? Smooth(request.Top, request) : side;
        foreach (var v in mesh.Vertices)
        {
            var p = v.Position;
            var u = Math.Clamp((p.Y - source.Min.Y) / Math.Max(0.05f, source.Size.Y), 0f, 1f);
            var src = SampleStation(srcStations, u);
            var srcRoof = Math.Max(src.RoofZ, src.FloorZ + 0.2f);
            var srcFloor = src.FloorZ;
            var z01 = Math.Clamp((p.Z - srcFloor) / Math.Max(0.05f, srcRoof - srcFloor), 0f, 1.08f);

            var targetFloor = Math.Clamp(Sample(side, u, s => s.FloorZ, 0.12f), 0.02f, request.Height * 0.40f);
            var targetRoof = Math.Clamp(Sample(side, u, s => s.RoofZ, request.Height), targetFloor + 0.28f, request.Height * 1.04f);
            p.Z = targetFloor + z01 * (targetRoof - targetFloor);

            var targetHalf = Sample(top, u, s => s.HalfWidth > 0.05f ? s.HalfWidth : request.Width * 0.5f, request.Width * 0.5f);
            targetHalf = Math.Clamp(targetHalf, request.Width * 0.26f, request.Width * 0.56f);
            var srcHalf = Math.Max(0.05f, src.HalfWidth);
            p.X = p.X / srcHalf * targetHalf;
            p.Y = -request.Length * 0.5f + u * request.Length;
            v.Position = p;
        }
        mesh.RecalculateNormals();
        mesh.RecalculateEdges();
        mesh.RecalculateBounds();
    }

    private static List<ReconstructionStation> SourceStations(EditableMesh mesh, Aabb source)
    {
        const int count = 24;
        var stations = new List<ReconstructionStation>(count);
        for (var i = 0; i < count; i++)
        {
            var u = i / (float)(count - 1);
            var y = source.Min.Y + u * source.Size.Y;
            var roof = source.Min.Z;
            var floor = source.Max.Z;
            var half = 0.05f;
            var found = false;
            foreach (var v in mesh.Vertices)
            {
                if (MathF.Abs(v.Position.Y - y) > source.Size.Y * 0.06f) continue;
                found = true;
                roof = Math.Max(roof, v.Position.Z);
                floor = Math.Min(floor, v.Position.Z);
                half = Math.Max(half, MathF.Abs(v.Position.X));
            }
            if (!found)
            {
                roof = source.Max.Z;
                floor = source.Min.Z;
                half = source.Size.X * 0.5f;
            }
            stations.Add(new ReconstructionStation { Station = u, RoofZ = roof, FloorZ = floor, HalfWidth = half });
        }
        return stations;
    }

    private static ReconstructionStation SampleStation(List<ReconstructionStation> stations, float u)
    {
        if (stations.Count == 0) return new ReconstructionStation { RoofZ = 1, FloorZ = 0, HalfWidth = 0.8f };
        if (u <= stations[0].Station) return stations[0];
        for (var i = 1; i < stations.Count; i++)
        {
            if (u > stations[i].Station) continue;
            var a = stations[i - 1];
            var b = stations[i];
            var t = (u - a.Station) / Math.Max(1e-4f, b.Station - a.Station);
            return new ReconstructionStation
            {
                Station = u,
                RoofZ = a.RoofZ + (b.RoofZ - a.RoofZ) * t,
                FloorZ = a.FloorZ + (b.FloorZ - a.FloorZ) * t,
                HalfWidth = a.HalfWidth + (b.HalfWidth - a.HalfWidth) * t
            };
        }
        return stations[^1];
    }

    private static List<ReconstructionStation> Smooth(List<ReconstructionStation> source, ReconstructionRequest request)
    {
        if (source.Count == 0) return source;
        var ordered = source.OrderBy(s => s.Station).Select(s => new ReconstructionStation
        {
            Station = Math.Clamp(s.Station, 0f, 1f),
            RoofZ = s.RoofZ,
            FloorZ = s.FloorZ,
            HalfWidth = s.HalfWidth
        }).ToList();

        var clean = new List<ReconstructionStation>();
        foreach (var s in ordered)
        {
            s.RoofZ = Math.Clamp(s.RoofZ, 0.15f, request.Height * 1.08f);
            s.FloorZ = Math.Clamp(s.FloorZ, 0.02f, Math.Max(0.08f, s.RoofZ - 0.25f));
            s.HalfWidth = Math.Clamp(s.HalfWidth <= 0.05f ? request.Width * 0.5f : s.HalfWidth, request.Width * 0.22f, request.Width * 0.58f);
            if (clean.Count > 0)
            {
                if (MathF.Abs(s.RoofZ - clean[^1].RoofZ) > 0.38f)
                    s.RoofZ = clean[^1].RoofZ + MathF.Sign(s.RoofZ - clean[^1].RoofZ) * 0.38f;
                if (MathF.Abs(s.HalfWidth - clean[^1].HalfWidth) > 0.22f)
                    s.HalfWidth = clean[^1].HalfWidth + MathF.Sign(s.HalfWidth - clean[^1].HalfWidth) * 0.22f;
            }
            clean.Add(s);
        }
        if (clean.Count < 2) return clean;
        for (var pass = 0; pass < 4; pass++)
        {
            for (var i = 1; i < clean.Count - 1; i++)
            {
                clean[i].RoofZ = (clean[i - 1].RoofZ + clean[i].RoofZ * 2f + clean[i + 1].RoofZ) / 4f;
                clean[i].FloorZ = (clean[i - 1].FloorZ + clean[i].FloorZ * 2f + clean[i + 1].FloorZ) / 4f;
                clean[i].HalfWidth = (clean[i - 1].HalfWidth + clean[i].HalfWidth * 2f + clean[i + 1].HalfWidth) / 4f;
            }
        }
        for (var i = 1; i < clean.Count; i++)
        {
            if (clean[i].Station < clean[i - 1].Station)
                clean[i].Station = clean[i - 1].Station;
        }
        return clean;
    }

    private static float Sample(List<ReconstructionStation> stations, float u, Func<ReconstructionStation, float> pick, float fallback)
    {
        if (stations.Count == 0) return fallback;
        if (u <= stations[0].Station) return pick(stations[0]);
        for (var i = 1; i < stations.Count; i++)
        {
            if (u > stations[i].Station) continue;
            var a = stations[i - 1];
            var b = stations[i];
            var t = (u - a.Station) / Math.Max(1e-4f, b.Station - a.Station);
            return pick(a) + (pick(b) - pick(a)) * t;
        }
        return pick(stations[^1]);
    }

    private static void MountWheels(BmsProject project, ReconstructionRequest request, string kind, List<SceneObject> created, string reason)
    {
        var wheelFile = kind is "suv" or "pickup" or "van_bus" or "offroad" ? "wheel_offroad_beadlock.glb" : "wheel_sport_5spoke.glb";
        if (!StudioAssets.Available(wheelFile)) return;
        var radius = request.FrontWheel.Radius > 0.08f ? request.FrontWheel.Radius : 0.33f;
        var template = StudioAssets.Combined(wheelFile);
        template.RecalculateBounds();
        var scale = radius / Math.Max(0.05f, template.Bounds.Size.Z * 0.5f);
        var track = request.Track > 0.4f ? request.Track : request.Width * 0.86f;
        created.AddRange(PlaceWheel(project, wheelFile, "Wheel FL", +track * 0.5f, request.FrontWheel.CenterY, scale, ComponentSide.Left, false, reason));
        created.AddRange(PlaceWheel(project, wheelFile, "Wheel FR", -track * 0.5f, request.FrontWheel.CenterY, scale, ComponentSide.Right, true, reason));
        created.AddRange(PlaceWheel(project, wheelFile, "Wheel RL", +track * 0.5f, request.RearWheel.CenterY, scale, ComponentSide.Left, false, reason));
        created.AddRange(PlaceWheel(project, wheelFile, "Wheel RR", -track * 0.5f, request.RearWheel.CenterY, scale, ComponentSide.Right, true, reason));
    }

    private static List<SceneObject> PlaceWheel(BmsProject project, string file, string name, float x, float y, float scale, ComponentSide side, bool mirror, string reason)
    {
        var created = new List<SceneObject>();
        var group = Guid.NewGuid().ToString("N");
        var parts = LoadFixtureParts(file);
        var lowest = 0f;
        foreach (var part in parts)
        {
            part.Mesh.RecalculateBounds();
            lowest = MathF.Min(lowest, part.Mesh.Bounds.Min.Z * scale);
        }
        // Centered wheel meshes sit on the hub. Lift by the radius so the tire rests on Z = 0.
        var hubZ = lowest < -0.01f ? -lowest : 0f;
        foreach (var part in parts)
        {
            var mesh = CloneMesh(part.Mesh);
            foreach (var v in mesh.Vertices)
            {
                var p = v.Position * scale;
                if (mirror) p.X = -p.X;
                v.Position = p;
            }
            if (mirror) ReverseFaces(mesh);
            mesh.RecalculateNormals();
            mesh.RecalculateEdges();
            mesh.RecalculateBounds();
            var category = part.Surface == "Rubber" ? ComponentCategory.Wheel : ComponentCategory.Wheel;
            var obj = Add(project, name + " " + part.Surface, mesh, category, part, reason);
            obj.Transform.Translation = new Vector3(x, y, hubZ);
            obj.Properties.Side = side;
            obj.FixtureId = Path.GetFileNameWithoutExtension(file);
            obj.FixtureGroup = group;
            created.Add(obj);
        }
        return created;
    }

    private static void MountDefaultFixtures(BmsProject project, List<SceneObject> created, string reason)
    {
        var body = created.FirstOrDefault(o => o.Category == ComponentCategory.BodyShell);
        if (body == null) return;
        body.Mesh.RecalculateBounds();
        var b = body.Mesh.Bounds;
        SnapPair(project, created, FixtureCatalog.Find("headlight_modern_angular_led")!, body.Mesh, new Vector3(b.Max.X * 0.62f, b.Min.Y, b.Min.Z + b.Size.Z * 0.38f), -Vector3.UnitY, reason);
        SnapPair(project, created, FixtureCatalog.Find("taillight_modern_c_led")!, body.Mesh, new Vector3(b.Max.X * 0.62f, b.Max.Y, b.Min.Z + b.Size.Z * 0.50f), Vector3.UnitY, reason);
        SnapOne(project, created, FixtureCatalog.Find("grille_sport_honeycomb")!, body.Mesh, new Vector3(0, b.Min.Y, b.Min.Z + b.Size.Z * 0.28f), -Vector3.UnitY, reason);
        SnapPair(project, created, FixtureCatalog.Find("mirror_aero_sport")!, body.Mesh, new Vector3(b.Max.X, b.Min.Y + b.Size.Y * 0.32f, b.Min.Z + b.Size.Z * 0.62f), Vector3.UnitX, reason);
        SnapPair(project, created, FixtureCatalog.Find("handle_flush_modern")!, body.Mesh, new Vector3(b.Max.X, b.Center.Y, b.Min.Z + b.Size.Z * 0.48f), Vector3.UnitX, reason);
    }

    private static void SnapPair(BmsProject project, List<SceneObject> created, FixtureDef def, EditableMesh body, Vector3 guess, Vector3 outward, string reason)
    {
        var hit = Snap(body, guess, outward);
        created.AddRange(PlaceFixture(project, def, hit.Point, hit.Normal, true, reason));
    }

    private static void SnapOne(BmsProject project, List<SceneObject> created, FixtureDef def, EditableMesh body, Vector3 guess, Vector3 outward, string reason)
    {
        var hit = Snap(body, guess, outward);
        created.AddRange(PlaceFixture(project, def, hit.Point, hit.Normal, false, reason));
    }

    private static (Vector3 Point, Vector3 Normal) Snap(EditableMesh body, Vector3 guess, Vector3 outward)
    {
        var best = guess;
        var bestD = float.MaxValue;
        var normal = outward;
        foreach (var v in body.Vertices)
        {
            var d = Vector3.DistanceSquared(v.Position, guess);
            if (d >= bestD) continue;
            bestD = d;
            best = v.Position;
            if (v.Normal.LengthSquared() > 1e-8f) normal = v.Normal;
        }
        if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
        return (best, normal);
    }

    public static SceneObject PlaceOne(BmsProject project, List<SceneObject>? created, string file, string name, ComponentCategory category, Vector3 position, float yaw, ComponentSide side = ComponentSide.Center, string? fixtureId = null, bool mirror = false)
    {
        var def = FixtureCatalog.Find(fixtureId ?? Path.GetFileNameWithoutExtension(file)) ?? new FixtureDef { Id = fixtureId ?? file, File = file, Label = name, Category = category };
        var normal = yaw > 1f ? Vector3.UnitY : -Vector3.UnitY;
        var placed = PlaceFixture(project, def, position, normal, false, "Built by the Blueprint-to-Mod wizard.");
        if (created != null) created.AddRange(placed);
        return placed.First();
    }

    private static void MountInterior(BmsProject project, List<SceneObject> created)
    {
        var body = created.FirstOrDefault(o => o.Category == ComponentCategory.BodyShell);
        if (body == null) return;
        var cabin = ParametricInterior.Measure(body.Mesh);
        var interior = ParametricInterior.Build(body.Mesh, new InteriorRequest
        {
            Cabin = cabin,
            Seating = project.Specs.Seating.ToString(),
            RightHandDrive = project.Specs.Handedness == CabinHandedness.RightHandDrive,
            Style = project.Specs.InteriorStyle.ToString(),
            ManualTransmission = project.Specs.Transmission.Equals("Manual", StringComparison.OrdinalIgnoreCase),
            Color = project.Specs.InteriorColor
        });
        foreach (var part in interior)
        {
            if (!CategoryNames.TryParse(part.Category, out var category))
                category = ComponentCategory.Unclassified;
            created.Add(Add(project, part.Name, part.Mesh, category, new AssetPart { Surface = "Trim", Material = "DarkTrim" }, "Built by the Blueprint-to-Mod wizard."));
        }
    }

    public static List<SceneObject> PlaceAsset(BmsProject project, string fileName, string reason)
    {
        var created = new List<SceneObject>();
        var parts = StudioAssets.Load(fileName);
        var complete = StudioAssets.IsCompleteVehicle(parts);
        foreach (var part in parts)
            created.Add(Add(project, PartName(part), CloneMesh(part.Mesh), CategoryFor(part), part, reason));

        if (!complete)
        {
            var body = created.First(o => o.Category == ComponentCategory.BodyShell);
            body.Mesh.RecalculateBounds();
            var b = body.Mesh.Bounds;
            var kind = Path.GetFileNameWithoutExtension(fileName).Replace("body_", "");
            var request = new ReconstructionRequest
            {
                Length = Math.Max(1.5f, b.Size.Y),
                Width = Math.Max(0.8f, b.Size.X),
                Height = Math.Max(0.6f, b.Max.Z),
                Track = b.Size.X * 0.86f,
                FrontWheel = new ReconstructionWheel { CenterY = b.Min.Y + b.Size.Y * 0.22f, CenterZ = 0.33f, Radius = kind is "suv" or "pickup" or "van_bus" or "offroad" ? 0.38f : 0.33f },
                RearWheel = new ReconstructionWheel { CenterY = b.Max.Y - b.Size.Y * 0.22f, CenterZ = 0.33f, Radius = kind is "suv" or "pickup" or "van_bus" or "offroad" ? 0.38f : 0.33f }
            };
            MountWheels(project, request, kind, created, reason);
            MountDefaultFixtures(project, created, reason);
        }
        return created;
    }

    public static List<SceneObject> PlaceBytes(BmsProject project, byte[] bytes, string fileName, string reason)
    {
        var created = new List<SceneObject>();
        foreach (var part in StudioAssets.LoadBytes(bytes, fileName))
            created.Add(Add(project, PartName(part), CloneMesh(part.Mesh), CategoryFor(part), part, reason));
        return created;
    }

    private static string PartName(AssetPart part)
    {
        if (part.Surface == "Glass") return string.IsNullOrWhiteSpace(part.Name) ? "Body Glass" : part.Name;
        if (StudioAssets.IsWheelPart(part.Name, part.Material, part.Surface)) return string.IsNullOrWhiteSpace(part.Name) ? "Wheel" : part.Name;
        if (part.Name.Contains("interior", StringComparison.OrdinalIgnoreCase) || part.Material.Contains("leather", StringComparison.OrdinalIgnoreCase) || part.Material.Contains("interior", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(part.Name) ? "Interior" : part.Name;
        return string.IsNullOrWhiteSpace(part.Name) ? "Body Shell" : part.Name;
    }

    private static ComponentCategory CategoryFor(AssetPart part)
    {
        if (part.Surface == "Glass") return ComponentCategory.Window;
        if (StudioAssets.IsWheelPart(part.Name, part.Material, part.Surface)) return ComponentCategory.Wheel;
        if (part.Surface == "Emissive" && (part.Name + part.Material).Contains("rear", StringComparison.OrdinalIgnoreCase)) return ComponentCategory.Taillight;
        if (part.Surface == "Emissive") return ComponentCategory.Headlight;
        if (part.Name.Contains("door", StringComparison.OrdinalIgnoreCase)) return ComponentCategory.Door;
        if (part.Name.Contains("interior", StringComparison.OrdinalIgnoreCase) || part.Material.Contains("leather", StringComparison.OrdinalIgnoreCase)) return ComponentCategory.Seat;
        return ComponentCategory.BodyShell;
    }

    private static void FitWheels(List<SceneObject> created, ReconstructionRequest request)
    {
        var wheels = created.Where(o => o.Category == ComponentCategory.Wheel).ToList();
        if (wheels.Count == 0) return;
        foreach (var wheel in wheels)
        {
            wheel.Mesh.RecalculateBounds();
            var c = wheel.Mesh.Bounds.Center;
            var front = c.Y < 0f;
            var target = front ? request.FrontWheel : request.RearWheel;
            var radius = MathF.Max(0.12f, wheel.Mesh.Bounds.Size.Z * 0.5f);
            var scale = target.Radius > 0.05f ? target.Radius / radius : 1f;
            var targetY = target.CenterY != 0f ? target.CenterY : c.Y;
            var targetZ = target.CenterZ > 0.05f ? target.CenterZ : c.Z;
            var targetX = MathF.Sign(c.X == 0 ? 1 : c.X) * MathF.Max(MathF.Abs(c.X), request.Track * 0.5f);
            foreach (var v in wheel.Mesh.Vertices)
            {
                var p = v.Position;
                p = c + (p - c) * scale;
                p.X += targetX - c.X;
                p.Y += targetY - c.Y;
                p.Z += targetZ - c.Z;
                v.Position = p;
            }
            wheel.Mesh.RecalculateNormals();
            wheel.Mesh.RecalculateBounds();
        }
    }

    private static SceneObject Add(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, AssetPart part, string reason)
    {
        var surface = string.IsNullOrWhiteSpace(part.Surface) ? "Paint" : part.Surface;
        var color = part.BaseColor.W > 0f || part.BaseColor.X + part.BaseColor.Y + part.BaseColor.Z > 0f
            ? StudioAssets.Hex(part.BaseColor)
            : ColorFor(surface, category);
        var obj = new SceneObject
        {
            Name = SceneGraph.UniqueName(project, name),
            Mesh = mesh,
            Category = category,
            Material = category == ComponentCategory.Window ? StructuralMaterial.TemperedGlass : ComponentPropertyFactory.DefaultMaterial(category),
            CategoryManuallySet = true,
            Properties = ComponentPropertyFactory.Create(category),
            ClassificationReason = reason,
            Surface = surface,
            BaseColor = color,
            Gloss = 1f - Math.Clamp(part.Roughness, 0f, 1f),
            Metallic = part.Metallic,
            Roughness = part.Roughness,
            Clearcoat = part.Clearcoat,
            ClearcoatRoughness = part.ClearcoatRoughness,
            Ior = part.Ior,
            Opacity = part.Opacity,
            AlbedoPng = part.AlbedoPng
        };
        project.Objects.Add(obj);
        return obj;
    }

    private static string ColorFor(string surface, ComponentCategory category) => surface switch
    {
        "Glass" => "#73B7D1",
        "Emissive" => category == ComponentCategory.Taillight ? "#FF2A22" : "#FFF4D6",
        "Chrome" => "#D5D8DC",
        "Rubber" => "#1A1C1F",
        "Trim" => "#1C1F24",
        _ => category == ComponentCategory.Wheel ? "#C5CDD6" : "#C5CDD6"
    };

    public static EditableMesh CloneMesh(EditableMesh source)
    {
        var copy = new EditableMesh
        {
            Vertices = source.Vertices.Select(v => v.Clone()).ToList(),
            Faces = source.Faces.Select(f => f.Clone()).ToList()
        };
        for (var i = 0; i < copy.Vertices.Count; i++)
            copy.Vertices[i].Normal = source.Vertices[i].Normal;
        copy.RecalculateEdges();
        copy.RecalculateBounds();
        return copy;
    }

    public static void MirrorX(EditableMesh mesh)
    {
        foreach (var v in mesh.Vertices)
        {
            var p = v.Position;
            p.X = -p.X;
            v.Position = p;
            var n = v.Normal;
            n.X = -n.X;
            v.Normal = n;
        }
        ReverseFaces(mesh);
        mesh.RecalculateEdges();
        mesh.RecalculateBounds();
    }

    private static void ReverseFaces(EditableMesh mesh)
    {
        foreach (var face in mesh.Faces)
            face.Indices.Reverse();
    }

    private static EditableMesh CombineParts(List<AssetPart> parts)
    {
        var mesh = new EditableMesh();
        foreach (var part in parts)
        foreach (var v in part.Mesh.Vertices)
            mesh.AddVertex(v.Position);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Aabb CombinedBounds(List<AssetPart> parts) => CombineParts(parts).Bounds;

    private static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        var f = Vector3.Normalize(from);
        var t = Vector3.Normalize(to);
        var dot = Math.Clamp(Vector3.Dot(f, t), -1f, 1f);
        if (dot > 0.9999f) return Quaternion.Identity;
        if (dot < -0.9999f)
        {
            var axis = Vector3.Cross(f, Vector3.UnitZ);
            if (axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(f, Vector3.UnitX);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var cross = Vector3.Cross(f, t);
        var q = new Quaternion(cross, 1f + dot);
        return Quaternion.Normalize(q);
    }

    private static Vector3 QuaternionToEulerDegrees(Quaternion q)
    {
        var sinr = 2f * (q.W * q.X + q.Y * q.Z);
        var cosr = 1f - 2f * (q.X * q.X + q.Y * q.Y);
        var roll = MathF.Atan2(sinr, cosr);
        var sinp = 2f * (q.W * q.Y - q.Z * q.X);
        var pitch = MathF.Abs(sinp) >= 1f ? MathF.CopySign(MathF.PI / 2f, sinp) : MathF.Asin(sinp);
        var siny = 2f * (q.W * q.Z + q.X * q.Y);
        var cosy = 1f - 2f * (q.Y * q.Y + q.Z * q.Z);
        var yaw = MathF.Atan2(siny, cosy);
        return new Vector3(roll, pitch, yaw) * (180f / MathF.PI);
    }

    private static float RoofFlatness(ReconstructionRequest request)
    {
        if (request.Side.Count < 4) return 0f;
        var mid = request.Side.Where(s => s.Station > 0.3f && s.Station < 0.75f).Select(s => s.RoofZ).ToList();
        if (mid.Count < 2) return 0f;
        var avg = mid.Average();
        var varSum = mid.Sum(v => (v - avg) * (v - avg)) / mid.Count;
        return Math.Clamp(1f - MathF.Sqrt(varSum) / Math.Max(0.05f, request.Height), 0f, 1f);
    }

    private static bool FixtureAvailable(string file) =>
        BeamNGLiveParts.IsLiveFile(file) ? BeamNGLiveParts.Available(file)
        : CustomFixtureCatalogService.IsCustomFile(file) ? CustomFixtureCatalogService.Load(file).Count > 0
        : StudioAssets.Available(file);

    private static List<AssetPart> LoadFixtureParts(string file) =>
        BeamNGLiveParts.IsLiveFile(file) ? BeamNGLiveParts.Load(file)
        : CustomFixtureCatalogService.IsCustomFile(file) ? CustomFixtureCatalogService.Load(file)
        : StudioAssets.Load(file);

    private static float HoodShare(ReconstructionRequest request)
    {
        if (request.Side.Count < 4) return 0.25f;
        var peak = request.Side.Max(s => s.RoofZ);
        var hood = request.Side.Where(s => s.Station < 0.28f).Select(s => s.RoofZ).DefaultIfEmpty(peak * 0.6f).Average();
        return Math.Clamp(1f - hood / Math.Max(0.05f, peak), 0f, 1f);
    }

    private static bool Hatch(ReconstructionRequest request)
    {
        if (request.Side.Count < 4) return false;
        var tail = request.Side.Where(s => s.Station > 0.85f).Select(s => s.RoofZ).DefaultIfEmpty(0).Average();
        var mid = request.Side.Where(s => s.Station > 0.4f && s.Station < 0.6f).Select(s => s.RoofZ).DefaultIfEmpty(1).Average();
        return tail > mid * 0.72f;
    }

    private static bool HasBedDrop(ReconstructionRequest request)
    {
        if (request.Side.Count < 4) return false;
        var cabin = request.Side.Where(s => s.Station > 0.3f && s.Station < 0.5f).Select(s => s.RoofZ).DefaultIfEmpty(1).Average();
        var bed = request.Side.Where(s => s.Station > 0.7f).Select(s => s.RoofZ).DefaultIfEmpty(1).Average();
        return bed < cabin * 0.78f;
    }
}
