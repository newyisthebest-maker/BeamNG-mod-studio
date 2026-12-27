// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.JBeam;

/// <summary>
/// Builds a BeamNG node-beam vehicle from the project's own meshes, classifications, and specs.
/// No premade vehicle skeleton is loaded.
/// </summary>
public static class JBeamGenerator
{
    public static JBeamVehicle Generate(JBeamBuildRequest request)
    {
        if (request.Meshes.Count == 0 || request.Meshes.All(m => m.Vertices.Count == 0))
            throw new InvalidOperationException("Add or import a mesh before generating JBeam.");

        var vehicle = new JBeamVehicle
        {
            ModId = Sanitize(request.ModId),
            DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? request.ModId : request.DisplayName,
            Chassis = string.IsNullOrWhiteSpace(request.Chassis) ? "Unibody" : request.Chassis,
            CurbWeightKg = request.Realism.CurbWeightKg > 200 ? request.Realism.CurbWeightKg : 1400,
            FrontWeightFraction = Math.Clamp(request.Realism.FrontWeightPercent / 100.0, 0.30, 0.75)
        };
        if (!MaterialPhysics.TryParseMaterial(request.Realism.ChassisMaterial, out var material))
            material = JBeamMaterial.MildSteel;
        if (!MaterialPhysics.TryParseEra(request.Realism.SafetyEra, out var era))
            era = SafetyEra.Modern;
        vehicle.Material = material;
        vehicle.Era = era;
        vehicle.Realism = request.Realism;
        vehicle.Mechanical = request.Mechanical;
        vehicle.Drivetrain = string.IsNullOrWhiteSpace(request.Drivetrain) ? "AWD" : request.Drivetrain;

        var bounds = BoundsOf(request.Meshes);
        var length = Math.Max(1.6, bounds.MaxY - bounds.MinY);
        var width = Math.Max(0.9, bounds.MaxX - bounds.MinX);
        var height = Math.Max(0.6, bounds.MaxZ - bounds.MinZ);
        var wheelbase = request.WheelbaseM > 1.2 ? request.WheelbaseM : length * 0.58;
        var track = request.TrackM > 0.8 ? request.TrackM : width * 0.82;

        BuildChassis(vehicle, request, bounds, length, width, height);
        BuildPanels(vehicle, request);
        BuildWheelsAndSuspension(vehicle, request, bounds, wheelbase, track);
        BuildCollision(vehicle, request);
        BuildAeroAndSpecials(vehicle, request);
        foreach (var mesh in request.Meshes.Where(m => m.Vertices.Count > 0))
            vehicle.Flexbodies.Add(new JBeamFlexbody { Mesh = MeshId(mesh.Name), Group = GroupFor(mesh) });

        ApplyMass(vehicle);
        PreserveCustomEdits(vehicle, request);
        ComputeCog(vehicle);
        JBeamWriter.WriteAll(vehicle, request);
        vehicle.Diagnostics = JBeamValidator.Validate(vehicle);
        return vehicle;
    }

    public static JBeamVehicle RegenerateSection(JBeamBuildRequest request, string section)
    {
        request.RegenerateSection = section;
        return Generate(request);
    }

