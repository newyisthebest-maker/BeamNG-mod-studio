// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Blueprint;
using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>Turns a calibrated blueprint analysis and wizard specs into editable scene objects.</summary>
public static class VehicleBuilder
{
    public static string BuildFromBlueprint(BmsProject project, BlueprintAnalysis analysis, VehicleSpecs specs)
    {
        if (StudioAssets.Read != null)
            return BlueprintTemplateBuilder.Build(project, analysis, specs);

        var request = ToRequest(project.Blueprint, analysis, specs);
        var body = BlueprintReconstructor.ReconstructBody(request);
        body = BlueprintReconstructor.CutArches(body, request);

        project.Objects.RemoveAll(o => o.ClassificationReason == "Built by the Blueprint-to-Mod wizard.");
        var created = new List<SceneObject>();
        created.Add(Add(project, "Body Shell", body, ComponentCategory.BodyShell, specs.ChassisMaterial, "#C5CDD6"));

        var bounds = body.Bounds;
        if (specs.SeparateHood)
            created.AddRange(TakeRegion(project, created[0], "Hood", ComponentCategory.Hood, c => c.Y < bounds.Min.Y + bounds.Size.Y * 0.28f && c.Z > bounds.Min.Z + bounds.Size.Z * 0.42f));
        if (specs.SeparateTrunk)
            created.AddRange(TakeRegion(project, created[0], "Trunk", ComponentCategory.Trunk, c => c.Y > bounds.Max.Y - bounds.Size.Y * 0.22f && c.Z > bounds.Min.Z + bounds.Size.Z * 0.40f));
        if (specs.SeparateDoors)
        {
            created.AddRange(TakeRegion(project, created[0], "Door Left", ComponentCategory.Door, c => c.X > bounds.Size.X * 0.28f && c.Y > bounds.Min.Y + bounds.Size.Y * 0.30f && c.Y < bounds.Min.Y + bounds.Size.Y * 0.62f && c.Z > bounds.Min.Z + bounds.Size.Z * 0.22f && c.Z < bounds.Min.Z + bounds.Size.Z * 0.72f, ComponentSide.Left));
            created.AddRange(TakeRegion(project, created[0], "Door Right", ComponentCategory.Door, c => c.X < -bounds.Size.X * 0.28f && c.Y > bounds.Min.Y + bounds.Size.Y * 0.30f && c.Y < bounds.Min.Y + bounds.Size.Y * 0.62f && c.Z > bounds.Min.Z + bounds.Size.Z * 0.22f && c.Z < bounds.Min.Z + bounds.Size.Z * 0.72f, ComponentSide.Right));
        }
        if (specs.SeparateBumpers)
        {
            created.Add(Add(project, "Bumper Front", Bumper(bounds, front: true), ComponentCategory.Bumper, "FiberglassPlastic", "#2A2D32"));
            created.Add(Add(project, "Bumper Rear", Bumper(bounds, front: false), ComponentCategory.Bumper, "FiberglassPlastic", "#2A2D32"));
        }
        if (specs.SeparateHeadlights)
        {
            created.Add(Add(project, "Headlight Left", Lamp(bounds, left: true, front: true), ComponentCategory.Headlight, "FiberglassPlastic", "#FFF4D6", ComponentSide.Left));
            created.Add(Add(project, "Headlight Right", Lamp(bounds, left: false, front: true), ComponentCategory.Headlight, "FiberglassPlastic", "#FFF4D6", ComponentSide.Right));
        }
        if (specs.SeparateTaillights)
        {
            created.Add(Add(project, "Taillight Left", Lamp(bounds, left: true, front: false), ComponentCategory.Taillight, "FiberglassPlastic", "#FF2A2A", ComponentSide.Left));
            created.Add(Add(project, "Taillight Right", Lamp(bounds, left: false, front: false), ComponentCategory.Taillight, "FiberglassPlastic", "#FF2A2A", ComponentSide.Right));
        }
        if (specs.SeparateWindows || specs.InteriorMode == InteriorBuildMode.EmptyCabin)
        {
            var tint = specs.DarkTintedGlass ? "#1A242C" : "#73B7D1";
            created.Add(Add(project, "Windshield", Glass(bounds, GlassKind.Windshield), ComponentCategory.Window, "TemperedGlass", tint));
            created.Add(Add(project, "Rear Glass", Glass(bounds, GlassKind.Rear), ComponentCategory.Window, "TemperedGlass", tint));
            created.Add(Add(project, "Side Glass Left", Glass(bounds, GlassKind.Left), ComponentCategory.Window, "TemperedGlass", tint, ComponentSide.Left));
            created.Add(Add(project, "Side Glass Right", Glass(bounds, GlassKind.Right), ComponentCategory.Window, "TemperedGlass", tint, ComponentSide.Right));
        }
        if (specs.SeparateWheels)
        {
            var tireW = Math.Clamp(request.Width * 0.13f, 0.16f, 0.32f);
            var track = request.Track > 0.4f ? request.Track : request.Width * 0.86f;
            created.Add(Wheel(project, "Wheel FL", request.FrontWheel, +track * 0.5f, tireW, ComponentSide.Left));
            created.Add(Wheel(project, "Wheel FR", request.FrontWheel, -track * 0.5f, tireW, ComponentSide.Right));
            created.Add(Wheel(project, "Wheel RL", request.RearWheel, +track * 0.5f, tireW, ComponentSide.Left));
            created.Add(Wheel(project, "Wheel RR", request.RearWheel, -track * 0.5f, tireW, ComponentSide.Right));
        }

        if (specs.InteriorMode != InteriorBuildMode.EmptyCabin)
        {
            var cabin = ParametricInterior.Measure(created[0].Mesh);
            var interior = ParametricInterior.Build(created[0].Mesh, new InteriorRequest
            {
                Cabin = cabin,
                Seating = specs.Seating.ToString(),
                RightHandDrive = specs.Handedness == CabinHandedness.RightHandDrive,
                Style = specs.InteriorStyle.ToString(),
                ManualTransmission = specs.Transmission.Equals("Manual", StringComparison.OrdinalIgnoreCase),
                Color = specs.InteriorColor
            });
            foreach (var part in interior)
            {
                if (!CategoryNames.TryParse(part.Category, out var category))
                    category = ComponentCategory.Unclassified;
                created.Add(Add(project, part.Name, part.Mesh, category, "FiberglassPlastic", part.Color));
            }
        }

        project.Specs = specs;
        if (created.Count > 0)
            project.SelectOnly(created[0].Id);
        return $"Reconstructed {created.Count} editable object(s) from the blueprint silhouettes. No premade vehicle mesh was loaded.";
    }

