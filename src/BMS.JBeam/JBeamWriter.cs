// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Text;

namespace BMS.JBeam;

/// <summary>Writes BeamNG SJSON parts from a generated vehicle document.</summary>
public static class JBeamWriter
{
    public static void WriteAll(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        vehicle.MainJBeam = WriteMain(vehicle);
        vehicle.BodyJBeam = WriteBody(vehicle, request);
        vehicle.EngineJBeam = WriteEngine(vehicle, request);
        vehicle.SuspensionJBeam = WriteSuspension(vehicle, request);
        vehicle.PanelsJBeam = WritePanels(vehicle, request);
    }

    public static string WritePc(JBeamVehicle vehicle)
    {
        var id = vehicle.ModId;
        return "{\n" +
               "  \"format\": 2,\n" +
               "  \"model\": \"" + id + "\",\n" +
               "  \"parts\": {\n" +
               "    \"" + id + "_body\": \"" + id + "_body\",\n" +
               "    \"" + id + "_engine\": \"" + id + "_engine\",\n" +
               "    \"" + id + "_suspension\": \"" + id + "_suspension\",\n" +
               "    \"" + id + "_panels\": \"" + id + "_panels\"\n" +
               "  }\n" +
               "}\n";
    }

    public static string WriteInfo(JBeamVehicle vehicle) =>
        "{\n" +
        "  \"Name\": \"" + Escape(vehicle.DisplayName) + "\",\n" +
        "  \"Author\": \"BeamNG Mod Studio\",\n" +
        "  \"Type\": \"Car\",\n" +
        "  \"default_pc\": \"" + vehicle.ModId + "\"\n" +
        "}\n";

