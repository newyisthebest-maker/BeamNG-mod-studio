// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.JBeam;

public readonly record struct CurvePoint(double Rpm, double TorqueNm, double Horsepower);

/// <summary>Deterministic torque and horsepower curves from the mechanical studio inputs.</summary>
public static class MechanicalCurves
{
    public static List<CurvePoint> Build(MechanicalSetup setup)
    {
        var points = new List<CurvePoint>();
        var redline = Math.Clamp(setup.RedlineRpm, 1500, 12000);
        var peakHp = Math.Max(20, setup.TargetHorsepower);
        var layout = setup.EngineLayout ?? "Inline";
        if (layout.Contains("Electric", StringComparison.OrdinalIgnoreCase))
        {
            var electricTorque = peakHp * 5252.0 / Math.Max(1800, redline * 0.35);
            for (var rpm = 500.0; rpm <= redline; rpm += 250)
            {
                var torque = rpm < redline * 0.35 ? electricTorque : electricTorque * (redline * 0.35 / rpm);
                points.Add(new CurvePoint(rpm, torque, torque * rpm / 5252.0));
            }
            return points;
        }

        var displacement = Math.Max(0.4, setup.DisplacementL);
        var boost = setup.Aspiration is "Turbo" or "Supercharger" ? Math.Max(0, setup.BoostPsi) : 0;
        var compression = Math.Clamp(setup.Compression, 7, 14);
        var volumetric = 0.82 + (compression - 8) * 0.015 + boost * 0.012;
        if (layout.Contains("Rotary", StringComparison.OrdinalIgnoreCase)) volumetric *= 0.92;
        var peakTorque = displacement * 100.0 * volumetric * (setup.Cylinders >= 8 ? 1.04 : 1.0);
        var targetTorque = peakHp * 5252.0 / (redline * 0.72);
        peakTorque = peakTorque * 0.45 + targetTorque * 0.55;
        var peakRpm = layout.Contains("Flat", StringComparison.OrdinalIgnoreCase) || layout.Contains("Boxer", StringComparison.OrdinalIgnoreCase)
            ? redline * 0.62
            : redline * 0.68;

        for (var rpm = 800.0; rpm <= redline; rpm += 250)
        {
            var x = rpm / peakRpm;
            var shape = Math.Exp(-Math.Pow((x - 1.0) / 0.55, 2));
            var torque = peakTorque * (0.42 + 0.58 * shape);
            if (boost > 0 && rpm > 1800)
                torque *= 1.0 + Math.Min(0.35, boost * 0.018);
            points.Add(new CurvePoint(rpm, torque, torque * rpm / 5252.0));
        }
        return points;
    }

    public static double PeakHorsepower(MechanicalSetup setup) =>
        Build(setup).Max(p => p.Horsepower);
}