    private static void BuildChassis(JBeamVehicle vehicle, JBeamBuildRequest request, Box bounds, double length, double width, double height)
    {
        var stations = new (string Section, double T, string Role)[]
        {
            ("FrontCrumple", 0.00, "Crumple"),
            ("FrontCrumple", 0.10, "Crumple"),
            ("EngineBay", 0.22, "Engine"),
            ("Firewall", 0.32, "Safety"),
            ("Floorpan", 0.42, "Safety"),
            ("Pillars", 0.50, "Safety"),
            ("Pillars", 0.62, "Safety"),
            ("Roof", 0.56, "Safety"),
            ("RearCrumple", 0.86, "Crumple"),
            ("RearCrumple", 1.00, "Crumple")
        };

        var half = width * 0.42;
        var railZ = bounds.MinZ + Math.Max(0.12, height * 0.16);
        var beltZ = bounds.MinZ + height * 0.48;
        var roofZ = bounds.MinZ + height * 0.92;
        var floorZ = bounds.MinZ + Math.Max(0.08, height * 0.10);
        var chassis = vehicle.Chassis;

        foreach (var station in stations)
        {
            var y = bounds.MinY + station.T * length;
            var roofHere = station.T is >= 0.32 and <= 0.78;
            Add(vehicle, $"L_{station.Section}_{station.T:0.00}", -half, y, railZ, station.Section, station.Role, "body");
            Add(vehicle, $"R_{station.Section}_{station.T:0.00}", half, y, railZ, station.Section, station.Role, "body");
            Add(vehicle, $"C_{station.Section}_{station.T:0.00}", 0, y, floorZ, station.Section, station.Role, "body");
            if (roofHere || station.Section is "Pillars" or "Roof" or "Firewall")
            {
                Add(vehicle, $"LT_{station.Section}_{station.T:0.00}", -half * 0.72, y, beltZ, station.Section, "Safety", "body");
                Add(vehicle, $"RT_{station.Section}_{station.T:0.00}", half * 0.72, y, beltZ, station.Section, "Safety", "body");
                Add(vehicle, $"LR_{station.Section}_{station.T:0.00}", -half * 0.55, y, roofZ, station.Section, "Roof", "body");
                Add(vehicle, $"RR_{station.Section}_{station.T:0.00}", half * 0.55, y, roofZ, station.Section, "Roof", "body");
            }
        }

        if (chassis.Contains("Ladder", StringComparison.OrdinalIgnoreCase))
        {
            for (var i = 0; i < 5; i++)
            {
                var y = bounds.MinY + length * (0.12 + i * 0.18);
                Add(vehicle, $"railL{i}", -half * 0.55, y, railZ - 0.04, "Frame", "Frame", "body");
                Add(vehicle, $"railR{i}", half * 0.55, y, railZ - 0.04, "Frame", "Frame", "body");
            }
        }
        else if (chassis.Contains("Space", StringComparison.OrdinalIgnoreCase) || vehicle.Era == SafetyEra.RaceRollCage)
        {
            Add(vehicle, "cageFL", -half * 0.5, bounds.MinY + length * 0.36, roofZ, "Roof", "Cage", "body");
            Add(vehicle, "cageFR", half * 0.5, bounds.MinY + length * 0.36, roofZ, "Roof", "Cage", "body");
            Add(vehicle, "cageRL", -half * 0.5, bounds.MinY + length * 0.70, roofZ, "Roof", "Cage", "body");
            Add(vehicle, "cageRR", half * 0.5, bounds.MinY + length * 0.70, roofZ, "Roof", "Cage", "body");
        }

        Add(vehicle, "ref", 0, 0, bounds.MinZ + height * 0.35, "Ref", "Ref", "body");
        Add(vehicle, "back", 0, 0.6, bounds.MinZ + height * 0.35, "Ref", "Ref", "body");
        Add(vehicle, "left", 0.6, 0, bounds.MinZ + height * 0.35, "Ref", "Ref", "body");
        Add(vehicle, "up", 0, 0, bounds.MinZ + height * 0.35 + 0.6, "Ref", "Ref", "body");

        ConnectStationRing(vehicle);
        Brace(vehicle, chassis);
    }

    private static void ConnectStationRing(JBeamVehicle vehicle)
    {
        var body = vehicle.Nodes.Where(n => n.Group == "body" && n.Role != "Ref").ToList();
        foreach (var node in body)
        {
            var neighbors = body
                .Where(o => o.Id != node.Id)
                .Select(o => (Node: o, Dist: Dist(node, o)))
                .Where(x => x.Dist < 1.35)
                .OrderBy(x => x.Dist)
                .Take(6);
            foreach (var neighbor in neighbors)
                Beam(vehicle, node, neighbor.Node, node.Section, node.Role == "Crumple" || neighbor.Node.Role == "Crumple" ? "Crumple" : "Structure");
        }
    }

