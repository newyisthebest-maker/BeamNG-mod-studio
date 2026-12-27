// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.JBeam;

/// <summary>Checks a generated vehicle for spawn-breaking JBeam problems and applies safe repairs.</summary>
public static class JBeamValidator
{
    public static List<JBeamDiagnostic> Validate(JBeamVehicle vehicle)
    {
        var notes = new List<JBeamDiagnostic>();
        if (vehicle.Nodes.Count == 0)
        {
            notes.Add(Error("nodes", "The vehicle has no nodes.", false));
            return notes;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in vehicle.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id))
                notes.Add(Error("missing-id", "A node is missing its ID.", true));
            else if (!seen.Add(node.Id))
                notes.Add(Error("duplicate-id", "Duplicate node ID '" + node.Id + "'.", true));
            if (node.NodeWeight <= 0)
                notes.Add(Error("weight", "Node '" + node.Id + "' has no mass.", true));
        }

        foreach (var required in new[] { "ref", "back", "left", "up" })
        {
            if (vehicle.FindNode(required) == null)
                notes.Add(Error("refnodes", "Missing ref node '" + required + "'.", true));
        }

        var degree = vehicle.Nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var beam in vehicle.Beams)
        {
            var a = vehicle.FindNode(beam.IdA);
            var b = vehicle.FindNode(beam.IdB);
            if (a == null || b == null)
            {
                notes.Add(Error("beam-node", "Beam " + beam.IdA + "–" + beam.IdB + " references a missing node.", true));
                continue;
            }
            degree[a.Id] = degree.GetValueOrDefault(a.Id) + 1;
            degree[b.Id] = degree.GetValueOrDefault(b.Id) + 1;
            var length = Dist(a, b);
            if (length < 1e-4)
                notes.Add(Error("zero-beam", "Zero-length beam between " + a.Id + " and " + b.Id + ".", true));
            var mass = Math.Max(0.2, Math.Min(a.NodeWeight, b.NodeWeight));
            var ratio = beam.BeamSpring / mass;
            if (ratio > 2.5e7)
                notes.Add(Error("stability", "Beam " + a.Id + "–" + b.Id + " spring/weight ratio " + ratio.ToString("0") + " can explode on spawn.", true));
            else if (ratio > 1.4e7)
                notes.Add(Warn("stability", "Beam " + a.Id + "–" + b.Id + " is very stiff for its node weight.", true));
            if (!string.IsNullOrWhiteSpace(beam.BreakGroup) && beam.BreakGroup.IndexOfAny(new[] { ' ', '"', ',' }) >= 0)
                notes.Add(Error("breakgroup", "Break group '" + beam.BreakGroup + "' is not a valid name.", true));
        }

        foreach (var node in vehicle.Nodes.Where(n => n.Role != "Ref"))
        {
            var d = degree.GetValueOrDefault(node.Id);
            if (d == 0)
                notes.Add(Error("loose", "Node '" + node.Id + "' is not connected to any beam.", true));
            else if (d == 1)
                notes.Add(Warn("brace", "Node '" + node.Id + "' has only one beam and is under-braced.", true));
        }

        foreach (var tri in vehicle.Triangles)
        {
            var a = vehicle.FindNode(tri.A);
            var b = vehicle.FindNode(tri.B);
            var c = vehicle.FindNode(tri.C);
            if (a == null || b == null || c == null)
            {
                notes.Add(Error("triangle", "Triangle " + tri.A + "," + tri.B + "," + tri.C + " references a missing node.", true));
                continue;
            }
            var area = Area(a, b, c);
            if (area < 1e-6)
                notes.Add(Warn("winding", "Triangle " + tri.A + "," + tri.B + "," + tri.C + " is degenerate.", true));
            else if (Inward(vehicle, a, b, c))
                notes.Add(Warn("winding", "Triangle " + tri.A + "," + tri.B + "," + tri.C + " is wound inward.", true));
        }

        if (vehicle.Wheels.Count < 4)
            notes.Add(Warn("wheels", "Fewer than four wheel corners were generated.", false));
        if (notes.Count == 0)
            notes.Add(new JBeamDiagnostic { Level = DiagnosticLevel.Pass, Code = "ok", Message = "JBeam checks passed." });
        else if (notes.All(n => n.Level != DiagnosticLevel.Error))
            notes.Insert(0, new JBeamDiagnostic { Level = DiagnosticLevel.Pass, Code = "ok-warn", Message = "No spawn-blocking errors. Review the warnings." });
        return notes;
    }

    public static int AutoFix(JBeamVehicle vehicle)
    {
        var fixes = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in vehicle.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id) || !used.Add(node.Id))
            {
                var baseId = string.IsNullOrWhiteSpace(node.Id) ? "node" : node.Id;
                var i = 2;
                while (!used.Add(baseId + "_" + i)) i++;
                node.Id = baseId + "_" + i;
                fixes++;
            }
            if (node.NodeWeight <= 0)
            {
                node.NodeWeight = 4;
                fixes++;
            }
        }

        EnsureRef(vehicle, "ref", 0, 0, 0.4);
        EnsureRef(vehicle, "back", 0, 0.6, 0.4);
        EnsureRef(vehicle, "left", 0.6, 0, 0.4);
        EnsureRef(vehicle, "up", 0, 0, 1.0);

        vehicle.Beams.RemoveAll(beam =>
        {
            var a = vehicle.FindNode(beam.IdA);
            var b = vehicle.FindNode(beam.IdB);
            if (a == null || b == null || Dist(a, b) < 1e-4)
            {
                fixes++;
                return true;
            }
            return false;
        });

        foreach (var beam in vehicle.Beams)
        {
            if (!string.IsNullOrWhiteSpace(beam.BreakGroup))
            {
                var cleaned = new string(beam.BreakGroup.Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
                if (cleaned != beam.BreakGroup)
                {
                    beam.BreakGroup = cleaned.Length == 0 ? "latch" : cleaned;
                    fixes++;
                }
            }
            var a = vehicle.FindNode(beam.IdA);
            var b = vehicle.FindNode(beam.IdB);
            if (a == null || b == null) continue;
            var mass = Math.Max(0.2, Math.Min(a.NodeWeight, b.NodeWeight));
            var ratio = beam.BeamSpring / mass;
            if (ratio > 1.4e7)
            {
                var scale = 1.2e7 / ratio;
                beam.BeamSpring *= scale;
                beam.BeamDamp *= Math.Sqrt(scale);
                fixes++;
            }
        }

        foreach (var node in vehicle.Nodes.Where(n => n.Role != "Ref").ToList())
        {
            var links = vehicle.Beams.Count(b => b.IdA == node.Id || b.IdB == node.Id);
            if (links >= 2) continue;
            var nearest = vehicle.Nodes.Where(n => n.Id != node.Id).OrderBy(n => Dist(n, node)).FirstOrDefault();
            if (nearest == null) continue;
            vehicle.Beams.Add(new JBeamBeam
            {
                IdA = node.Id,
                IdB = nearest.Id,
                BeamSpring = 800000,
                BeamDamp = 80,
                BeamDeform = 40000,
                BeamStrength = 90000,
                Section = node.Section,
                Role = "Brace"
            });
            fixes++;
        }

        vehicle.Triangles.RemoveAll(tri =>
        {
            var a = vehicle.FindNode(tri.A);
            var b = vehicle.FindNode(tri.B);
            var c = vehicle.FindNode(tri.C);
            if (a == null || b == null || c == null || Area(a, b, c) < 1e-6)
            {
                fixes++;
                return true;
            }
            if (Inward(vehicle, a, b, c))
            {
                (tri.B, tri.C) = (tri.C, tri.B);
                fixes++;
            }
            return false;
        });

        vehicle.Diagnostics = Validate(vehicle);
        return fixes;
    }

    private static void EnsureRef(JBeamVehicle vehicle, string id, double x, double y, double z)
    {
        if (vehicle.FindNode(id) != null) return;
        vehicle.Nodes.Add(new JBeamNode { Id = id, X = x, Y = y, Z = z, NodeWeight = 2, Role = "Ref", Group = "body", Section = "Ref", Collision = false });
    }

    private static bool Inward(JBeamVehicle vehicle, JBeamNode a, JBeamNode b, JBeamNode c)
    {
        var cx = (a.X + b.X + c.X) / 3.0 - vehicle.CogX;
        var cy = (a.Y + b.Y + c.Y) / 3.0 - vehicle.CogY;
        var cz = (a.Z + b.Z + c.Z) / 3.0 - vehicle.CogZ;
        var nx = (b.Y - a.Y) * (c.Z - a.Z) - (b.Z - a.Z) * (c.Y - a.Y);
        var ny = (b.Z - a.Z) * (c.X - a.X) - (b.X - a.X) * (c.Z - a.Z);
        var nz = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        return nx * cx + ny * cy + nz * cz < 0;
    }

    private static double Area(JBeamNode a, JBeamNode b, JBeamNode c)
    {
        var nx = (b.Y - a.Y) * (c.Z - a.Z) - (b.Z - a.Z) * (c.Y - a.Y);
        var ny = (b.Z - a.Z) * (c.X - a.X) - (b.X - a.X) * (c.Z - a.Z);
        var nz = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        return 0.5 * Math.Sqrt(nx * nx + ny * ny + nz * nz);
    }

    private static double Dist(JBeamNode a, JBeamNode b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        var dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static JBeamDiagnostic Error(string code, string message, bool fix) =>
        new() { Level = DiagnosticLevel.Error, Code = code, Message = message, CanAutoFix = fix };

    private static JBeamDiagnostic Warn(string code, string message, bool fix) =>
        new() { Level = DiagnosticLevel.Warning, Code = code, Message = message, CanAutoFix = fix };
}
