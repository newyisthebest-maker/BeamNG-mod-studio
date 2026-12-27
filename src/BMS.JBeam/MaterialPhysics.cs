// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.JBeam;

/// <summary>
/// Computes BeamNG-style node and beam baselines from material constants and a safety era.
/// Spring is E*A/L. Damping is a fraction of critical damping. Deform and strength are stress times area.
/// </summary>
public static class MaterialPhysics
{
    // Reference section: a 50 mm wide strip of the material's typical panel or tube wall.
    // Areas are chosen so baseline numbers land in the range BeamNG vehicles actually use.
    private static readonly Dictionary<JBeamMaterial, MaterialConstants> Table = new()
    {
        [JBeamMaterial.MildSteel] = new("Mild steel", 7850, 200e9, 250e6, 400e6, 0.08, 0.000050),
        [JBeamMaterial.HighStrengthSteel] = new("High-strength steel", 7850, 210e9, 550e6, 780e6, 0.07, 0.000045),
        [JBeamMaterial.Aluminum] = new("Aluminum", 2700, 69e9, 240e6, 310e6, 0.06, 0.000070),
        [JBeamMaterial.CarbonFiber] = new("Carbon fiber", 1600, 70e9, 600e6, 900e6, 0.04, 0.000040),
        [JBeamMaterial.FiberglassPlastic] = new("Fiberglass / plastic", 1850, 20e9, 120e6, 200e6, 0.10, 0.000080),
        [JBeamMaterial.HeavyTubeSteel] = new("Heavy tube steel", 7850, 200e9, 350e6, 520e6, 0.09, 0.000180),
        [JBeamMaterial.TemperedGlass] = new("Tempered glass", 2500, 70e9, 50e6, 70e6, 0.02, 0.000025),
        [JBeamMaterial.Rubber] = new("Rubber", 1100, 0.05e9, 8e6, 15e6, 0.25, 0.000200)
    };

    public static MaterialConstants Constants(JBeamMaterial material) => Table[material];

    public static bool TryParseMaterial(string? name, out JBeamMaterial material)
    {
        material = JBeamMaterial.MildSteel;
        if (string.IsNullOrWhiteSpace(name)) return false;
        var key = Normalize(name);
        foreach (var value in Enum.GetValues<JBeamMaterial>())
        {
            if (Normalize(value.ToString()) == key)
            {
                material = value;
                return true;
            }
        }
        material = key switch
        {
            "steel" => JBeamMaterial.MildSteel,
            "hss" => JBeamMaterial.HighStrengthSteel,
            "alu" or "aluminium" => JBeamMaterial.Aluminum,
            "carbon" => JBeamMaterial.CarbonFiber,
            "fiberglass" or "plastic" or "fibreglass" => JBeamMaterial.FiberglassPlastic,
            "tube" or "cage" => JBeamMaterial.HeavyTubeSteel,
            "glass" => JBeamMaterial.TemperedGlass,
            _ => JBeamMaterial.MildSteel
        };
        return key is "steel" or "hss" or "alu" or "aluminium" or "carbon" or "fiberglass" or "plastic" or "fibreglass" or "tube" or "cage" or "glass";
    }

    public static bool TryParseEra(string? name, out SafetyEra era)
    {
        era = SafetyEra.Modern;
        if (string.IsNullOrWhiteSpace(name)) return false;
        var key = Normalize(name);
        if (key is "classic" or "old") { era = SafetyEra.Classic; return true; }
        if (key is "nineties" or "1990s" or "2000s" or "1990s2000s") { era = SafetyEra.Nineties; return true; }
        if (key is "modern" or "current") { era = SafetyEra.Modern; return true; }
        if (key is "racerollcage" or "race" or "rollcage" or "cage") { era = SafetyEra.RaceRollCage; return true; }
        return Enum.TryParse(name.Replace(" ", ""), true, out era);
    }