    private static void Brace(JBeamVehicle vehicle, string chassis)
    {
        var left = vehicle.Nodes.Where(n => n.Id.StartsWith("L_", StringComparison.Ordinal)).OrderBy(n => n.Y).ToList();
        var right = vehicle.Nodes.Where(n => n.Id.StartsWith("R_", StringComparison.Ordinal)).OrderBy(n => n.Y).ToList();
        var count = Math.Min(left.Count, right.Count);
        for (var i = 0; i < count - 1; i++)
        {
            Beam(vehicle, left[i], right[i + 1], left[i].Section, "Brace");
            Beam(vehicle, right[i], left[i + 1], right[i].Section, "Brace");
        }
        if (chassis.Contains("Ladder", StringComparison.OrdinalIgnoreCase))
        {
            for (var i = 0; i < 4; i++)
            {
                var a = vehicle.FindNode($"railL{i}");
                var b = vehicle.FindNode($"railR{i}");
                var c = vehicle.FindNode($"railL{i + 1}");
                var d = vehicle.FindNode($"railR{i + 1}");
                if (a != null && b != null) Beam(vehicle, a, b, "Frame", "Frame");
                if (a != null && c != null) Beam(vehicle, a, c, "Frame", "Frame");
                if (b != null && d != null) Beam(vehicle, b, d, "Frame", "Frame");
            }
        }
        var cage = new[] { "cageFL", "cageFR", "cageRR", "cageRL" };
        for (var i = 0; i < cage.Length; i++)
        {
            var a = vehicle.FindNode(cage[i]);
            var b = vehicle.FindNode(cage[(i + 1) % cage.Length]);
            if (a != null && b != null) Beam(vehicle, a, b, "Roof", "Cage");
        }
    }

    private static void BuildPanels(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        foreach (var mesh in request.Meshes)
        {
            if (!IsPanel(mesh.Category) || mesh.Vertices.Count == 0) continue;
            var group = GroupFor(mesh);
            var section = mesh.Category;
            var corners = Corners(mesh);
            var ids = new List<string>();
            for (var i = 0; i < corners.Count; i++)
            {
                var id = $"{group}_{i}";
                Add(vehicle, id, corners[i].X, corners[i].Y, corners[i].Z, section, "Panel", group);
                ids.Add(id);
            }
            for (var i = 0; i < ids.Count; i++)
            {
                var a = vehicle.FindNode(ids[i])!;
                var b = vehicle.FindNode(ids[(i + 1) % ids.Count])!;
                Beam(vehicle, a, b, section, "Panel");
            }
            if (ids.Count >= 4)
            {
                Beam(vehicle, vehicle.FindNode(ids[0])!, vehicle.FindNode(ids[2])!, section, "Panel");
                Beam(vehicle, vehicle.FindNode(ids[1])!, vehicle.FindNode(ids[3])!, section, "Panel");
            }

            var anchors = vehicle.Nodes.Where(n => n.Group == "body").OrderBy(n => ids.Min(id => Dist(vehicle.FindNode(id)!, n))).Take(2).ToList();
            var breakGroup = group + "_latch";
            var hinge = IsHinged(mesh.Category);
            for (var i = 0; i < ids.Count && anchors.Count > 0; i++)
            {
                var panel = vehicle.FindNode(ids[i])!;
                var anchor = anchors[Math.Min(i, anchors.Count - 1)];
                var beam = Beam(vehicle, panel, anchor, section, hinge && i < 2 ? "Hinge" : "Latch");
                if (!hinge || i >= 2)
                    beam.BreakGroup = breakGroup;
            }
        }
    }