    public static string WriteMaterials(JBeamVehicle vehicle, IEnumerable<(string Name, string Color)> materials)
    {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        var list = materials.DistinctBy(m => m.Name).ToList();
        if (list.Count == 0)
            list.Add((vehicle.ModId + "_body", "#C5CDD6"));
        for (var i = 0; i < list.Count; i++)
        {
            var (name, color) = list[i];
            var rgb = ParseColor(color);
            sb.AppendLine("  \"" + name + "\": {");
            sb.AppendLine("    \"name\": \"" + name + "\",");
            sb.AppendLine("    \"mapTo\": \"" + name + "\",");
            sb.AppendLine("    \"class\": \"Material\",");
            sb.AppendLine("    \"Stages\": [");
            sb.AppendLine("      { \"baseColorFactor\": [" + F(rgb.r) + ", " + F(rgb.g) + ", " + F(rgb.b) + ", 1], \"roughnessFactor\": 0.45, \"metallicFactor\": 0.08 },");
            sb.AppendLine("      {}, {}, {}");
            sb.AppendLine("    ],");
            sb.AppendLine("    \"dynamicCubemap\": true,");
            sb.AppendLine("    \"materialTag0\": \"beamng\",");
            sb.AppendLine("    \"materialTag1\": \"vehicle\",");
            sb.AppendLine("    \"version\": 1.5");
            sb.Append("  }");
            sb.AppendLine(i + 1 < list.Count ? "," : "");
        }
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string WriteMain(JBeamVehicle vehicle)
    {
        var id = vehicle.ModId;
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("\"" + id + "\": {");
        sb.AppendLine("  \"information\": { \"authors\": \"BeamNG Mod Studio\", \"name\": \"" + Escape(vehicle.DisplayName) + "\", \"value\": 12000 },");
        sb.AppendLine("  \"slotType\": \"main\",");
        sb.AppendLine("  \"slots\": [");
        sb.AppendLine("    [\"type\", \"default\", \"description\"],");
        sb.AppendLine("    [\"" + id + "_body\", \"" + id + "_body\", \"Body\"],");
        sb.AppendLine("    [\"" + id + "_engine\", \"" + id + "_engine\", \"Engine\"],");
        sb.AppendLine("    [\"" + id + "_suspension\", \"" + id + "_suspension\", \"Suspension\"],");
        sb.AppendLine("    [\"" + id + "_panels\", \"" + id + "_panels\", \"Panels\"]");
        sb.AppendLine("  ],");
        sb.AppendLine("  \"refNodes\": [");
        sb.AppendLine("    [\"ref:\", \"back:\", \"left:\", \"up:\"],");
        sb.AppendLine("    [\"ref\", \"back\", \"left\", \"up\"]");
        sb.AppendLine("  ]");
        sb.AppendLine("}");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string WriteBody(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        var id = vehicle.ModId + "_body";
        var nodes = vehicle.Nodes.Where(n => n.Group == "body" || n.Role == "Ref" || n.Role is "Aero" or "Special").ToList();
        var beams = vehicle.Beams.Where(b => NodeGroup(vehicle, b.IdA) is "body" or "" && NodeGroup(vehicle, b.IdB) is "body" or "" || IsAeroBeam(vehicle, b)).ToList();
        var tris = vehicle.Triangles.Where(t => t.Role is "Collision" or "Aero").ToList();
        var flex = vehicle.Flexbodies.Where(f => f.Group == "body").ToList();
        var sb = BeginPart(id, vehicle.ModId + "_body", vehicle.DisplayName + " Body");
        WriteFlexbodies(sb, flex);
        WriteNodes(sb, nodes);
        WriteBeams(sb, beams);
        WriteTriangles(sb, tris);
        WriteGlowAndProps(sb, request);
        WriteCameras(sb, vehicle);
        WriteSpecials(sb, request, vehicle);
        EndPart(sb);
        return sb.ToString();
    }

    private static string WritePanels(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        var id = vehicle.ModId + "_panels";
        var nodes = vehicle.Nodes.Where(n => n.Role == "Panel" || (n.Group != "body" && n.Group != "wheel" && n.Role is not "Aero" and not "Special" and not "Ref")).ToList();
        var panelIds = nodes.Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var beams = vehicle.Beams.Where(b => panelIds.Contains(b.IdA) || panelIds.Contains(b.IdB)).ToList();
        var tris = vehicle.Triangles.Where(t => t.Role == "Glass").ToList();
        var flex = vehicle.Flexbodies.Where(f => f.Group != "body").ToList();
        var sb = BeginPart(id, vehicle.ModId + "_panels", vehicle.DisplayName + " Panels");
        WriteFlexbodies(sb, flex);
        WriteNodes(sb, nodes);
        WriteBeams(sb, beams);
        if (tris.Count > 0) WriteTriangles(sb, tris);
        EndPart(sb);
        _ = request;
        return sb.ToString();
    }

    private static string WriteSuspension(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        var id = vehicle.ModId + "_suspension";
        var nodes = vehicle.Nodes.Where(n => n.Group == "wheel" || n.Section == "Suspension").ToList();
        var ids = nodes.Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var beams = vehicle.Beams.Where(b => ids.Contains(b.IdA) || ids.Contains(b.IdB)).ToList();
        var sb = BeginPart(id, vehicle.ModId + "_suspension", vehicle.DisplayName + " Suspension");
        WriteNodes(sb, nodes);
        WriteBeams(sb, beams);
        sb.AppendLine("  \"pressureWheels\": [");
        sb.AppendLine("    [\"name\",\"hubGroup\",\"group\",\"node1:\",\"node2:\",\"nodeS\",\"nodeArm:\",\"wheelDir\"],");
        sb.AppendLine("    {\"hubRadius\":0.16, \"wheelOffset\":0.0, \"hubWidth\":0.16, \"numRays\":16},");
        sb.AppendLine("    {\"brakeTorque\":2800, \"parkingTorque\":1600, \"brakeSpringSplit\":0.6},");
        foreach (var wheel in vehicle.Wheels)
        {
            var dir = wheel.Left ? 1 : -1;
            var prop = wheel.Propulsed ? 1 : 0;
            sb.AppendLine("    {\"radius\":" + F(wheel.Radius) + ", \"tireWidth\":" + F(wheel.Width) + ", \"propulsed\":" + prop + "},");
            sb.AppendLine("    [\"" + wheel.Name + "\", \"" + wheel.Name + "_hub\", \"" + wheel.Name + "_tire\", \"" + wheel.Name + "_hub\", \"" + wheel.Name + "_axle\", 9999, \"" + wheel.Name + "_arm\", " + dir + "],");
        }
        sb.AppendLine("  ],");
        if (vehicle.FindNode("steer") != null)
        {
            sb.AppendLine("  \"hydros\": [");
            sb.AppendLine("    [\"id1:\", \"id2:\"],");
            sb.AppendLine("    {\"factor\":1.15, \"steeringWheelLock\":480, \"inRate\":3.2, \"outRate\":2.4},");
            sb.AppendLine("    [\"FL_hub\", \"steer\"],");
            sb.AppendLine("    [\"FR_hub\", \"steer\"]");
            sb.AppendLine("  ],");
        }
        _ = request;
        EndPart(sb);
        return sb.ToString();
    }

    private static string WriteEngine(JBeamVehicle vehicle, JBeamBuildRequest request)
    {
        var id = vehicle.ModId + "_engine";
        var setup = request.Mechanical ?? vehicle.Mechanical;
        var curve = MechanicalCurves.Build(setup);
        var sb = BeginPart(id, vehicle.ModId + "_engine", vehicle.DisplayName + " Powertrain");
        var layout = setup.EngineLayout ?? request.EngineLayout ?? "Inline";
        var electric = layout.Contains("Electric", StringComparison.OrdinalIgnoreCase);
        var trans = setup.TransmissionKind ?? request.Transmission ?? "Manual";
        sb.AppendLine("  \"powertrain\": [");
        sb.AppendLine("    [\"type\", \"name\", \"inputName\", \"inputIndex\"],");
        if (electric)
        {
            sb.AppendLine("    [\"electricMotor\", \"mainEngine\", \"dummy\", 0],");
            sb.AppendLine("    [\"shaft\", \"drive\", \"mainEngine\", 1],");
        }
        else if (trans.Contains("Auto", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine("    [\"combustionEngine\", \"mainEngine\", \"dummy\", 0],");
            sb.AppendLine("    [\"torqueConverter\", \"converter\", \"mainEngine\", 1],");
            sb.AppendLine("    [\"automaticGearbox\", \"gearbox\", \"converter\", 1],");
        }
        else if (trans.Contains("Dual", StringComparison.OrdinalIgnoreCase) || trans.Contains("DCT", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine("    [\"combustionEngine\", \"mainEngine\", \"dummy\", 0],");
            sb.AppendLine("    [\"frictionClutch\", \"clutch\", \"mainEngine\", 1],");
            sb.AppendLine("    [\"dctGearbox\", \"gearbox\", \"clutch\", 1],");
        }
        else if (trans.Contains("CVT", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine("    [\"combustionEngine\", \"mainEngine\", \"dummy\", 0],");
            sb.AppendLine("    [\"frictionClutch\", \"clutch\", \"mainEngine\", 1],");
            sb.AppendLine("    [\"cvtGearbox\", \"gearbox\", \"clutch\", 1],");
        }
        else
        {
            sb.AppendLine("    [\"combustionEngine\", \"mainEngine\", \"dummy\", 0],");
            sb.AppendLine("    [\"frictionClutch\", \"clutch\", \"mainEngine\", 1],");
            sb.AppendLine("    [\"manualGearbox\", \"gearbox\", \"clutch\", 1],");
        }

        var drive = (request.Drivetrain ?? vehicle.Drivetrain ?? "AWD").ToUpperInvariant();
        var output = electric ? "drive" : "gearbox";
        if (drive.Contains("AWD"))
        {
            sb.AppendLine("    [\"shaft\", \"transfer\", \"" + output + "\", 1],");
            sb.AppendLine("    [\"differential\", \"frontDiff\", \"transfer\", 1],");
            sb.AppendLine("    [\"differential\", \"rearDiff\", \"transfer\", 1],");
            sb.AppendLine("    [\"shaft\", \"FL\", \"frontDiff\", 1],");
            sb.AppendLine("    [\"shaft\", \"FR\", \"frontDiff\", 2],");
            sb.AppendLine("    [\"shaft\", \"RL\", \"rearDiff\", 1],");
            sb.AppendLine("    [\"shaft\", \"RR\", \"rearDiff\", 2]");
        }
        else if (drive.Contains("FWD"))
        {
            sb.AppendLine("    [\"differential\", \"frontDiff\", \"" + output + "\", 1],");
            sb.AppendLine("    [\"shaft\", \"FL\", \"frontDiff\", 1],");
            sb.AppendLine("    [\"shaft\", \"FR\", \"frontDiff\", 2]");
        }
        else
        {
            sb.AppendLine("    [\"differential\", \"rearDiff\", \"" + output + "\", 1],");
            sb.AppendLine("    [\"shaft\", \"RL\", \"rearDiff\", 1],");
            sb.AppendLine("    [\"shaft\", \"RR\", \"rearDiff\", 2]");
        }
        sb.AppendLine("  ],");

        if (electric)
        {
            sb.AppendLine("  \"mainEngine\": {");
            sb.AppendLine("    \"torque\": [");
            sb.AppendLine("      [\"rpm\", \"torque\"],");
            foreach (var p in curve)
                sb.AppendLine("      [" + F(p.Rpm) + ", " + F(p.TorqueNm) + "],");
            sb.AppendLine("    ],");
            sb.AppendLine("    \"maxRPM\": " + F(setup.RedlineRpm) + ",");
            sb.AppendLine("    \"inertia\": 0.12,");
            sb.AppendLine("    \"friction\": 4");
            sb.AppendLine("  },");
        }
        else
        {
            sb.AppendLine("  \"mainEngine\": {");
            sb.AppendLine("    \"torque\": [");
            sb.AppendLine("      [\"rpm\", \"torque\"],");
            sb.AppendLine("      [0, 0],");
            foreach (var p in curve)
                sb.AppendLine("      [" + F(p.Rpm) + ", " + F(p.TorqueNm) + "],");
            sb.AppendLine("    ],");
            sb.AppendLine("    \"idleRPM\": 850,");
            sb.AppendLine("    \"maxRPM\": " + F(setup.RedlineRpm) + ",");
            sb.AppendLine("    \"inertia\": 0.16,");
            sb.AppendLine("    \"friction\": 12,");
            sb.AppendLine("    \"dynamicFriction\": 0.018,");
            sb.AppendLine("    \"engineBrakeTorque\": 70");
            sb.AppendLine("  },");
            if (trans.Contains("Auto", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine("  \"converter\": { \"converterDiameter\": 0.26, \"converterStiffness\": 18 },");
            }
            else
            {
                sb.AppendLine("  \"clutch\": { \"clutchRatio\": 3.4, \"lockTorque\": 280, \"clutchFreePlay\": 0.08 },");
            }
            sb.AppendLine("  \"gearbox\": {");
            sb.AppendLine("    \"gearRatios\": [" + GearList(setup, trans) + "],");
            sb.AppendLine("    \"friction\": 8,");
            sb.AppendLine("    \"shiftTime\": " + F(setup.ShiftTime));
            sb.AppendLine("  },");
        }

        if (drive.Contains("AWD") || drive.Contains("FWD"))
            sb.AppendLine("  \"frontDiff\": { \"gearRatio\": " + F(setup.FinalDrive) + ", \"diffType\": \"open\", \"diffTorqueSplit\": 0.5 },");
        if (drive.Contains("AWD") || drive.Contains("RWD") || !drive.Contains("FWD"))
            sb.AppendLine("  \"rearDiff\": { \"gearRatio\": " + F(setup.FinalDrive) + ", \"diffType\": \"open\", \"diffTorqueSplit\": 0.5 },");
        EndPart(sb);
        return sb.ToString();
    }

    public static string WriteMechanicalStandalone(MechanicalSetup setup, string modId, string drivetrain)
    {
        var vehicle = new JBeamVehicle
        {
            ModId = JBeamGenerator.Sanitize(modId),
            DisplayName = modId,
            Mechanical = setup,
            Drivetrain = drivetrain
        };
        var request = new JBeamBuildRequest
        {
            ModId = vehicle.ModId,
            DisplayName = vehicle.DisplayName,
            Drivetrain = drivetrain,
            Mechanical = setup,
            Meshes = new List<MeshSample>()
        };
        return WriteEngine(vehicle, request);
    }

    private static string GearList(MechanicalSetup setup, string trans)
    {
        var ratios = setup.GearRatios.Count > 0 ? setup.GearRatios : new List<double> { 3.45, 2.06, 1.45, 1.12, 0.91, 0.74 };
        if (trans.Contains("CVT", StringComparison.OrdinalIgnoreCase))
            return "-3.2, 0, 2.4, 0.5";
        var reverse = ratios[0] > 0 ? -ratios[0] : ratios[0];
        return F(reverse) + ", 0, " + string.Join(", ", ratios.Select(F));
    }

    private static void WriteGlowAndProps(StringBuilder sb, JBeamBuildRequest request)
    {
        var lights = request.Meshes.Where(m => m.Category is "Headlight" or "Taillight" or "TurnSignal" or "BrakeLight").ToList();
        if (lights.Count > 0)
        {
            sb.AppendLine("  \"glowMap\": {");
            for (var i = 0; i < lights.Count; i++)
            {
                var mesh = lights[i];
                var material = JBeamGenerator.MeshId(mesh.Name);
                var fn = mesh.Category switch
                {
                    "Headlight" => "lowhighbeam_filament",
                    "TurnSignal" => mesh.Side.Equals("Right", StringComparison.OrdinalIgnoreCase) ? "signal_R_filament" : "signal_L_filament",
                    "BrakeLight" => "brake_filament",
                    _ => "lowhighbeam_filament"
                };
                sb.Append("    \"" + material + "\": { \"simpleFunction\": \"" + fn + "\", \"off\": \"" + material + "\", \"on\": \"" + material + "_on\" }");
                sb.AppendLine(i + 1 < lights.Count ? "," : "");
            }
            sb.AppendLine("  },");
        }

        var steer = request.Meshes.FirstOrDefault(m => m.Category == "SteeringWheel");
        sb.AppendLine("  \"props\": [");
        sb.AppendLine("    [\"func\", \"mesh\", \"idRef:\", \"idX:\", \"idY:\", \"baseRotation\", \"rotation\", \"translation\", \"min\", \"max\", \"offset\", \"multiplier\"],");
        if (steer != null)
            sb.AppendLine("    [\"steering\", \"" + JBeamGenerator.MeshId(steer.Name) + "\", \"ref\", \"left\", \"back\", {\"x\":0,\"y\":0,\"z\":0}, {\"x\":0,\"y\":1,\"z\":0}, {\"x\":0,\"y\":0,\"z\":0}, -160, 160, 0, 1],");
        foreach (var light in lights)
        {
            var mesh = JBeamGenerator.MeshId(light.Name);
            sb.AppendLine("    [\"lowbeam\", \"" + mesh + "\", \"ref\", \"left\", \"back\", {\"x\":0,\"y\":0,\"z\":0}, {\"x\":0,\"y\":0,\"z\":0}, {\"x\":0,\"y\":0,\"z\":0}, 0, 0, 0, 1],");
        }
        sb.AppendLine("  ],");
    }

    private static void WriteSpecials(StringBuilder sb, JBeamBuildRequest request, JBeamVehicle vehicle)
    {
        var surfaces = request.Meshes.Where(m => m.Category is "ControlSurface" or "Propeller" or "Rotor" or "JetThruster").ToList();
        if (surfaces.Count > 0)
        {
            sb.AppendLine("  \"thrusters\": [");
            sb.AppendLine("    [\"id1:\", \"id2:\"],");
            foreach (var mesh in surfaces)
            {
                var group = JBeamGenerator.MeshId(mesh.Name);
                var node = vehicle.Nodes.FirstOrDefault(n => n.Group == group);
                var anchor = vehicle.FindNode("ref");
                if (node == null || anchor == null) continue;
                var factor = mesh.Category == "JetThruster" ? 18000 : mesh.Category == "Rotor" ? 9000 : 6000;
                sb.AppendLine("    {\"factor\":" + F(factor) + ", \"thrustLimit\":" + F(factor) + "},");
                sb.AppendLine("    [\"" + node.Id + "\", \"" + anchor.Id + "\"],");
            }
            sb.AppendLine("  ],");
            sb.AppendLine("  \"hydros\": [");
            sb.AppendLine("    [\"id1:\", \"id2:\"],");
            foreach (var mesh in surfaces.Where(m => m.Category == "ControlSurface"))
            {
                var nodes = vehicle.Nodes.Where(n => n.Group == JBeamGenerator.MeshId(mesh.Name)).Take(2).ToList();
                if (nodes.Count < 2) continue;
                sb.AppendLine("    {\"factor\":0.25, \"inRate\":2, \"outRate\":2},");
                sb.AppendLine("    [\"" + nodes[0].Id + "\", \"" + nodes[1].Id + "\"],");
            }
            sb.AppendLine("  ],");
        }

        var couplers = request.Meshes.Where(m => m.Category is "TrailerHitch" or "HeavyArm").ToList();
        if (couplers.Count > 0)
        {
            sb.AppendLine("  \"couplers\": [");
            sb.AppendLine("    [\"id1:\", \"id2:\"],");
            foreach (var mesh in couplers)
            {
                var node = vehicle.Nodes.FirstOrDefault(n => n.Group == JBeamGenerator.MeshId(mesh.Name));
                if (node == null) continue;
                sb.AppendLine("    {\"strength\":120000, \"radius\":0.12, \"lock\":false},");
                sb.AppendLine("    [\"" + node.Id + "\"],");
            }
            sb.AppendLine("  ],");
        }
    }

    private static void WriteCameras(StringBuilder sb, JBeamVehicle vehicle)
    {
        var seat = vehicle.Nodes.Where(n => n.Group == "body").OrderBy(n => Math.Abs(n.Y) + Math.Abs(n.X - 0.35)).FirstOrDefault();
        var x = seat?.X ?? 0.35;
        var y = (seat?.Y ?? 0) + 0.15;
        var z = (seat?.Z ?? 0.6) + 0.45;
        sb.AppendLine("  \"camerasInternal\": [");
        sb.AppendLine("    [\"type\", \"x\", \"y\", \"z\", \"fov\"],");
        sb.AppendLine("    [\"driver\", " + F(x) + ", " + F(y) + ", " + F(z) + ", 65]");
        sb.AppendLine("  ],");
        sb.AppendLine("  \"camerasExternal\": [");
        sb.AppendLine("    [\"type\", \"distance\", \"distanceMin\", \"fov\"],");
        sb.AppendLine("    [\"chase\", 6.5, 2.5, 55]");
        sb.AppendLine("  ],");
    }

    private static void WriteFlexbodies(StringBuilder sb, List<JBeamFlexbody> flex)
    {
        sb.AppendLine("  \"flexbodies\": [");
        sb.AppendLine("    [\"mesh\", \"[group]:\", \"nonFlexMaterials\"],");
        foreach (var item in flex)
            sb.AppendLine("    [\"" + item.Mesh + "\", [\"" + item.Group + "\"]],");
        sb.AppendLine("  ],");
    }

    private static void WriteNodes(StringBuilder sb, List<JBeamNode> nodes)
    {
        sb.AppendLine("  \"nodes\": [");
        sb.AppendLine("    [\"id\", \"posX\", \"posY\", \"posZ\"],");
        sb.AppendLine("    {\"collision\":true, \"selfCollision\":false, \"frictionCoef\":0.6, \"nodeMaterial\":\"|NM_METAL\"},");
        string? group = null;
        foreach (var node in nodes)
        {
            if (group != node.Group)
            {
                group = node.Group;
                sb.AppendLine("    {\"group\":\"" + group + "\"},");
            }
            sb.AppendLine("    {\"nodeWeight\":" + F(node.NodeWeight) + "},");
            sb.AppendLine("    [\"" + node.Id + "\", " + F(node.X) + ", " + F(node.Y) + ", " + F(node.Z) + "],");
        }
        sb.AppendLine("  ],");
    }

    private static void WriteBeams(StringBuilder sb, List<JBeamBeam> beams)
    {
        sb.AppendLine("  \"beams\": [");
        sb.AppendLine("    [\"id1:\", \"id2:\"],");
        sb.AppendLine("    {\"beamType\":\"|NORMAL\", \"beamLongBound\":1.0, \"beamShortBound\":1.0},");
        foreach (var beam in beams)
        {
            sb.Append("    {\"beamSpring\":" + F(beam.BeamSpring) + ", \"beamDamp\":" + F(beam.BeamDamp) +
                      ", \"beamDeform\":" + F(beam.BeamDeform) + ", \"beamStrength\":" + F(beam.BeamStrength));
            if (!string.IsNullOrWhiteSpace(beam.BreakGroup))
                sb.Append(", \"breakGroup\":\"" + beam.BreakGroup + "\"");
            sb.AppendLine("},");
            sb.AppendLine("    [\"" + beam.IdA + "\", \"" + beam.IdB + "\"],");
        }
        sb.AppendLine("  ],");
    }

    private static void WriteTriangles(StringBuilder sb, List<JBeamTriangle> tris)
    {
        sb.AppendLine("  \"triangles\": [");
        sb.AppendLine("    [\"id1:\", \"id2:\", \"id3:\"],");
        foreach (var tri in tris)
        {
            if (tri.Role == "Aero")
                sb.AppendLine("    {\"liftCoef\":" + F(tri.LiftCoef) + ", \"dragCoef\":" + F(tri.DragCoef) + ", \"stallAngle\":" + F(tri.StallAngle) + "},");
            else if (tri.Role == "Glass")
                sb.AppendLine("    {\"glass\":true, \"triangleType\":\"NORMALTYPE\"},");
            sb.AppendLine("    [\"" + tri.A + "\", \"" + tri.B + "\", \"" + tri.C + "\"],");
        }
        sb.AppendLine("  ],");
    }

    private static StringBuilder BeginPart(string part, string slot, string name)
    {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("\"" + part + "\": {");
        sb.AppendLine("  \"information\": { \"authors\": \"BeamNG Mod Studio\", \"name\": \"" + Escape(name) + "\", \"value\": 2000 },");
        sb.AppendLine("  \"slotType\": \"" + slot + "\",");
        return sb;
    }

    private static void EndPart(StringBuilder sb)
    {
        sb.AppendLine("}");
        sb.AppendLine("}");
    }

    private static string NodeGroup(JBeamVehicle vehicle, string id) => vehicle.FindNode(id)?.Group ?? "";

    private static bool IsAeroBeam(JBeamVehicle vehicle, JBeamBeam beam) =>
        beam.Role is "Aero" or "Coupler" || vehicle.FindNode(beam.IdA)?.Role is "Aero" or "Special";

    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Escape(string value) => (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static (double r, double g, double b) ParseColor(string hex)
    {
        var text = (hex ?? "").Trim().TrimStart('#');
        if (text.Length != 6) return (0.75, 0.78, 0.82);
        return (
            Convert.ToInt32(text[..2], 16) / 255.0,
            Convert.ToInt32(text[2..4], 16) / 255.0,
            Convert.ToInt32(text[4..6], 16) / 255.0);
    }
}
