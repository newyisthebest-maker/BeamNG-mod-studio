// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Components;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;

namespace BMS.App;

/// <summary>Loads a local BeamNG vehicle into the studio from the user's own install. Read-only.</summary>
public static class BeamNGStudioLoader
{
    public static ImportedModel LoadStockCar(BeamNGVehicleZip car, bool includeMechanical = false, bool sportTrim = false, bool sedan = false, string bodyClass = "")
    {
        var key = BeamNGMeshCache.KeyFor(car.ZipPath, "dae_" + Path.GetFileNameWithoutExtension(car.DaeEntry));
        if (!BeamNGMeshCache.TryLoad(key, out var cached))
        {
            cached = ParseVehicle(car);
            BeamNGMeshCache.Save(key, cached);
        }

        var materials = BeamNGSurface.ParseMaterials(BeamNGVehicleCatalog.ReadMaterialsJson(car.ZipPath));
        var factory = BeamNGFactoryConfig.ResolveFactoryMeshes(car.ZipPath, car.Id, sportTrim, bodyClass, out var factoryLog);
        if (!BeamNGFactoryConfig.IsCompleteFactorySet(factory, fullCar: true, out var incomplete))
        {
            factoryLog = (string.IsNullOrWhiteSpace(factoryLog) ? "" : factoryLog + " ")
                + incomplete + " Falling back to the strict showroom name filter.";
            factory = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        var kept = FilterShowroomParts(cached, factory, includeMechanical, sportTrim, sedan, out var useFactory);
        if (!useFactory)
            kept = BeamNGStockFilter.SelectStockVariants(kept, p => p.Name, sportTrim);

        var model = new ImportedModel();
        foreach (var part in kept)
        {
            var surface = BeamNGSurface.Resolve(part.Name, part.Material, materials);
            model.Objects.Add(new ImportedObject
            {
                Name = part.Name,
                Material = part.Material,
                Surface = surface,
                Mesh = part.Mesh.Clone()
            });
        }

        if (model.Objects.Count == 0)
            throw new ImportException(car.DisplayName + " has no stock showroom meshes after trim filtering.");

        // BeamNG DAE meshes are already at factory ride height relative to the hubs.
        model.WheelHubs = MeasureHubs(cached, 0f);
        model.BodyClass = bodyClass;
        model.Log = "Loaded " + model.Objects.Count + " stock parts from " + car.DisplayName
            + (useFactory ? " using the factory config mesh set." : ". " + factoryLog);
        return model;
    }

    public static List<CachedBeamNGPart> FilterShowroomParts(
        List<CachedBeamNGPart> cached,
        HashSet<string> factory,
        bool includeMechanical,
        bool sportTrim,
        bool sedan,
        out bool useFactory)
    {
        useFactory = factory.Count >= 20;
        var kept = new List<CachedBeamNGPart>();
        var hasExteriorBumper = cached.Any(p =>
            BeamNGStockFilter.IsFactoryMesh(p.Name, factory)
            && p.Name.Contains("bumper", StringComparison.OrdinalIgnoreCase)
            && !BeamNGStockFilter.IsInternalStructure(p.Name));
        foreach (var part in cached)
        {
            if (useFactory)
            {
                // The .pc + .jbeam whitelist is authoritative. Widebody, aero, and sport meshes stay.
                if (BeamNGStockFilter.IsDamagedMesh(part.Name)) continue;
                if ((part.Material ?? "").Contains("glass_invisible", StringComparison.OrdinalIgnoreCase)) continue;
                if (!includeMechanical && BeamNGStockFilter.IsMechanicalNode(part.Name)) continue;
                if (BeamNGStockFilter.IsInternalStructure(part.Name) && (hasExteriorBumper || part.Name.Contains("collision", StringComparison.OrdinalIgnoreCase) || part.Name.Contains("coll", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (!BeamNGStockFilter.IsFactoryMesh(part.Name, factory)) continue;
            }
            else if (!BeamNGStockFilter.KeepStockNode(part.Name, includeMechanical, sportTrim, sedan)
                || (part.Material ?? "").Contains("glass_invisible", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            kept.Add(part);
        }
        // A resolved .pc + .jbeam set stays authoritative. Fall back only when that set kept no body mesh.
        if (useFactory && !kept.Any(p => BeamNGFactoryConfig.IsBodyOrChassisMesh(p.Name)))
        {
            useFactory = false;
            kept.Clear();
            foreach (var part in cached)
            {
                if (!BeamNGStockFilter.KeepStockNode(part.Name, includeMechanical, sportTrim, sedan)) continue;
                if ((part.Material ?? "").Contains("glass_invisible", StringComparison.OrdinalIgnoreCase)) continue;
                kept.Add(part);
            }
        }
        return kept;
    }

    private static float GroundShift(List<CachedBeamNGPart> parts)
    {
        var minZ = float.MaxValue;
        foreach (var part in parts)
        {
            part.Mesh.RecalculateBounds();
            if (!part.Mesh.Bounds.IsEmpty)
                minZ = MathF.Min(minZ, part.Mesh.Bounds.Min.Z);
        }
        return minZ == float.MaxValue ? 0f : minZ;
    }

    private static List<WheelHubMark> MeasureHubs(List<CachedBeamNGPart> parts, float groundShift)
    {
        var named = CollectHubSamples(parts, hubsOnly: true);
        var samples = named.Count >= 2 ? named : CollectHubSamples(parts, hubsOnly: false);
        if (samples.Count < 2) return new List<WheelHubMark>();
        var midY = samples.Average(s => s.Y);
        var front = samples.Where(s => s.Y <= midY || s.Corner.StartsWith('F')).ToList();
        var rear = samples.Where(s => s.Y > midY || s.Corner.StartsWith('R')).ToList();
        if (front.Count == 0 || rear.Count == 0)
        {
            front = samples.Where(s => s.Y <= midY).ToList();
            rear = samples.Where(s => s.Y > midY).ToList();
        }
        if (front.Count == 0 || rear.Count == 0) return new List<WheelHubMark>();

        var xFront = TrackAbs(front);
        var xRear = TrackAbs(rear);
        if (xRear < 0.20f) xRear = xFront;
        if (xFront < 0.20f) xFront = xRear;
        if (xFront < 0.20f) return new List<WheelHubMark>();

        var yFront = front.Average(s => s.Y);
        var yRear = rear.Average(s => s.Y);
        var zFront = front.Average(s => s.Z) - groundShift;
        var zRear = rear.Average(s => s.Z) - groundShift;
        return
        [
            new WheelHubMark { Corner = "FL", X = xFront, Y = yFront, Z = zFront },
            new WheelHubMark { Corner = "FR", X = -xFront, Y = yFront, Z = zFront },
            new WheelHubMark { Corner = "RL", X = xRear, Y = yRear, Z = zRear },
            new WheelHubMark { Corner = "RR", X = -xRear, Y = yRear, Z = zRear }
        ];
    }

    private static float TrackAbs(List<(string Corner, float X, float Y, float Z)> samples)
    {
        var sided = samples.Where(s => MathF.Abs(s.X) >= 0.20f).Select(s => MathF.Abs(s.X)).ToList();
        if (sided.Count > 0) return sided.Average();
        return samples.Max(s => MathF.Abs(s.X));
    }

    private static List<(string Corner, float X, float Y, float Z)> CollectHubSamples(List<CachedBeamNGPart> parts, bool hubsOnly)
    {
        var samples = new List<(string Corner, float X, float Y, float Z)>();
        foreach (var part in parts)
        {
            if (!BeamNGStockFilter.IsHubLocator(part.Name) || part.Mesh.Vertices.Count == 0) continue;
            if (hubsOnly && !part.Name.Contains("hub", StringComparison.OrdinalIgnoreCase)) continue;
            part.Mesh.RecalculateBounds();
            if (part.Mesh.Bounds.IsEmpty) continue;
            var c = part.Mesh.Bounds.Center;
            samples.Add((CornerFromName(part.Name), c.X, c.Y, c.Z));
        }
        return samples;
    }

    private static string CornerFromName(string name)
    {
        var text = name.ToLowerInvariant();
        if (text.Contains("_fl") || text.Contains("fl_") || text.EndsWith("fl")) return "FL";
        if (text.Contains("_fr") || text.Contains("fr_") || text.EndsWith("fr")) return "FR";
        if (text.Contains("_rl") || text.Contains("rl_") || text.EndsWith("rl")) return "RL";
        if (text.Contains("_rr") || text.Contains("rr_") || text.EndsWith("rr")) return "RR";
        return "";
    }

    public static List<CachedBeamNGPart> ParseVehicle(BeamNGVehicleZip car)
    {
        var options = new ImportOptions
        {
            AlignToBeamNG = false,
            FlipX = false,
            AimNarrowEndToNegativeY = false,
            UpAxis = UpAxisPreference.Auto
        };
        using var stream = BeamNGVehicleCatalog.OpenDaeStream(car);
        var model = DaeImport.ImportStream(stream, car.Id + ".dae", options);
        var materials = BeamNGSurface.ParseMaterials(BeamNGVehicleCatalog.ReadMaterialsJson(car.ZipPath));
        var parts = new List<CachedBeamNGPart>();
        foreach (var obj in model.Objects)
        {
            if (obj.Mesh.Faces.Count == 0) continue;
            if ((obj.Material ?? "").Contains("glass_invisible", StringComparison.OrdinalIgnoreCase)) continue;
            obj.Mesh.RecalculateAll();
            parts.Add(new CachedBeamNGPart
            {
                Name = obj.Name,
                Material = obj.Material ?? "",
                Surface = BeamNGSurface.Resolve(obj.Name, obj.Material ?? "", materials),
                Mesh = obj.Mesh
            });
        }
        return parts;
    }

    public static List<CachedBeamNGPart> ParseDae(string zipPath, string daeEntry)
    {
        var options = new ImportOptions
        {
            AlignToBeamNG = false,
            FlipX = false,
            AimNarrowEndToNegativeY = false,
            UpAxis = UpAxisPreference.Auto
        };
        using var stream = BeamNGVehicleCatalog.OpenDaeStream(zipPath, daeEntry)
            ?? throw new ImportException("Missing " + daeEntry);
        var model = DaeImport.ImportStream(stream, Path.GetFileName(daeEntry), options);
        var materials = BeamNGSurface.ParseMaterials(BeamNGVehicleCatalog.ReadMaterialsJson(zipPath));
        var parts = new List<CachedBeamNGPart>();
        foreach (var obj in model.Objects)
        {
            if (obj.Mesh.Faces.Count == 0) continue;
            if ((obj.Material ?? "").Contains("glass_invisible", StringComparison.OrdinalIgnoreCase)) continue;
            obj.Mesh.RecalculateAll();
            parts.Add(new CachedBeamNGPart
            {
                Name = obj.Name,
                Material = obj.Material ?? "",
                Surface = BeamNGSurface.Resolve(obj.Name, obj.Material ?? "", materials),
                Mesh = obj.Mesh
            });
        }
        return parts;
    }

    public static void ApplyToProject(StudioSession session, BeamNGVehicleZip car, ImportedModel model)
    {
        session.Edit("Import BeamNG car", () => ApplyLoaded(session, car, model));
    }

    public static void ApplyLoaded(StudioSession session, BeamNGVehicleZip car, ImportedModel model)
    {
        session.Project.Objects.Clear();
        var added = SceneGraph.AddImported(session.Project, model);
        for (var i = 0; i < added.Count; i++)
        {
            var obj = added[i];
            // Split material groups share a node name. Match by import order, never by the first name prefix.
            var src = i < model.Objects.Count ? model.Objects[i] : null;
            var surface = src?.Surface;
            if (string.IsNullOrWhiteSpace(surface))
                surface = BeamNGSurface.Resolve(src?.Name ?? obj.Name, src?.Material ?? "", new Dictionary<string, BeamNGSurface.MaterialInfo>());
            var part = new AssetPart { Name = src?.Name ?? obj.Name, Material = src?.Material ?? "", Surface = surface, Mesh = obj.Mesh };
            if (IsExteriorBodyPanel(part.Name, part.Material) && part.Surface is "Trim" or "Interior")
                part.Surface = "Paint";
            BeamNGSurface.ApplyPreset(part);
            if (BeamNGSurface.IsHeadlightGlass(part.Material) || BeamNGSurface.IsHeadlightGlass(part.Name))
            {
                part.Surface = "Glass";
                part.Opacity = 0.28f;
                part.BaseColor = BeamNGSurface.HeadlightGlassColor;
                part.Roughness = 0.03f;
                part.Metallic = 0.02f;
            }
            obj.Surface = part.Surface;
            obj.Category = CategoryFor(src?.Name ?? obj.Name, obj.Surface);
            obj.CategoryManuallySet = true;
            obj.Properties = ComponentPropertyFactory.Create(obj.Category);
            obj.ClassificationReason = "Imported read-only from the local BeamNG.drive install.";
            obj.BaseColor = StudioAssets.Hex(part.BaseColor);
            obj.Metallic = part.Metallic;
            obj.Roughness = part.Roughness;
            obj.Clearcoat = part.Clearcoat;
            obj.ClearcoatRoughness = part.ClearcoatRoughness;
            obj.Ior = part.Ior;
            obj.Opacity = part.Opacity;
            obj.Gloss = 1f - obj.Roughness;
            obj.TwoSided = true;
        }
        session.Project.WheelHubs = model.WheelHubs;
        session.Project.BodyClass = model.BodyClass;
        MountMissingWheels(session.Project, car.VehiclesFolder, car.Id, model.BodyClass);
        session.Project.Name = car.DisplayName;
        session.Project.Specs.CarModelName = "bms_" + car.Id;
        session.Project.ShowBlueprint = false;
        session.Project.ShowJBeam = false;
        var body = added.Where(o => o.Category == ComponentCategory.BodyShell)
            .OrderByDescending(o => o.Mesh.TriangleCount)
            .FirstOrDefault() ?? added.FirstOrDefault();
        if (body != null) session.Project.SelectOnly(body.Id);
    }

    private static bool IsExteriorBodyPanel(string name, string material)
    {
        var text = (name ?? "") + " " + (material ?? "");
        if (text.Contains("interior", StringComparison.OrdinalIgnoreCase)
            || text.Contains("trim-material", StringComparison.OrdinalIgnoreCase)
            || text.Contains("trim_material", StringComparison.OrdinalIgnoreCase)
            || text.Contains("liner", StringComparison.OrdinalIgnoreCase)
            || text.Contains("doorpanel", StringComparison.OrdinalIgnoreCase)
            || text.Contains("door_panel", StringComparison.OrdinalIgnoreCase)
            || text.Contains("seat", StringComparison.OrdinalIgnoreCase))
            return false;
        var node = name ?? "";
        return node.Contains("quarter", StringComparison.OrdinalIgnoreCase)
            || node.Contains("fender", StringComparison.OrdinalIgnoreCase)
            || node.Contains("body", StringComparison.OrdinalIgnoreCase)
            || node.Contains("door", StringComparison.OrdinalIgnoreCase)
            || node.Contains("hood", StringComparison.OrdinalIgnoreCase)
            || node.Contains("bumper", StringComparison.OrdinalIgnoreCase)
            || node.Contains("tailgate", StringComparison.OrdinalIgnoreCase);
    }

    public static ComponentCategory CategoryFor(string name, string surface)
    {
        var text = name.ToLowerInvariant();
        if (surface == "Glass" || text.Contains("glass") || text.Contains("windshield") || text.Contains("window"))
            return ComponentCategory.Window;
        if (text.Contains("steer"))
            return ComponentCategory.SteeringWheel;
        if (text.Contains("arch") || text.Contains("well") || text.Contains("wheeldata"))
            return ComponentCategory.BodyShell;
        if (text.Contains("tire") || text.Contains("tyre") || text.Contains("rim")
            || (text.Contains("wheel") && !text.Contains("arch") && !text.Contains("well")))
            return ComponentCategory.Wheel;
        if (text.Contains("headlight") || text.Contains("foglight"))
            return ComponentCategory.Headlight;
        if (text.Contains("taillight") || text.Contains("trunklight"))
            return ComponentCategory.Taillight;
        if (text.Contains("mirror"))
            return ComponentCategory.Mirror;
        if (text.Contains("door"))
            return ComponentCategory.Door;
        if (text.Contains("hood"))
            return ComponentCategory.Hood;
        if (text.Contains("trunk") || text.Contains("tailgate"))
            return ComponentCategory.Trunk;
        if (text.Contains("bumper"))
            return ComponentCategory.Bumper;
        if (text.Contains("fender"))
            return ComponentCategory.Fender;
        if (text.Contains("seat"))
            return ComponentCategory.Seat;
        if (text.Contains("dash"))
            return ComponentCategory.Dashboard;
        if (text.Contains("steer"))
            return ComponentCategory.SteeringWheel;
        if (text.Contains("exhaust"))
            return ComponentCategory.Exhaust;
        if (text.Contains("grille"))
            return ComponentCategory.Radiator;
        if (surface == "Interior")
            return ComponentCategory.Seat;
        return ComponentCategory.BodyShell;
    }

    public static void MountMissingWheels(BmsProject project, string? vehiclesFolder = null, string? carId = null, string bodyClass = "")
    {
        _ = vehiclesFolder;
        _ = carId;
        if (string.IsNullOrWhiteSpace(bodyClass)) bodyClass = project.BodyClass;
        if (CountCompleteWheelCorners(project) >= 4)
        {
            SeatTiresOnGround(project);
            return;
        }

        RemoveIncompleteWheels(project);

        var bounds = SceneGraph.VehicleBounds(project);
        if (bounds.IsEmpty) return;
        var length = MathF.Max(bounds.Size.X, bounds.Size.Y);
        var width = MathF.Min(bounds.Size.X, bounds.Size.Y);
        var longIsY = bounds.Size.Y >= bounds.Size.X;
        var (front, rear, radius, track) = DetectWheelArches(project, bounds, length, width, longIsY);
        var hubs = project.WheelHubs;
        var hubZ = radius;
        if (hubs.Count >= 4)
        {
            front = hubs.Where(h => h.Corner.StartsWith('F')).Average(h => h.Y);
            rear = hubs.Where(h => h.Corner.StartsWith('R')).Average(h => h.Y);
            if (rear < front) (front, rear) = (rear, front);
            var hubTrack = hubs.Max(h => MathF.Abs(h.X)) * 2f;
            if (hubTrack > 1.0f && hubTrack < 2.3f) track = hubTrack;
            var zFront = hubs.Where(h => h.Corner.StartsWith('F')).Average(h => h.Z);
            var zRear = hubs.Where(h => h.Corner.StartsWith('R')).Average(h => h.Z);
            hubZ = (zFront + zRear) * 0.5f;
            if (hubZ > 0.22f && hubZ < 0.48f) radius = hubZ;
        }

        var suv = bodyClass is "SUV" or "Pickup";
        var tireWidth = suv ? 0.275f : 0.245f;
        radius = suv ? 0.405f : 0.345f;
        var bodyBox = BodyLengthBounds(project);
        var frontIsNegY = FrontIsNegativeY(project, bodyBox);
        ClampAxleStations(bodyBox, frontIsNegY, suv, ref front, ref rear);
        if (hubZ < 0.22f || hubZ > 0.48f) hubZ = radius;
        var bodyHalf = FenderHalfWidth(project, hubZ, front, rear, width);
        // Flush the outer sidewall with the fender arch. Mirrors are excluded from the half-width.
        var xCenter = MathF.Max(0.45f, bodyHalf - tireWidth * 0.48f);
        var xFront = xCenter;
        var xRear = xCenter;

        var parts = BuildShowroomWheel(radius, tireWidth);
        var reason = "Mounted a complete showroom wheel with tire, alloy rim, rotor, and caliper.";
        foreach (var corner in new[] { "FL", "FR", "RL", "RR" })
        {
            var hub = hubs.FirstOrDefault(h => h.Corner == corner);
            var left = corner is "FL" or "RL";
            var xAbs = corner.StartsWith('F') ? xFront : xRear;
            var x = left ? xAbs : -xAbs;
            var y = corner.StartsWith('F') ? front : rear;
            var z = hubZ;
            if (longIsY)
                PlaceMountedWheel(project, parts, "Wheel " + corner, x, y, z, 1f, radius, left ? ComponentSide.Left : ComponentSide.Right, !left, reason);
            else
                PlaceMountedWheel(project, parts, "Wheel " + corner, y, x, z, 1f, radius, left ? ComponentSide.Left : ComponentSide.Right, !left, reason);
        }
        // Keep factory hub-to-body clearance. Move body and wheels together so the tires sit on Z = 0.
        SeatTiresOnGround(project);
    }

    private static int CountCompleteWheelCorners(BmsProject project)
    {
        var bounds = SceneGraph.VehicleBounds(project);
        if (bounds.IsEmpty) return 0;
        var midY = bounds.Center.Y;
        var tires = new HashSet<string>();
        foreach (var obj in project.Objects)
        {
            if (!IsRoadWheelMesh(obj)) continue;
            var tire = obj.Surface == "Rubber" || obj.Name.Contains("tire", StringComparison.OrdinalIgnoreCase) || obj.Name.Contains("tyre", StringComparison.OrdinalIgnoreCase);
            if (!tire) continue;
            var c = SceneGraph.WorldBounds(project, obj).Center;
            tires.Add((c.Y <= midY ? "F" : "R") + (c.X >= 0f ? "L" : "R"));
        }
        return tires.Count;
    }

    private static void RemoveIncompleteWheels(BmsProject project)
    {
        project.Objects.RemoveAll(o =>
            IsRoadWheelMesh(o)
            && ((o.ClassificationReason ?? "").Contains("Mounted", StringComparison.OrdinalIgnoreCase)
                || o.FixtureId == "beamng_wheel"
                || o.Name.StartsWith("Wheel ", StringComparison.OrdinalIgnoreCase)));
    }

    private static void AlignBodyOverTires(BmsProject project, float radius)
    {
        var body = project.Objects.Where(o => !IsRoadWheelMesh(o)).ToList();
        if (body.Count == 0) return;
        var hubs = project.WheelHubs;
        var archZ = hubs.Count >= 4 ? hubs.Average(h => h.Z) : radius;
        // Shift the body so the factory hub height sits on the tire axle.
        var shift = radius - archZ;
        if (MathF.Abs(shift) < 0.004f) return;
        foreach (var obj in body)
        {
            foreach (var v in obj.Mesh.Vertices)
                v.Position = new System.Numerics.Vector3(v.Position.X, v.Position.Y, v.Position.Z + shift);
            obj.Mesh.RecalculateAll();
        }
        foreach (var hub in hubs)
            hub.Z += shift;
    }

    private static void FitWheelToWells(BmsProject project, List<WheelHubMark> hubs, bool sportSedan, ref float radius, ref float tireWidth)
    {
        var samples = new List<float>();
        var widths = new List<float>();
        foreach (var hub in hubs)
        {
            var radial = new List<float>();
            var minX = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            foreach (var obj in project.Objects)
            {
                if (IsRoadWheelMesh(obj)) continue;
                if (obj.Name.Contains("mirror", StringComparison.OrdinalIgnoreCase)) continue;
                var world = SceneGraph.WorldMatrix(project, obj);
                foreach (var v in obj.Mesh.Vertices)
                {
                    var p = System.Numerics.Vector3.Transform(v.Position, world);
                    if (MathF.Abs(p.Y - hub.Y) > 0.48f) continue;
                    if (MathF.Abs(p.X) < 0.35f) continue;
                    if (hub.X != 0f && MathF.Sign(p.X) != MathF.Sign(hub.X) && MathF.Abs(hub.X) > 0.2f) continue;
                    minX = MathF.Min(minX, p.X);
                    maxX = MathF.Max(maxX, p.X);
                    var dy = p.Y - hub.Y;
                    var dz = p.Z - hub.Z;
                    var dist = MathF.Sqrt(dy * dy + dz * dz);
                    if (dist > 0.24f && dist < 0.52f && p.Z > hub.Z - 0.08f)
                        radial.Add(dist);
                }
            }
            if (radial.Count >= 8)
            {
                radial.Sort();
                samples.Add(radial[radial.Count / 5]);
            }
            if (!float.IsInfinity(minX) && maxX > minX)
                widths.Add(maxX - minX);
        }

        if (samples.Count > 0)
        {
            var opening = samples.Average();
            var fitted = opening - 0.012f;
            if (fitted > 0.28f && fitted < 0.42f)
                radius = fitted;
        }
        if (sportSedan)
        {
            // 235/40R18 is 0.322 m. A showroom sport sedan fills the arch at 0.33-0.35 m.
            if (radius < 0.33f || radius > 0.35f) radius = 0.335f;
            tireWidth = 0.235f;
        }
        if (widths.Count > 0)
        {
            var well = widths.Average();
            if (well > 0.16f && well < 0.42f)
                tireWidth = Math.Clamp(well * 0.78f, 0.205f, 0.255f);
        }
    }

    private static (float MinY, float MaxY) BodyLengthBounds(BmsProject project)
    {
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        foreach (var obj in project.Objects)
        {
            if (IsRoadWheelMesh(obj)) continue;
            if (obj.Name.Contains("mirror", StringComparison.OrdinalIgnoreCase)) continue;
            var box = SceneGraph.WorldBounds(project, obj);
            if (box.IsEmpty) continue;
            minY = MathF.Min(minY, box.Min.Y);
            maxY = MathF.Max(maxY, box.Max.Y);
        }
        if (float.IsInfinity(minY) || maxY - minY < 1.5f)
            return (-2.2f, 2.2f);
        return (minY, maxY);
    }

    private static bool FrontIsNegativeY(BmsProject project, (float MinY, float MaxY) body)
    {
        float? nose = null;
        float? tail = null;
        foreach (var obj in project.Objects)
        {
            var name = obj.Name;
            var box = SceneGraph.WorldBounds(project, obj);
            if (box.IsEmpty) continue;
            if (name.Contains("headlight", StringComparison.OrdinalIgnoreCase) || name.Contains("hood", StringComparison.OrdinalIgnoreCase))
                nose = nose == null ? box.Center.Y : (nose.Value + box.Center.Y) * 0.5f;
            if (name.Contains("taillight", StringComparison.OrdinalIgnoreCase) || name.Contains("trunk", StringComparison.OrdinalIgnoreCase))
                tail = tail == null ? box.Center.Y : (tail.Value + box.Center.Y) * 0.5f;
        }
        if (nose != null && tail != null && MathF.Abs(nose.Value - tail.Value) > 0.4f)
            return nose.Value < tail.Value;
        _ = body;
        // BeamNG DAE files put the nose on -Y and the tail on +Y.
        return true;
    }

    private static void ClampAxleStations((float MinY, float MaxY) body, bool frontIsNegY, bool suv, ref float front, ref float rear)
    {
        var length = MathF.Max(1.5f, body.MaxY - body.MinY);
        var frontDist = frontIsNegY ? front - body.MinY : body.MaxY - front;
        var rearDist = frontIsNegY ? body.MaxY - rear : rear - body.MinY;
        if (frontDist < 0.16f * length || frontDist > 0.27f * length)
        {
            var place = (suv ? 0.195f : 0.210f) * length;
            front = frontIsNegY ? body.MinY + place : body.MaxY - place;
        }
        if (rearDist < 0.17f * length || rearDist > 0.29f * length)
        {
            var place = (suv ? 0.235f : 0.225f) * length;
            rear = frontIsNegY ? body.MaxY - place : body.MinY + place;
        }
    }

    private static float FenderHalfWidth(BmsProject project, float hubZ, float frontY, float rearY, float fallbackWidth)
    {
        var half = 0f;
        var hits = 0;
        foreach (var obj in project.Objects)
        {
            if (IsRoadWheelMesh(obj)) continue;
            if (obj.Name.Contains("mirror", StringComparison.OrdinalIgnoreCase)) continue;
            var world = SceneGraph.WorldMatrix(project, obj);
            foreach (var v in obj.Mesh.Vertices)
            {
                var p = System.Numerics.Vector3.Transform(v.Position, world);
                if (p.Z < hubZ - 0.08f || p.Z > hubZ + 0.42f) continue;
                if (MathF.Abs(p.Y - frontY) > 0.55f && MathF.Abs(p.Y - rearY) > 0.55f) continue;
                half = MathF.Max(half, MathF.Abs(p.X));
                hits++;
            }
        }
        if (hits < 12 || half < 0.45f)
            return BodyHalfWidth(project, fallbackWidth);
        return half;
    }

    private static float BodyHalfWidth(BmsProject project, float fallbackWidth)
    {
        var half = 0f;
        foreach (var obj in project.Objects)
        {
            if (IsRoadWheelMesh(obj)) continue;
            if (obj.Name.Contains("mirror", StringComparison.OrdinalIgnoreCase)) continue;
            var box = SceneGraph.WorldBounds(project, obj);
            if (box.IsEmpty) continue;
            half = MathF.Max(half, MathF.Max(MathF.Abs(box.Min.X), MathF.Abs(box.Max.X)));
        }
        if (half < 0.45f) half = MathF.Max(0.55f, fallbackWidth * 0.5f);
        return half;
    }

    private static int CountRoadWheelCorners(BmsProject project)
    {
        var bounds = SceneGraph.VehicleBounds(project);
        if (bounds.IsEmpty) return 0;
        var midY = bounds.Center.Y;
        var corners = new HashSet<string>();
        foreach (var obj in project.Objects)
        {
            if (!IsRoadWheelMesh(obj)) continue;
            obj.Mesh.RecalculateBounds();
            var c = obj.Mesh.Bounds.Center;
            var key = (c.Y <= midY ? "F" : "R") + (c.X >= 0f ? "L" : "R");
            corners.Add(key);
        }
        return corners.Count;
    }

    private static List<string> MissingCorners(BmsProject project)
    {
        var have = new HashSet<string>();
        var bounds = SceneGraph.VehicleBounds(project);
        var midY = bounds.IsEmpty ? 0f : bounds.Center.Y;
        foreach (var obj in project.Objects)
        {
            if (!IsRoadWheelMesh(obj)) continue;
            obj.Mesh.RecalculateBounds();
            var c = obj.Mesh.Bounds.Center;
            have.Add((c.Y <= midY ? "F" : "R") + (c.X >= 0f ? "L" : "R"));
        }
        return new[] { "FL", "FR", "RL", "RR" }.Where(c => !have.Contains(c)).ToList();
    }

    private static bool IsRoadWheelMesh(SceneObject obj)
    {
        var name = obj.Name;
        if (name.Contains("steer", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Contains("arch", StringComparison.OrdinalIgnoreCase) || name.Contains("well", StringComparison.OrdinalIgnoreCase))
            return false;
        obj.Mesh.RecalculateBounds();
        var size = obj.Mesh.Bounds.Size;
        var radius = MathF.Max(size.Z, size.Y) * 0.5f;
        if (radius < 0.16f || radius > 0.62f) return false;
        var named = obj.Category is ComponentCategory.Wheel or ComponentCategory.Tire or ComponentCategory.Rim
            || name.Contains("tire", StringComparison.OrdinalIgnoreCase)
            || name.Contains("tyre", StringComparison.OrdinalIgnoreCase)
            || name.Contains("rim", StringComparison.OrdinalIgnoreCase)
            || (name.Contains("wheel", StringComparison.OrdinalIgnoreCase) && !name.Contains("steer", StringComparison.OrdinalIgnoreCase));
        return named;
    }

    public static List<AssetPart> BuildShowroomWheel(float radius, float width)
    {
        var tire = new EditableMesh();
        var rim = new EditableMesh();
        var barrel = new EditableMesh();
        var disc = new EditableMesh();
        var caliper = new EditableMesh();
        const int segs = 32;
        var rimRadius = radius * 0.62f;
        AddLatheTire(tire, radius, rimRadius, width, segs);
        var xOuter = width * 0.34f;
        AddRing(barrel, rimRadius * 0.98f, rimRadius * 0.42f, width * 0.62f, segs);
        AddRing(rim, rimRadius * 1.02f, rimRadius * 0.90f, width * 0.10f, segs, xOuter);
        for (var i = 0; i < 10; i++)
            AddSpokePrism(rim, i * MathF.Tau / 10f, radius * 0.16f, radius * 0.56f, width * 0.062f, width * 0.075f, xOuter);
        AddRing(rim, radius * 0.15f, radius * 0.035f, width * 0.08f, 20, xOuter + width * 0.02f);
        AddHubCap(rim, radius * 0.145f, xOuter + width * 0.055f, 20);
        for (var i = 0; i < 5; i++)
        {
            var a = i * MathF.Tau / 5f;
            AddBox(rim, width * 0.045f, radius * 0.038f, radius * 0.038f, xOuter + width * 0.03f, MathF.Cos(a) * radius * 0.09f, MathF.Sin(a) * radius * 0.09f);
        }
        var xRotor = width * 0.10f;
        AddRing(disc, radius * 0.46f, radius * 0.14f, 0.028f, 32, xRotor);
        AddBox(caliper, 0.045f, 0.07f, 0.13f, xRotor, radius * 0.30f, 0f);
        tire.RecalculateAll();
        rim.RecalculateAll();
        barrel.RecalculateAll();
        disc.RecalculateAll();
        caliper.RecalculateAll();
        return
        [
            WheelPart("Tire", "Rubber", tire, 0x14, 0x14, 0x17, 0.00f, 0.88f),
            WheelPart("Rim", "Chrome", rim, 0xD1, 0xD6, 0xDE, 0.85f, 0.22f),
            WheelPart("Barrel", "Trim", barrel, 0x24, 0x26, 0x2B, 0.35f, 0.42f),
            WheelPart("Brake disc", "Chrome", disc, 0xAD, 0xB3, 0xB8, 0.72f, 0.34f),
            WheelPart("Caliper", "Trim", caliper, 0xC7, 0x1A, 0x1A, 0.28f, 0.22f)
        ];
    }

    private static AssetPart WheelPart(string name, string surface, EditableMesh mesh, int r, int g, int b, float metallic, float roughness)
    {
        return new AssetPart
        {
            Name = name,
            Surface = surface,
            Mesh = mesh,
            Metallic = metallic,
            Roughness = roughness,
            Clearcoat = surface == "Chrome" ? 0.18f : 0f,
            Opacity = 1f,
            BaseColor = new System.Numerics.Vector4(r / 255f, g / 255f, b / 255f, 1f)
        };
    }

    private static void AddLatheTire(EditableMesh mesh, float outer, float rimRadius, float width, int segs)
    {
        var half = width * 0.5f;
        // Closed tire cross-section: bead, rounded sidewall, shoulder, tread, and the matching inner bead.
        (float X, float R)[] profile =
        [
            (-half * 0.70f, rimRadius),
            (-half * 0.92f, rimRadius + outer * 0.03f),
            (-half, outer * 0.78f),
            (-half * 0.98f, outer * 0.90f),
            (-half * 0.84f, outer * 0.97f),
            (-half * 0.52f, outer),
            (0f, outer * 1.012f),
            (half * 0.52f, outer),
            (half * 0.84f, outer * 0.97f),
            (half * 0.98f, outer * 0.90f),
            (half, outer * 0.78f),
            (half * 0.92f, rimRadius + outer * 0.03f),
            (half * 0.70f, rimRadius)
        ];
        var start = mesh.Vertices.Count;
        for (var i = 0; i < segs; i++)
        {
            var a = i * MathF.Tau / segs;
            var c = MathF.Cos(a);
            var s = MathF.Sin(a);
            foreach (var point in profile)
                mesh.AddVertex(new System.Numerics.Vector3(point.X, c * point.R, s * point.R));
        }
        var stride = profile.Length;
        for (var i = 0; i < segs; i++)
        {
            var n = (i + 1) % segs;
            var angle = (i + 0.5f) * MathF.Tau / segs;
            var radialY = MathF.Cos(angle);
            var radialZ = MathF.Sin(angle);
            for (var p = 0; p < stride; p++)
            {
                var q = (p + 1) % stride;
                var a = start + i * stride + p;
                var b = start + n * stride + p;
                var c = start + n * stride + q;
                var d = start + i * stride + q;
                // Profile runs clockwise in (X, radius). Rotate the edge 90 degrees CCW for the outward normal.
                var dx = profile[q].X - profile[p].X;
                var dr = profile[q].R - profile[p].R;
                var outward = new System.Numerics.Vector3(-dr, dx * radialY, dx * radialZ);
                AddOrientedFace(mesh, outward, a, b, c, d);
            }
        }
    }

    private static void AddHubCap(EditableMesh mesh, float radius, float x, int segs)
    {
        var center = mesh.AddVertex(new System.Numerics.Vector3(x, 0f, 0f));
        var start = mesh.Vertices.Count;
        for (var i = 0; i < segs; i++)
        {
            var a = i * MathF.Tau / segs;
            mesh.AddVertex(new System.Numerics.Vector3(x, MathF.Cos(a) * radius, MathF.Sin(a) * radius));
        }
        for (var i = 0; i < segs; i++)
        {
            var n = (i + 1) % segs;
            AddOrientedFace(mesh, System.Numerics.Vector3.UnitX, center, start + i, start + n);
        }
    }

    private static void AddSpokePrism(EditableMesh mesh, float angle, float inner, float outer, float thick, float depth, float xOuter)
    {
        var c = MathF.Cos(angle);
        var s = MathF.Sin(angle);
        var tx = -s;
        var tz = c;
        var i = mesh.Vertices.Count;
        void Corner(float radial, float side, float x) =>
            mesh.AddVertex(new System.Numerics.Vector3(x, c * radial + tx * side, s * radial + tz * side));
        Corner(inner, -thick, xOuter - depth);
        Corner(inner, thick, xOuter - depth);
        Corner(outer, thick, xOuter - depth);
        Corner(outer, -thick, xOuter - depth);
        Corner(inner, -thick, xOuter + depth);
        Corner(inner, thick, xOuter + depth);
        Corner(outer, thick, xOuter + depth);
        Corner(outer, -thick, xOuter + depth);
        var solid = System.Numerics.Vector3.Zero;
        for (var v = 0; v < 8; v++)
            solid += mesh.Vertices[i + v].Position;
        solid /= 8f;
        AddOrientedFace(mesh, FaceCenter(mesh, i, i + 1, i + 2, i + 3) - solid, i, i + 1, i + 2, i + 3);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 4, i + 7, i + 6, i + 5) - solid, i + 4, i + 7, i + 6, i + 5);
        AddOrientedFace(mesh, FaceCenter(mesh, i, i + 4, i + 5, i + 1) - solid, i, i + 4, i + 5, i + 1);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 1, i + 5, i + 6, i + 2) - solid, i + 1, i + 5, i + 6, i + 2);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 2, i + 6, i + 7, i + 3) - solid, i + 2, i + 6, i + 7, i + 3);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 3, i + 7, i + 4, i) - solid, i + 3, i + 7, i + 4, i);
    }

    private static void AddOrientedFace(EditableMesh mesh, System.Numerics.Vector3 outward, params int[] indices)
    {
        if (indices.Length < 3) return;
        var p0 = mesh.Vertices[indices[0]].Position;
        var p1 = mesh.Vertices[indices[1]].Position;
        var p2 = mesh.Vertices[indices[2]].Position;
        var normal = System.Numerics.Vector3.Cross(p1 - p0, p2 - p0);
        if (System.Numerics.Vector3.Dot(normal, outward) < 0f)
            Array.Reverse(indices);
        mesh.AddFace(indices);
    }

    private static System.Numerics.Vector3 FaceCenter(EditableMesh mesh, params int[] indices)
    {
        var center = System.Numerics.Vector3.Zero;
        foreach (var index in indices)
            center += mesh.Vertices[index].Position;
        return center / Math.Max(1, indices.Length);
    }

    private static List<AssetPart>? TryExtractCommonWheel(string? vehiclesFolder, string? carId)
    {
        try
        {
            var common = BeamNGVehicleCatalog.FindCommonZip(vehiclesFolder);
            if (common == null) return null;
            var prefer = WheelHints(carId);
            string? best = null;
            var bestScore = int.MinValue;
            foreach (var dae in BeamNGVehicleCatalog.ListDaeEntries(common))
            {
                var path = dae.Replace('\\', '/').ToLowerInvariant();
                if (!path.Contains("wheel") || path.Contains("steering") || path.Contains("collision")) continue;
                var score = 1;
                foreach (var hint in prefer)
                    if (path.Contains(hint)) score += 20;
                if (path.Contains("hirochi_wheel") || path.Contains("etk_wheel") || path.Contains("ibishu_wheel")) score += 8;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = dae;
                }
            }
            if (best == null) return null;
            var parsed = ParseDae(common, best);
            var parts = new List<AssetPart>();
            foreach (var part in parsed)
            {
                if (part.Mesh.Faces.Count == 0) continue;
                OrientWheel(part.Mesh);
                var surface = part.Surface;
                if (string.IsNullOrWhiteSpace(surface) || surface == "Paint")
                    surface = part.Name.Contains("tire", StringComparison.OrdinalIgnoreCase) || part.Name.Contains("tyre", StringComparison.OrdinalIgnoreCase) ? "Rubber" : "Chrome";
                var preset = new AssetPart { Name = part.Name, Material = part.Material, Surface = surface, Mesh = part.Mesh };
                BeamNGSurface.ApplyPreset(preset);
                parts.Add(preset);
            }
            return parts.Count == 0 ? null : parts;
        }
        catch
        {
            return null;
        }
    }

    private static string[] WheelHints(string? carId)
    {
        var id = (carId ?? "").ToLowerInvariant();
        if (id.Contains("etk") || id.Contains("scintilla")) return ["etk_wheel", "etk"];
        if (id.Contains("sunburst") || id.Contains("covet") || id.Contains("vivace") || id.Contains("pessima")) return ["hirochi_wheel", "ibishu_wheel", "hirochi", "ibishu"];
        if (id.Contains("barstow") || id.Contains("bastion") || id.Contains("burnside")) return ["wheel", "steel"];
        return ["hirochi_wheel", "etk_wheel", "ibishu_wheel"];
    }

    private static void OrientWheel(EditableMesh mesh)
    {
        mesh.RecalculateBounds();
        var size = mesh.Bounds.Size;
        // Axle is the thin axis. Studio wheels spin around X.
        if (size.X <= size.Y && size.X <= size.Z) return;
        foreach (var v in mesh.Vertices)
        {
            var p = v.Position;
            if (size.Y <= size.X && size.Y <= size.Z)
                v.Position = new System.Numerics.Vector3(p.Y, p.X, p.Z);
            else
                v.Position = new System.Numerics.Vector3(p.Z, p.Y, p.X);
        }
        mesh.RecalculateAll();
        var center = mesh.Bounds.Center;
        foreach (var v in mesh.Vertices)
            v.Position -= center;
        mesh.RecalculateAll();
    }

    private static EditableMesh CombineParts(List<AssetPart> parts)
    {
        var mesh = new EditableMesh();
        foreach (var part in parts)
        {
            var map = new int[part.Mesh.Vertices.Count];
            for (var i = 0; i < part.Mesh.Vertices.Count; i++)
                map[i] = mesh.AddVertex(part.Mesh.Vertices[i].Position);
            foreach (var face in part.Mesh.Faces)
                mesh.AddFace(face.Indices.Select(i => map[i]).ToArray());
        }
        mesh.RecalculateBounds();
        return mesh;
    }

    private static List<AssetPart> BuildFallbackWheel() => BuildShowroomWheel(0.33f, 0.22f);

    private static AssetPart PresetPart(string name, string surface, EditableMesh mesh)
    {
        var part = new AssetPart { Name = name, Surface = surface, Mesh = mesh };
        BeamNGSurface.ApplyPreset(part);
        if (surface == "Trim") part.BaseColor = new System.Numerics.Vector4(0.55f, 0.08f, 0.08f, 1f);
        return part;
    }

    private static void AddRing(EditableMesh mesh, float outer, float inner, float width, int segs, float xOffset = 0f)
    {
        var half = width * 0.5f;
        var start = mesh.Vertices.Count;
        for (var i = 0; i < segs; i++)
        {
            var a = i * MathF.Tau / segs;
            var c = MathF.Cos(a);
            var s = MathF.Sin(a);
            mesh.AddVertex(new System.Numerics.Vector3(xOffset - half, c * outer, s * outer));
            mesh.AddVertex(new System.Numerics.Vector3(xOffset + half, c * outer, s * outer));
            mesh.AddVertex(new System.Numerics.Vector3(xOffset - half, c * inner, s * inner));
            mesh.AddVertex(new System.Numerics.Vector3(xOffset + half, c * inner, s * inner));
        }
        for (var i = 0; i < segs; i++)
        {
            var n = (i + 1) % segs;
            var a = start + i * 4;
            var b = start + n * 4;
            var mid = (i + 0.5f) * MathF.Tau / segs;
            var radial = new System.Numerics.Vector3(0f, MathF.Cos(mid), MathF.Sin(mid));
            AddOrientedFace(mesh, radial, a, b, b + 1, a + 1);
            AddOrientedFace(mesh, -radial, a + 2, a + 3, b + 3, b + 2);
            AddOrientedFace(mesh, -System.Numerics.Vector3.UnitX, a, a + 2, b + 2, b);
            AddOrientedFace(mesh, System.Numerics.Vector3.UnitX, a + 1, b + 1, b + 3, a + 3);
        }
    }

    private static void AddSpoke(EditableMesh mesh, float angle, float length, float thick)
    {
        var c = MathF.Cos(angle);
        var s = MathF.Sin(angle);
        var y = c * length * 0.5f;
        var z = s * length * 0.5f;
        AddBox(mesh, thick, length, thick * 0.7f, 0f, y, z);
    }

    private static void AddBox(EditableMesh mesh, float sx, float sy, float sz, float ox, float oy = 0f, float oz = 0f)
    {
        var hx = sx * 0.5f;
        var hy = sy * 0.5f;
        var hz = sz * 0.5f;
        var i = mesh.Vertices.Count;
        mesh.AddVertex(new System.Numerics.Vector3(ox - hx, oy - hy, oz - hz));
        mesh.AddVertex(new System.Numerics.Vector3(ox + hx, oy - hy, oz - hz));
        mesh.AddVertex(new System.Numerics.Vector3(ox + hx, oy + hy, oz - hz));
        mesh.AddVertex(new System.Numerics.Vector3(ox - hx, oy + hy, oz - hz));
        mesh.AddVertex(new System.Numerics.Vector3(ox - hx, oy - hy, oz + hz));
        mesh.AddVertex(new System.Numerics.Vector3(ox + hx, oy - hy, oz + hz));
        mesh.AddVertex(new System.Numerics.Vector3(ox + hx, oy + hy, oz + hz));
        mesh.AddVertex(new System.Numerics.Vector3(ox - hx, oy + hy, oz + hz));
        var solid = new System.Numerics.Vector3(ox, oy, oz);
        AddOrientedFace(mesh, FaceCenter(mesh, i, i + 1, i + 2, i + 3) - solid, i, i + 1, i + 2, i + 3);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 4, i + 7, i + 6, i + 5) - solid, i + 4, i + 7, i + 6, i + 5);
        AddOrientedFace(mesh, FaceCenter(mesh, i, i + 4, i + 5, i + 1) - solid, i, i + 4, i + 5, i + 1);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 1, i + 5, i + 6, i + 2) - solid, i + 1, i + 5, i + 6, i + 2);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 2, i + 6, i + 7, i + 3) - solid, i + 2, i + 6, i + 7, i + 3);
        AddOrientedFace(mesh, FaceCenter(mesh, i + 3, i + 7, i + 4, i) - solid, i + 3, i + 7, i + 4, i);
    }

    private static void GroundWheels(BmsProject project)
    {
        var wheels = project.Objects.Where(IsRoadWheelMesh).ToList();
        if (wheels.Count == 0) return;
        var minZ = wheels.Min(w =>
        {
            w.Mesh.RecalculateBounds();
            return w.Mesh.Bounds.Min.Z + w.Transform.Translation.Z;
        });
        if (MathF.Abs(minZ) < 0.002f) return;
        foreach (var obj in project.Objects)
        {
            foreach (var v in obj.Mesh.Vertices)
                v.Position = new System.Numerics.Vector3(v.Position.X, v.Position.Y, v.Position.Z - minZ);
            obj.Mesh.RecalculateAll();
        }
    }

    private static (float Front, float Rear, float Radius, float Track) DetectWheelArches(
        BmsProject project, Aabb bounds, float length, float width, bool longIsY)
    {
        var radius = Math.Clamp(bounds.Size.Z * 0.22f, 0.28f, 0.40f);
        var track = Math.Clamp(width * 0.86f, 1.35f, 1.85f);
        var minLong = longIsY ? bounds.Min.Y : bounds.Min.X;
        var front = minLong + length * 0.22f;
        var rear = minLong + length * 0.78f;

        const int bins = 40;
        var minZ = new float[bins];
        var hits = new int[bins];
        Array.Fill(minZ, float.PositiveInfinity);
        foreach (var obj in project.Objects)
        {
            if (obj.Category is ComponentCategory.Wheel or ComponentCategory.Window) continue;
            var world = SceneGraph.WorldMatrix(project, obj);
            foreach (var v in obj.Mesh.Vertices)
            {
                var p = System.Numerics.Vector3.Transform(v.Position, world);
                var lateral = longIsY ? MathF.Abs(p.X) : MathF.Abs(p.Y);
                if (lateral < width * 0.28f) continue;
                var along = longIsY ? p.Y : p.X;
                var t = (along - minLong) / Math.Max(0.05f, length);
                var bin = Math.Clamp((int)(t * bins), 0, bins - 1);
                hits[bin]++;
                if (p.Z < minZ[bin]) minZ[bin] = p.Z;
            }
        }

        var frontBin = PeakArchBin(minZ, hits, (int)(bins * 0.08f), (int)(bins * 0.42f));
        var rearBin = PeakArchBin(minZ, hits, (int)(bins * 0.58f), (int)(bins * 0.92f));
        if (frontBin >= 0) front = minLong + (frontBin + 0.5f) / bins * length;
        if (rearBin >= 0) rear = minLong + (rearBin + 0.5f) / bins * length;
        if (rear < front) (front, rear) = (rear, front);
        return (front, rear, radius, track);
    }

    private static int PeakArchBin(float[] minZ, int[] hits, int start, int end)
    {
        var best = -1;
        var bestZ = float.NegativeInfinity;
        var floor = float.PositiveInfinity;
        for (var i = start; i <= end && i < minZ.Length; i++)
        {
            if (hits[i] < 4 || float.IsInfinity(minZ[i])) continue;
            if (minZ[i] < floor) floor = minZ[i];
        }
        if (float.IsInfinity(floor)) return -1;
        for (var i = start; i <= end && i < minZ.Length; i++)
        {
            if (hits[i] < 4 || float.IsInfinity(minZ[i])) continue;
            if (minZ[i] < floor + 0.04f) continue;
            if (minZ[i] > bestZ)
            {
                bestZ = minZ[i];
                best = i;
            }
        }
        return best;
    }

    private static void SeatTiresOnGround(BmsProject project)
    {
        var wheels = project.Objects.Where(IsRoadWheelMesh).ToList();
        if (wheels.Count == 0) return;
        var hubs = project.WheelHubs;
        var hubZ = hubs.Count >= 4
            ? hubs.Average(h => h.Z)
            : wheels.Average(w => SceneGraph.WorldBounds(project, w).Center.Z);
        var radius = wheels.Where(w => w.Surface == "Rubber").Select(w =>
        {
            var box = SceneGraph.WorldBounds(project, w);
            return MathF.Max(box.Size.Y, box.Size.Z) * 0.5f;
        }).DefaultIfEmpty(hubZ).Average();
        var tireMin = wheels.Min(w => SceneGraph.WorldBounds(project, w).Min.Z);
        // deltaZ = tireRadius - Z_hub keeps the factory body-to-hub clearance and puts tire bottoms on Z = 0.
        var shift = hubs.Count >= 4 ? radius - hubZ : -tireMin;
        // Body and wheels always move together. If the hubs drifted from the mounted tires, seat the tire bottoms.
        if (hubs.Count >= 4 && MathF.Abs(tireMin + shift) > 0.012f)
            shift = -tireMin;
        if (MathF.Abs(shift) < 0.002f) return;
        foreach (var obj in project.Objects)
        {
            foreach (var v in obj.Mesh.Vertices)
                v.Position = new System.Numerics.Vector3(v.Position.X, v.Position.Y, v.Position.Z + shift);
            obj.Mesh.RecalculateAll();
        }
        foreach (var hub in hubs)
            hub.Z += shift;
    }

    private static void PlaceMountedWheel(
        BmsProject project, List<AssetPart> parts, string name, float x, float y, float hubZ, float scale, float radius,
        ComponentSide side, bool mirror, string reason)
    {
        var group = Guid.NewGuid().ToString("N");
        var assembly = CombineParts(parts);
        assembly.RecalculateBounds();
        var lift = hubZ - assembly.Bounds.Center.Z * scale;
        _ = radius;
        foreach (var part in parts)
        {
            var mesh = BlueprintTemplateBuilder.CloneMesh(part.Mesh);
            foreach (var v in mesh.Vertices)
            {
                var p = v.Position * scale;
                if (mirror) p.X = -p.X;
                v.Position = new System.Numerics.Vector3(p.X + x, p.Y + y, p.Z + lift);
            }
            if (mirror)
            {
                foreach (var face in mesh.Faces)
                    face.Indices.Reverse();
            }
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var obj = new SceneObject
            {
                Name = SceneGraph.UniqueName(project, name + " " + part.Surface),
                Mesh = mesh,
                Category = ComponentCategory.Wheel,
                CategoryManuallySet = true,
                Properties = ComponentPropertyFactory.Create(ComponentCategory.Wheel),
                ClassificationReason = reason,
                Surface = string.IsNullOrWhiteSpace(part.Surface) ? "Rubber" : part.Surface,
                BaseColor = StudioAssets.Hex(part.BaseColor),
                Metallic = part.Metallic,
                Roughness = part.Roughness,
                Clearcoat = part.Clearcoat,
                Opacity = part.Opacity <= 0f ? 1f : part.Opacity,
                FixtureId = "beamng_wheel",
                FixtureGroup = group,
                TwoSided = false
            };
            obj.Properties.Side = side;
            obj.Gloss = 1f - obj.Roughness;
            project.Objects.Add(obj);
        }
    }

    private static void Ground(ImportedModel model)
    {
        var minZ = float.MaxValue;
        foreach (var obj in model.Objects)
        {
            obj.Mesh.RecalculateBounds();
            if (!obj.Mesh.Bounds.IsEmpty)
                minZ = MathF.Min(minZ, obj.Mesh.Bounds.Min.Z);
        }
        if (minZ == float.MaxValue || MathF.Abs(minZ) < 0.002f) return;
        foreach (var obj in model.Objects)
        {
            foreach (var v in obj.Mesh.Vertices)
                v.Position = new System.Numerics.Vector3(v.Position.X, v.Position.Y, v.Position.Z - minZ);
            obj.Mesh.RecalculateAll();
        }
    }
}