    private static void BuildWheelsAndSuspension(JBeamVehicle vehicle, JBeamBuildRequest request, Box bounds, double wheelbase, double track)
    {
        var wheels = request.Meshes.Where(m => m.Category is "Wheel" or "Tire" or "Rim").ToList();
        var corners = new List<WheelCorner>();
        if (wheels.Count >= 4)
        {
            var placed = wheels.Select(wheel =>
            {
                var cx = (wheel.MinX + wheel.MaxX) * 0.5;
                var cy = (wheel.MinY + wheel.MaxY) * 0.5;
                var radius = Math.Max(0.16, (wheel.MaxZ - wheel.MinZ) * 0.5);
                var tireW = Math.Max(0.12, Math.Max(wheel.MaxX - wheel.MinX, 0.12));
                return (cx, cy, radius, tireW);
            }).OrderBy(w => w.cy).ToList();
            var front = placed.Take(2).OrderByDescending(w => w.cx).ToList();
            var rear = placed.Skip(Math.Max(0, placed.Count - 2)).OrderByDescending(w => w.cx).ToList();
            corners.Add(MakeCorner("FL", front[0], front: true, left: true));
            corners.Add(MakeCorner("FR", front[^1], front: true, left: false));
            corners.Add(MakeCorner("RL", rear[0], front: false, left: true));
            corners.Add(MakeCorner("RR", rear[^1], front: false, left: false));
        }
        else
        {
            corners.Add(new WheelCorner { Name = "FL", X = track * 0.5, Y = -wheelbase * 0.5, Radius = 0.32, Width = 0.22, Front = true, Left = true });
            corners.Add(new WheelCorner { Name = "FR", X = -track * 0.5, Y = -wheelbase * 0.5, Radius = 0.32, Width = 0.22, Front = true, Left = false });
            corners.Add(new WheelCorner { Name = "RL", X = track * 0.5, Y = wheelbase * 0.5, Radius = 0.32, Width = 0.22, Front = false, Left = true });
            corners.Add(new WheelCorner { Name = "RR", X = -track * 0.5, Y = wheelbase * 0.5, Radius = 0.32, Width = 0.22, Front = false, Left = false });
        }

        var drive = (request.Drivetrain ?? "AWD").ToUpperInvariant();
        foreach (var corner in corners)
        {
            corner.Z = Math.Max(corner.Radius, bounds.MinZ + corner.Radius);
            corner.Propulsed = drive.Contains("AWD") || (drive.Contains("FWD") && corner.Front) || (drive.Contains("RWD") && !corner.Front);
            vehicle.Wheels.Add(corner);
        }

        var spring = request.Mechanical.SpringRate > 1000 ? request.Mechanical.SpringRate : 45000;
        var damp = request.Mechanical.Damping > 100 ? request.Mechanical.Damping : 3500;
        var ride = request.Mechanical.RideHeight > 0.04 ? request.Mechanical.RideHeight : 0.14;
        var kind = request.Mechanical.SuspensionKind ?? "MacPherson";
        foreach (var corner in corners)
        {
            var inward = corner.Left ? -1.0 : 1.0;
            Add(vehicle, corner.Name + "_hub", corner.X, corner.Y, corner.Z, "Suspension", "Hub", "wheel");
            Add(vehicle, corner.Name + "_axle", corner.X + inward * Math.Max(0.08, corner.Width * 0.45), corner.Y, corner.Z, "Suspension", "Axle", "wheel");
            Add(vehicle, corner.Name + "_arm", corner.X + inward * 0.04, corner.Y + 0.08, corner.Z, "Suspension", "Arm", "wheel");
            var topZ = corner.Z + ride + request.Mechanical.Travel * 0.5;
            Add(vehicle, corner.Name + "_top", corner.X + inward * 0.18, corner.Y, topZ, "Suspension", "Strut", "wheel");
            if (kind.Contains("Wishbone", StringComparison.OrdinalIgnoreCase) || kind.Contains("Double", StringComparison.OrdinalIgnoreCase))
            {
                Add(vehicle, corner.Name + "_uca", corner.X + inward * 0.22, corner.Y, corner.Z + 0.16, "Suspension", "Arm", "wheel");
                Add(vehicle, corner.Name + "_lca", corner.X + inward * 0.24, corner.Y, corner.Z - 0.08, "Suspension", "Arm", "wheel");
            }
            else if (kind.Contains("Solid", StringComparison.OrdinalIgnoreCase) || kind.Contains("Axle", StringComparison.OrdinalIgnoreCase))
            {
                Add(vehicle, corner.Name + "_beam", corner.X * 0.2, corner.Y, corner.Z, "Suspension", "Axle", "wheel");
            }

            var hub = vehicle.FindNode(corner.Name + "_hub")!;
            var axle = vehicle.FindNode(corner.Name + "_axle")!;
            var top = vehicle.FindNode(corner.Name + "_top")!;
            var arm = vehicle.FindNode(corner.Name + "_arm")!;
            Beam(vehicle, hub, axle, "Suspension", "Suspension");
            Beam(vehicle, hub, arm, "Suspension", "Suspension");
            var strut = Beam(vehicle, hub, top, "Suspension", "Suspension");
            strut.BeamSpring = spring;
            strut.BeamDamp = damp;
            var uca = vehicle.FindNode(corner.Name + "_uca");
            var lca = vehicle.FindNode(corner.Name + "_lca");
            if (uca != null) Beam(vehicle, hub, uca, "Suspension", "Suspension");
            if (lca != null) Beam(vehicle, hub, lca, "Suspension", "Suspension");
            var solid = vehicle.FindNode(corner.Name + "_beam");
            if (solid != null) Beam(vehicle, hub, solid, "Suspension", "Suspension");
            var nearest = vehicle.Nodes.Where(n => n.Group == "body" && n.Role != "Ref").OrderBy(n => Dist(n, top)).First();
            Beam(vehicle, top, nearest, "Suspension", "Suspension");
            if (uca != null) Beam(vehicle, uca, nearest, "Suspension", "Suspension");
            if (lca != null) Beam(vehicle, lca, nearest, "Suspension", "Suspension");
        }

        var fl = vehicle.FindNode("FL_hub");
        var fr = vehicle.FindNode("FR_hub");
        if (fl != null && fr != null)
        {
            Add(vehicle, "steer", 0, fl.Y + 0.15, fl.Z, "Suspension", "Steer", "wheel");
            Beam(vehicle, fl, vehicle.FindNode("steer")!, "Suspension", "Steer");
            Beam(vehicle, fr, vehicle.FindNode("steer")!, "Suspension", "Steer");
        }
    }