    public static ReconstructionRequest ToRequest(BlueprintSheet? sheet, BlueprintAnalysis analysis, VehicleSpecs specs)
    {
        var length = (float)((specs.LengthMm > 0 ? specs.LengthMm : sheet?.LengthMm ?? 4600) / 1000.0);
        var width = (float)((specs.WidthMm > 0 ? specs.WidthMm : sheet?.WidthMm ?? 1800) / 1000.0);
        var height = (float)((specs.HeightMm > 0 ? specs.HeightMm : sheet?.HeightMm ?? 1450) / 1000.0);
        var wheelbase = (float)((specs.WheelbaseMm > 0 ? specs.WheelbaseMm : sheet?.WheelbaseMm ?? length * 580) / 1000.0);
        var track = (float)((specs.TrackWidthMm > 0 ? specs.TrackWidthMm : sheet?.TrackWidthMm ?? width * 860) / 1000.0);
        if (specs.WheelbaseMm <= 0 && (sheet?.WheelbaseMm ?? 0) <= 0)
            wheelbase = length * 0.58f;
        if (specs.TrackWidthMm <= 0 && (sheet?.TrackWidthMm ?? 0) <= 0)
            track = width * 0.86f;

        var request = new ReconstructionRequest
        {
            Length = length,
            Width = width,
            Height = height,
            Wheelbase = wheelbase,
            Track = track,
            FrontWheel = new ReconstructionWheel { CenterY = analysis.FrontWheel.CenterY, CenterZ = analysis.FrontWheel.CenterZ, Radius = analysis.FrontWheel.Radius },
            RearWheel = new ReconstructionWheel { CenterY = analysis.RearWheel.CenterY, CenterZ = analysis.RearWheel.CenterZ, Radius = analysis.RearWheel.Radius }
        };
        foreach (var s in analysis.Side)
            request.Side.Add(new ReconstructionStation { Station = s.Station, RoofZ = s.RoofZ, FloorZ = s.FloorZ, HalfWidth = s.HalfWidth });
        foreach (var s in analysis.Top)
            request.Top.Add(new ReconstructionStation { Station = s.Station, HalfWidth = s.HalfWidth });
        foreach (var s in analysis.Front)
            request.Front.Add(new ReconstructionHeight { Height01 = s.Height01, HalfWidth = s.HalfWidth });
        foreach (var s in analysis.Rear)
            request.Rear.Add(new ReconstructionHeight { Height01 = s.Height01, HalfWidth = s.HalfWidth });
        return request;
    }

