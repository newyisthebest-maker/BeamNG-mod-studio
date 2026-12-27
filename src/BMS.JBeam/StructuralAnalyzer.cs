// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.JBeam;

public sealed class AnalysisFinding
{
    public string Severity { get; set; } = "Info";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Suggestion { get; set; } = "";
}

/// <summary>
/// Static structural checks on the generated node-beam model.
/// This does not simulate a crash. BeamNG.drive is the crash test.
/// </summary>
public static class StructuralAnalyzer
{
    public static List<AnalysisFinding> Analyze(JBeamVehicle vehicle, string focus = "all")
    {
        var findings = new List<AnalysisFinding>();
        if (vehicle.Nodes.Count == 0)
        {
            findings.Add(new AnalysisFinding { Severity = "Error", Title = "No JBeam", Detail = "Generate JBeam before running the structural analyzer.", Suggestion = "Run generate jbeam." });
            return findings;
        }

        var degree = vehicle.Nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var beam in vehicle.Beams)
        {
            if (degree.ContainsKey(beam.IdA)) degree[beam.IdA]++;
            if (degree.ContainsKey(beam.IdB)) degree[beam.IdB]++;
        }

        foreach (var node in vehicle.Nodes.Where(n => n.Role != "Ref" && degree.GetValueOrDefault(n.Id) < 3))
        {
            if (!Matches(focus, node.Section, node.Y)) continue;
            findings.Add(new AnalysisFinding
            {
                Severity = "Warning",
                Title = "Under-braced node",
                Detail = node.Id + " in " + node.Section + " has " + degree.GetValueOrDefault(node.Id) + " beam(s).",
                Suggestion = "Add a diagonal brace from " + node.Id + " to the nearest safety-cell node, or regenerate " + node.Section + "."
            });
        }

        CompareZone(vehicle, findings, focus, "FrontCrumple", "Firewall", frontal: true);
        CompareZone(vehicle, findings, focus, "RearCrumple", "Pillars", frontal: false);
        if (focus is "all" or "side" or "rollover")
        {
            var lateral = vehicle.Beams.Where(b => b.Role == "Brace").ToList();
            if (lateral.Count < 4)
                findings.Add(new AnalysisFinding
                {
                    Severity = "Warning",
                    Title = "Sparse lateral bracing",
                    Detail = "Only " + lateral.Count + " diagonal braces connect the left and right rails.",
                    Suggestion = "Regenerate the Floorpan or Pillars section so side impacts meet a braced cabin."
                });
        }

        var mass = vehicle.Nodes.Sum(n => n.NodeWeight);
        var front = vehicle.Nodes.Where(n => n.Y < 0).Sum(n => n.NodeWeight);
        var split = mass <= 0 ? 0 : front / mass;
        if (Math.Abs(split - vehicle.FrontWeightFraction) > 0.04)
            findings.Add(new AnalysisFinding
            {
                Severity = "Warning",
                Title = "Weight split drifted",
                Detail = "Generated front share is " + (split * 100).ToString("0.0") + "%, requested " + (vehicle.FrontWeightFraction * 100).ToString("0.0") + "%.",
                Suggestion = "Set curb weight and front/rear split in the realism wizard, then generate JBeam again."
            });
        if (Math.Abs(vehicle.CogX) > 0.12)
            findings.Add(new AnalysisFinding
            {
                Severity = "Warning",
                Title = "Center of gravity is off center",
                Detail = "CoG X is " + vehicle.CogX.ToString("0.000") + " m.",
                Suggestion = "Center the body on X=0, or move heavy nodes toward the vehicle centerline."
            });

        if (focus is "all" or "handling")
        {
            var springs = vehicle.Beams.Where(b => b.Role == "Suspension").Select(b => b.BeamSpring).ToList();
            if (springs.Count > 0)
            {
                var avg = springs.Average();
                findings.Add(new AnalysisFinding
                {
                    Severity = "Info",
                    Title = "Suspension baseline",
                    Detail = "Average suspension spring is " + avg.ToString("0") + " N/m across " + springs.Count + " beams.",
                    Suggestion = avg < 20000
                        ? "Raise spring rate in the Suspension Designer if the car sits too low in BeamNG."
                        : avg > 120000
                            ? "Lower spring rate if the car hops over bumps in BeamNG."
                            : "Spring rate is in a typical street range. Confirm ride height in BeamNG.drive."
                });
            }
        }

        if (findings.Count == 0)
            findings.Add(new AnalysisFinding
            {
                Severity = "Pass",
                Title = "No structural warnings",
                Detail = "Bracing, crumple contrast, and weight split look consistent for this focus.",
                Suggestion = "Export the mod and run the matching crash in BeamNG.drive. This lab does not simulate the impact."
            });
        return findings;
    }

    private static void CompareZone(JBeamVehicle vehicle, List<AnalysisFinding> findings, string focus, string crumple, string cabin, bool frontal)
    {
        if (frontal && focus is not ("all" or "frontal")) return;
        if (!frontal && focus is not ("all" or "rear")) return;
        var crumpleBeams = vehicle.Beams.Where(b => b.Section == crumple).ToList();
        var cabinBeams = vehicle.Beams.Where(b => b.Section == cabin || b.Section == "Pillars" || b.Section == "Roof").ToList();
        if (crumpleBeams.Count == 0 || cabinBeams.Count == 0) return;
        var crumpleSpring = crumpleBeams.Average(b => b.BeamSpring);
        var cabinSpring = cabinBeams.Average(b => b.BeamSpring);
        if (cabinSpring < crumpleSpring * 1.05 && vehicle.Era == SafetyEra.Modern)
            findings.Add(new AnalysisFinding
            {
                Severity = "Warning",
                Title = crumple + " is not softer than the cabin",
                Detail = "Crumple spring " + crumpleSpring.ToString("0") + " vs cabin " + cabinSpring.ToString("0") + ".",
                Suggestion = "Lower " + crumple + " beamSpring by about 20%, or raise Firewall/Pillar beamStrength, then validate again."
            });
        else if (crumpleSpring > cabinSpring * 1.4)
            findings.Add(new AnalysisFinding
            {
                Severity = "Warning",
                Title = crumple + " is stiffer than the safety cell",
                Detail = "A stiff crumple zone pushes crash energy into the cabin.",
                Suggestion = "Set " + crumple + " beamDeform lower than the cabin and regenerate that section."
            });
    }

    private static bool Matches(string focus, string section, double y) => focus switch
    {
        "frontal" => section is "FrontCrumple" or "EngineBay" or "Firewall" || y < 0,
        "rear" => section is "RearCrumple" || y > 0.4,
        "side" => section is "Pillars" or "Floorpan" or "Door",
        "rollover" => section is "Roof" or "Pillars",
        "handling" => section == "Suspension",
        _ => true
    };
}