    private static WheelCorner MakeCorner(string name, (double cx, double cy, double radius, double tireW) wheel, bool front, bool left) =>
        new()
        {
            Name = name,
            X = wheel.cx,
            Y = wheel.cy,
            Radius = wheel.radius,
            Width = wheel.tireW,
            Front = front,
            Left = left
        };

    private static void BuildCollision(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        var body = request.Meshes.FirstOrDefault(m => m.Category == "BodyShell") ?? request.Meshes.OrderByDescending(m => m.Vertices.Count).First();
        var nodes = vehicle.Nodes.Where(n => n.Collision && n.Group == "body").ToList();
        if (nodes.Count < 3) return;
        var step = Math.Max(1, body.Triangles.Count / 180);
        for (var i = 0; i < body.Triangles.Count; i += step)
        {
            var tri = body.Triangles[i];
            if ((uint)tri.A >= (uint)body.Vertices.Count || (uint)tri.B >= (uint)body.Vertices.Count || (uint)tri.C >= (uint)body.Vertices.Count)
                continue;
            var a = Nearest(nodes, body.Vertices[tri.A]);
            var b = Nearest(nodes, body.Vertices[tri.B]);
            var c = Nearest(nodes, body.Vertices[tri.C]);
            if (a.Id == b.Id || b.Id == c.Id || a.Id == c.Id) continue;
            vehicle.Triangles.Add(new JBeamTriangle { A = a.Id, B = b.Id, C = c.Id, Role = "Collision" });
        }

        foreach (var mesh in request.Meshes.Where(m => m.Category == "Window" && request.Realism.ShatterGlass))
        {
            var pane = vehicle.Nodes.Where(n => n.Group == GroupFor(mesh)).ToList();
            if (pane.Count >= 3)
                vehicle.Triangles.Add(new JBeamTriangle { A = pane[0].Id, B = pane[1].Id, C = pane[2].Id, Role = "Glass" });
        }
    }