    /// <summary>
    /// Baseline for one node and one beam.
    /// <paramref name="beamLengthM"/> is the beam length in meters.
    /// <paramref name="nodeVolumeM3"/> is the volume represented by the node.
    /// </summary>
    public static BeamBaseline Compute(JBeamMaterial material, SafetyEra era, double beamLengthM, double nodeVolumeM3)
    {
        var m = Table[material];
        var length = Math.Max(beamLengthM, 0.01);
        var volume = Math.Max(nodeVolumeM3, 1e-6);
        var (springScale, dampScale, deformScale, strengthScale, weightScale, areaScale) = EraScale(era);

        var area = m.ReferenceAreaM2 * areaScale;
        var nodeWeight = m.DensityKgPerM3 * volume * weightScale;
        var spring = m.YoungModulusPa * area / length * springScale;
        var damp = 2.0 * Math.Sqrt(Math.Max(spring, 1.0) * Math.Max(nodeWeight, 0.05)) * m.DampingRatio * dampScale;
        var deform = m.YieldPa * area * deformScale;
        var strength = m.UltimatePa * area * strengthScale;
        // Strength must stay above the deformation threshold or the beam breaks before it yields.
        if (strength < deform * 1.15)
            strength = deform * 1.15;
        return new BeamBaseline(nodeWeight, spring, damp, deform, strength);
    }

    public static (double Spring, double Damp, double Deform, double Strength, double Weight, double Area) EraScale(SafetyEra era) => era switch
    {
        // Older cars: heavier nodes, softer beams, earlier deformation.
        SafetyEra.Classic => (0.55, 0.85, 0.62, 0.70, 1.18, 1.00),
        // 1990s-2000s: firmer than classic, still softer than a modern safety cell.
        SafetyEra.Nineties => (0.78, 0.92, 0.82, 0.86, 1.06, 1.00),
        // Roll cages: stiffer, stronger tubes, slightly lighter allowance.
        SafetyEra.RaceRollCage => (1.85, 1.10, 1.55, 2.10, 0.90, 1.35),
        _ => (1.00, 1.00, 1.00, 1.00, 1.00, 1.00)
    };

    /// <summary>
    /// Builds a foundation JBeam document from raw mesh buffers: one node per vertex, one beam per edge,
    /// one triangle per triangulated face. Phase 4 will replace this with a full vehicle exporter.
    /// </summary>
    public static JBeamDocument FromMesh(
        string name,
        IReadOnlyList<(float X, float Y, float Z)> vertices,
        IReadOnlyList<(int A, int B)> edges,
        IReadOnlyList<(int A, int B, int C)> triangles,
        JBeamMaterial material,
        SafetyEra era)
    {
        var doc = new JBeamDocument { Name = name, Material = material, Era = era };
        var volumeEach = vertices.Count == 0 ? 0.001 : Math.Max(0.0002, 0.02 / vertices.Count);
        var baselineLength = 0.1;
        if (edges.Count > 0)
        {
            double sum = 0;
            foreach (var e in edges)
            {
                var a = vertices[e.A];
                var b = vertices[e.B];
                var dx = a.X - b.X;
                var dy = a.Y - b.Y;
                var dz = a.Z - b.Z;
                sum += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            baselineLength = Math.Max(0.01, sum / edges.Count);
        }

        var baseline = Compute(material, era, baselineLength, volumeEach);
        for (var i = 0; i < vertices.Count; i++)
        {
            var v = vertices[i];
            doc.Nodes.Add(new JBeamNode
            {
                Id = "n" + i,
                X = v.X,
                Y = v.Y,
                Z = v.Z,
                NodeWeight = baseline.NodeWeight
            });
        }

        foreach (var e in edges)
        {
            if ((uint)e.A >= (uint)vertices.Count || (uint)e.B >= (uint)vertices.Count) continue;
            var a = vertices[e.A];
            var b = vertices[e.B];
            var dx = a.X - b.X;
            var dy = a.Y - b.Y;
            var dz = a.Z - b.Z;
            var length = Math.Max(0.01, Math.Sqrt(dx * dx + dy * dy + dz * dz));
            var beam = Compute(material, era, length, volumeEach);
            doc.Beams.Add(new JBeamBeam
            {
                IdA = "n" + e.A,
                IdB = "n" + e.B,
                BeamSpring = beam.BeamSpring,
                BeamDamp = beam.BeamDamp,
                BeamDeform = beam.BeamDeform,
                BeamStrength = beam.BeamStrength
            });
        }

        foreach (var t in triangles)
        {
            if ((uint)t.A >= (uint)vertices.Count || (uint)t.B >= (uint)vertices.Count || (uint)t.C >= (uint)vertices.Count)
                continue;
            doc.Triangles.Add(new JBeamTriangle { A = "n" + t.A, B = "n" + t.B, C = "n" + t.C });
        }
        return doc;
    }

    private static string Normalize(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
}