    public static void ApplyLookup(VehicleSpecs specs, PublicLookupResult lookup)
    {
        foreach (var pair in lookup.Fields)
        {
            specs.Fields[pair.Key] = new SpecField
            {
                Value = pair.Value.Value,
                Source = pair.Value.Source == PublicSpecSource.VerifiedPublic ? SpecSource.VerifiedPublic : SpecSource.Estimated,
                Note = pair.Value.Note
            };
        }
        ApplyNumber(specs, lookup, "LengthMm", v => specs.LengthMm = v);
        ApplyNumber(specs, lookup, "WidthMm", v => specs.WidthMm = v);
        ApplyNumber(specs, lookup, "HeightMm", v => specs.HeightMm = v);
        ApplyNumber(specs, lookup, "WheelbaseMm", v => specs.WheelbaseMm = v);
        ApplyNumber(specs, lookup, "TrackWidthMm", v => specs.TrackWidthMm = v);
        ApplyNumber(specs, lookup, "Horsepower", v => specs.Horsepower = v);
        ApplyNumber(specs, lookup, "CurbWeightKg", v => specs.CurbWeightKg = v);
        if (lookup.Fields.TryGetValue("Drivetrain", out var drive)) specs.Drivetrain = drive.Value;
        if (lookup.Fields.TryGetValue("EngineLayout", out var engine)) specs.EngineLayout = engine.Value;
        if (lookup.Fields.TryGetValue("Transmission", out var trans)) specs.Transmission = trans.Value;
        if (lookup.Fields.TryGetValue("Seating", out var seats))
        {
            var text = seats.Value;
            if (text.Contains('2') && !text.Contains('4') && !text.Contains('5'))
                specs.Seating = SeatingLayout.TwoSeater;
            else if (text.Contains('4') || text.Contains('5'))
                specs.Seating = SeatingLayout.FourFiveSeat;
        }

        if (specs.TrackWidthMm <= 0 && specs.WidthMm > 0)
        {
            specs.TrackWidthMm = specs.WidthMm * 0.86;
            specs.Fields["TrackWidthMm"] = new SpecField
            {
                Value = specs.TrackWidthMm.ToString("0"),
                Source = SpecSource.Estimated,
                Note = "Estimated from the verified or entered width."
            };
        }

        foreach (var photo in lookup.Photos)
        {
            if (specs.InteriorPhotos.Any(p => p.SourceUrl == photo.SourceUrl && photo.SourceUrl.Length > 0))
                continue;
            specs.InteriorPhotos.Add(new ReferencePhoto
            {
                Title = photo.Title,
                SourceUrl = photo.SourceUrl,
                ImageBytes = photo.ImageBytes
            });
        }
    }

    private static void ApplyNumber(VehicleSpecs specs, PublicLookupResult lookup, string key, Action<double> set)
    {
        if (!lookup.Fields.TryGetValue(key, out var field)) return;
        if (double.TryParse(field.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) && value > 0)
            set(value);
    }

    private static List<SceneObject> TakeRegion(BmsProject project, SceneObject body, string name, ComponentCategory category, Func<Vector3, bool> keep, ComponentSide side = ComponentSide.Center)
    {
        var mesh = BlueprintReconstructor.ExtractFaces(body.Mesh, keep, removeFromSource: true);
        if (mesh.Faces.Count < 1) return new List<SceneObject>();
        return new List<SceneObject> { Add(project, name, mesh, category, "MildSteel", "#C5CDD6", side) };
    }

    private static SceneObject Wheel(BmsProject project, string name, ReconstructionWheel wheel, float x, float width, ComponentSide side)
    {
        var radius = wheel.Radius > 0.08f ? wheel.Radius : 0.32f;
        var mesh = BlueprintReconstructor.BuildWheel(radius, width);
        var obj = Add(project, name, mesh, ComponentCategory.Wheel, "Rubber", "#1A1C1F", side);
        obj.Transform.Translation = new Vector3(x, wheel.CenterY, 0f);
        if (obj.Properties is WheelProperties props)
        {
            props.Diameter = radius * 2f;
            props.Width = width;
            props.Side = side;
        }
        return obj;
    }