    private static void BuildAeroAndSpecials(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        foreach (var mesh in request.Meshes.Where(m => m.Category is "Wing" or "ControlSurface" or "Propeller" or "Rotor" or "JetThruster" or "LandingGear" or "TrailerHitch" or "HeavyArm" or "Cockpit"))
        {
            var group = GroupFor(mesh);
            var corners = Corners(mesh);
            for (var i = 0; i < corners.Count; i++)
                Add(vehicle, $"{group}_a{i}", corners[i].X, corners[i].Y, corners[i].Z, mesh.Category, mesh.Category is "Wing" or "ControlSurface" ? "Aero" : "Special", group);
            var nodes = vehicle.Nodes.Where(n => n.Group == group).ToList();
            for (var i = 0; i < nodes.Count; i++)
                Beam(vehicle, nodes[i], nodes[(i + 1) % nodes.Count], mesh.Category, "Aero");
            var anchor = vehicle.Nodes.Where(n => n.Group == "body").OrderBy(n => Dist(n, nodes[0])).FirstOrDefault();
            if (anchor != null)
                Beam(vehicle, nodes[0], anchor, mesh.Category, mesh.Category is "TrailerHitch" or "HeavyArm" ? "Coupler" : "Structure");
            if (nodes.Count >= 3 && mesh.Category is "Wing" or "ControlSurface")
            {
                vehicle.Triangles.Add(new JBeamTriangle
                {
                    A = nodes[0].Id,
                    B = nodes[1].Id,
                    C = nodes[2].Id,
                    Role = "Aero",
                    LiftCoef = mesh.Category == "Wing" ? 0.8 : 0.35,
                    DragCoef = 0.04,
                    StallAngle = 16
                });
            }
        }
    }

    private static void ApplyMass(JBeamVehicle vehicle)
    {
        foreach (var node in vehicle.Nodes)
        {
            var weight = node.Role switch
            {
                "Engine" => 18.0,
                "Frame" => 14.0,
                "Hub" or "Axle" => 12.0,
                "Safety" => 9.0,
                "Roof" or "Cage" => 4.0,
                "Panel" => 3.2,
                "Crumple" => 6.5,
                "Ref" => 2.0,
                _ => 7.0
            };
            if (node.Section == "EngineBay") weight *= 1.35;
            if (node.Role == "Roof") weight *= 0.7;
            node.NodeWeight = weight;
        }

        var total = vehicle.Nodes.Sum(n => n.NodeWeight);
        var scale = vehicle.CurbWeightKg / Math.Max(1, total);
        foreach (var node in vehicle.Nodes)
            node.NodeWeight *= scale;

        var front = vehicle.Nodes.Where(n => n.Y < 0).Sum(n => n.NodeWeight);
        var rear = vehicle.Nodes.Where(n => n.Y >= 0).Sum(n => n.NodeWeight);
        var wantFront = vehicle.CurbWeightKg * vehicle.FrontWeightFraction;
        var wantRear = vehicle.CurbWeightKg - wantFront;
        if (front > 1 && rear > 1)
        {
            var fs = wantFront / front;
            var rs = wantRear / rear;
            foreach (var node in vehicle.Nodes)
                node.NodeWeight *= node.Y < 0 ? fs : rs;
        }

        foreach (var beam in vehicle.Beams)
        {
            var a = vehicle.FindNode(beam.IdA);
            var b = vehicle.FindNode(beam.IdB);
            if (a == null || b == null) continue;
            var length = Math.Max(0.02, Dist(a, b));
            var panelMaterial = beam.Role is "Panel" or "Latch" or "Hinge" ? PanelMaterial(vehicle, beam.Section) : vehicle.Material;
            var baseline = MaterialPhysics.Compute(panelMaterial, vehicle.Era, length, Math.Max(0.0004, (a.NodeWeight + b.NodeWeight) / 16000.0));
            if (beam.Role != "Suspension")
            {
                beam.BeamSpring = baseline.BeamSpring;
                beam.BeamDamp = baseline.BeamDamp;
                beam.BeamDeform = baseline.BeamDeform;
                beam.BeamStrength = baseline.BeamStrength;
            }
            if (beam.Role == "Crumple" && vehicle.Era == SafetyEra.Modern)
            {
                beam.BeamDeform *= 0.72;
                beam.BeamStrength *= 0.80;
            }
            if (beam.Section is "Firewall" or "Pillars" or "Roof" && vehicle.Era == SafetyEra.Modern)
            {
                beam.BeamSpring *= 1.35;
                beam.BeamStrength *= 1.45;
            }
            if (beam.BreakGroup.Length > 0)
            {
                var detach = (vehicle.Realism.DetachProfile ?? "Street") switch
                {
                    "Fragile" => 0.45,
                    "Reinforced" => 1.55,
                    _ => 1.0
                };
                if (vehicle.Era == SafetyEra.Classic) detach *= 0.7;
                beam.BeamStrength *= detach;
            }
            if (panelMaterial == JBeamMaterial.CarbonFiber)
            {
                beam.BeamSpring *= 1.35;
                beam.BeamDeform = Math.Max(beam.BeamDeform, beam.BeamStrength * 0.82);
            }
            CapStability(beam, a, b);
        }
    }

    private static void CapStability(JBeamBeam beam, JBeamNode a, JBeamNode b)
    {
        var mass = Math.Max(0.5, Math.Min(a.NodeWeight, b.NodeWeight));
        var ratio = beam.BeamSpring / mass;
        const double limit = 2.2e7;
        if (ratio > limit)
        {
            var scale = limit / ratio;
            beam.BeamSpring *= scale;
            beam.BeamDamp *= Math.Sqrt(scale);
        }
    }

    private static void PreserveCustomEdits(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        if (request.Previous == null) return;
        foreach (var custom in request.Previous.Nodes.Where(n => n.CustomEdited))
        {
            var live = vehicle.FindNode(custom.Id);
            if (live == null) vehicle.Nodes.Add(custom);
            else
            {
                live.X = custom.X;
                live.Y = custom.Y;
                live.Z = custom.Z;
                live.NodeWeight = custom.NodeWeight;
                live.CustomEdited = true;
            }
        }
        foreach (var custom in request.Previous.Beams.Where(b => b.CustomEdited))
        {
            var live = vehicle.Beams.FirstOrDefault(b => b.IdA == custom.IdA && b.IdB == custom.IdB);
            if (live == null) vehicle.Beams.Add(custom);
            else
            {
                live.BeamSpring = custom.BeamSpring;
                live.BeamDamp = custom.BeamDamp;
                live.BeamDeform = custom.BeamDeform;
                live.BeamStrength = custom.BeamStrength;
                live.CustomEdited = true;
            }
        }
    }

    private static void ComputeCog(JBeamVehicle vehicle)
    {
        var mass = vehicle.Nodes.Sum(n => n.NodeWeight);
        if (mass <= 0) return;
        vehicle.CogX = vehicle.Nodes.Sum(n => n.X * n.NodeWeight) / mass;
        vehicle.CogY = vehicle.Nodes.Sum(n => n.Y * n.NodeWeight) / mass;
        vehicle.CogZ = vehicle.Nodes.Sum(n => n.Z * n.NodeWeight) / mass;
    }

    private static void Add(JBeamVehicle vehicle, string id, double x, double y, double z, string section, string role, string group)
    {
        if (vehicle.FindNode(id) != null) return;
        vehicle.Nodes.Add(new JBeamNode
        {
            Id = id,
            X = x,
            Y = y,
            Z = z,
            Section = section,
            Role = role,
            Group = group,
            Collision = role is not "Ref"
        });
    }