    private static EditableMesh Bumper(Aabb bounds, bool front)
    {
        var mesh = PrimitiveFactory.Box(bounds.Size.X * 0.92f, 0.16f, Math.Max(0.16f, bounds.Size.Z * 0.16f));
        var y = front ? bounds.Min.Y + 0.02f : bounds.Max.Y - 0.18f;
        foreach (var v in mesh.Vertices)
            v.Position += new Vector3(bounds.Center.X, y + 0.08f, bounds.Min.Z + 0.08f);
        mesh.RecalculateAll();
        return mesh;
    }

    private static EditableMesh Lamp(Aabb bounds, bool left, bool front)
    {
        var mesh = PrimitiveFactory.Box(0.16f, 0.10f, 0.10f);
        var x = left ? bounds.Max.X - 0.22f : bounds.Min.X + 0.06f;
        var y = front ? bounds.Min.Y + 0.04f : bounds.Max.Y - 0.14f;
        foreach (var v in mesh.Vertices)
            v.Position += new Vector3(x, y, bounds.Min.Z + bounds.Size.Z * 0.38f);
        mesh.RecalculateAll();
        return mesh;
    }

    private enum GlassKind { Windshield, Rear, Left, Right }

    private static EditableMesh Glass(Aabb bounds, GlassKind kind)
    {
        var z0 = bounds.Min.Z + bounds.Size.Z * 0.55f;
        var z1 = bounds.Min.Z + bounds.Size.Z * 0.88f;
        var cabin0 = bounds.Min.Y + bounds.Size.Y * 0.28f;
        var cabin1 = bounds.Min.Y + bounds.Size.Y * 0.72f;
        return kind switch
        {
            GlassKind.Windshield => BlueprintReconstructor.Panel(
                new Vector3(bounds.Max.X - 0.12f, cabin0, z0),
                new Vector3(bounds.Min.X + 0.12f, cabin0, z0),
                new Vector3(bounds.Min.X + 0.18f, cabin0 + 0.18f, z1),
                new Vector3(bounds.Max.X - 0.18f, cabin0 + 0.18f, z1)),
            GlassKind.Rear => BlueprintReconstructor.Panel(
                new Vector3(bounds.Min.X + 0.12f, cabin1, z0),
                new Vector3(bounds.Max.X - 0.12f, cabin1, z0),
                new Vector3(bounds.Max.X - 0.18f, cabin1 - 0.16f, z1),
                new Vector3(bounds.Min.X + 0.18f, cabin1 - 0.16f, z1)),
            GlassKind.Left => BlueprintReconstructor.Panel(
                new Vector3(bounds.Max.X - 0.04f, cabin0 + 0.1f, z0),
                new Vector3(bounds.Max.X - 0.04f, cabin1 - 0.1f, z0),
                new Vector3(bounds.Max.X - 0.08f, cabin1 - 0.16f, z1),
                new Vector3(bounds.Max.X - 0.08f, cabin0 + 0.16f, z1)),
            _ => BlueprintReconstructor.Panel(
                new Vector3(bounds.Min.X + 0.04f, cabin1 - 0.1f, z0),
                new Vector3(bounds.Min.X + 0.04f, cabin0 + 0.1f, z0),
                new Vector3(bounds.Min.X + 0.08f, cabin0 + 0.16f, z1),
                new Vector3(bounds.Min.X + 0.08f, cabin1 - 0.16f, z1))
        };
    }

    private static SceneObject Add(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, string materialName, string color, ComponentSide side = ComponentSide.Center)
    {
        if (!CategoryNames.TryParseMaterial(materialName, out var material))
            material = ComponentPropertyFactory.DefaultMaterial(category);
        var obj = new SceneObject
        {
            Name = SceneGraph.UniqueName(project, name),
            Mesh = mesh,
            Category = category,
            Material = material,
            CategoryManuallySet = true,
            Properties = ComponentPropertyFactory.Create(category),
            ClassificationReason = "Built by the Blueprint-to-Mod wizard.",
            BaseColor = color
        };
        obj.Properties.Side = side;
        if (category == ComponentCategory.Window && obj.Properties is WindowProperties window)
            window.IsWindshield = name.Contains("Windshield", StringComparison.OrdinalIgnoreCase);
        project.Objects.Add(obj);
        return obj;
    }
}