    private static JBeamBeam Beam(JBeamVehicle vehicle, JBeamNode a, JBeamNode b, string section, string role)
    {
        var existing = vehicle.Beams.FirstOrDefault(beam =>
            (beam.IdA == a.Id && beam.IdB == b.Id) || (beam.IdA == b.Id && beam.IdB == a.Id));
        if (existing != null) return existing;
        var created = new JBeamBeam { IdA = a.Id, IdB = b.Id, Section = section, Role = role };
        vehicle.Beams.Add(created);
        return created;
    }

    private static bool IsPanel(string category) =>
        category is "Door" or "Hood" or "Trunk" or "Bumper" or "Fender" or "Headlight" or "Taillight" or "TurnSignal" or "BrakeLight" or "Window";

    private static bool IsHinged(string category) => category is "Door" or "Hood" or "Trunk";

    private static string GroupFor(MeshSample mesh)
    {
        if (mesh.Category is "BodyShell" or "Frame" or "Unclassified" or "Seat" or "Dashboard" or "SteeringWheel" or "Mirror")
            return "body";
        return MeshId(mesh.Name);
    }

    public static string MeshId(string name)
    {
        var cleaned = new string((name ?? "mesh").Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
        if (cleaned.Length == 0 || char.IsDigit(cleaned[0])) cleaned = "m_" + cleaned;
        return cleaned;
    }

    public static string Sanitize(string id)
    {
        var cleaned = new string((id ?? "bms_vehicle").ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
        return cleaned.Length == 0 ? "bms_vehicle" : cleaned;
    }

    private static JBeamMaterial PanelMaterial(JBeamVehicle vehicle, string section)
    {
        if (vehicle.Realism.PanelMaterials.TryGetValue(section, out var named) && MaterialPhysics.TryParseMaterial(named, out var parsed))
            return parsed;
        return section switch
        {
            "Window" => JBeamMaterial.TemperedGlass,
            "Headlight" or "Taillight" or "TurnSignal" or "BrakeLight" or "Bumper" => JBeamMaterial.FiberglassPlastic,
            _ => vehicle.Material
        };
    }

    private static List<(double X, double Y, double Z)> Corners(MeshSample mesh)
    {
        return new List<(double X, double Y, double Z)>
        {
            (mesh.MinX, mesh.MinY, mesh.MinZ),
            (mesh.MaxX, mesh.MinY, mesh.MinZ),
            (mesh.MaxX, mesh.MaxY, mesh.MaxZ),
            (mesh.MinX, mesh.MaxY, mesh.MaxZ),
            ((mesh.MinX + mesh.MaxX) * 0.5, (mesh.MinY + mesh.MaxY) * 0.5, (mesh.MinZ + mesh.MaxZ) * 0.5)
        };
    }

    private static JBeamNode Nearest(List<JBeamNode> nodes, (float X, float Y, float Z) p)
    {
        JBeamNode best = nodes[0];
        var bestD = double.MaxValue;
        foreach (var node in nodes)
        {
            var dx = node.X - p.X;
            var dy = node.Y - p.Y;
            var dz = node.Z - p.Z;
            var d = dx * dx + dy * dy + dz * dz;
            if (d < bestD)
            {
                bestD = d;
                best = node;
            }
        }
        return best;
    }

    private static double Dist(JBeamNode a, JBeamNode b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        var dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static Box BoundsOf(List<MeshSample> meshes)
    {
        var box = new Box
        {
            MinX = meshes.Min(m => m.MinX),
            MinY = meshes.Min(m => m.MinY),
            MinZ = meshes.Min(m => m.MinZ),
            MaxX = meshes.Max(m => m.MaxX),
            MaxY = meshes.Max(m => m.MaxY),
            MaxZ = meshes.Max(m => m.MaxZ)
        };
        return box;
    }

    private struct Box
    {
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
    }
}
