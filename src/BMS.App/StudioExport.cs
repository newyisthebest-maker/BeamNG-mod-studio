// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;

namespace BMS.App;

/// <summary>Builds generator input and Collada meshes from the live project scene.</summary>
public static class StudioExport
{
    public static JBeamBuildRequest BuildRequest(BmsProject project, string? section = null)
    {
        var specs = project.Specs;
        var realism = project.Realism;
        if (realism.CurbWeightKg <= 200 && specs.CurbWeightKg > 200)
            realism.CurbWeightKg = specs.CurbWeightKg;
        if (string.IsNullOrWhiteSpace(realism.ChassisMaterial))
            realism.ChassisMaterial = specs.ChassisMaterial;
        if (string.IsNullOrWhiteSpace(realism.SafetyEra))
            realism.SafetyEra = project.SafetyEra;

        var mechanical = project.Mechanical;
        if (mechanical.TargetHorsepower <= 0 && specs.Horsepower > 0)
            mechanical.TargetHorsepower = specs.Horsepower;

        var request = new JBeamBuildRequest
        {
            ModId = JBeamGenerator.Sanitize(string.IsNullOrWhiteSpace(specs.CarModelName) ? project.Name : specs.CarModelName),
            DisplayName = string.IsNullOrWhiteSpace(specs.CarModelName) ? project.Name : specs.CarModelName,
            Chassis = string.IsNullOrWhiteSpace(specs.Chassis) ? "Unibody" : specs.Chassis,
            Drivetrain = string.IsNullOrWhiteSpace(specs.Drivetrain) ? "AWD" : specs.Drivetrain,
            EngineLayout = specs.EngineLayout,
            Transmission = specs.Transmission,
            Horsepower = specs.Horsepower,
            WheelbaseM = specs.WheelbaseMm > 0 ? specs.WheelbaseMm / 1000.0 : 0,
            TrackM = specs.TrackWidthMm > 0 ? specs.TrackWidthMm / 1000.0 : 0,
            Realism = realism,
            Mechanical = mechanical,
            Previous = project.JBeam,
            RegenerateSection = section
        };

        foreach (var obj in project.Objects)
        {
            if (!SceneGraph.IsEffectivelyVisible(project, obj) || obj.Mesh.Vertices.Count == 0) continue;
            obj.Mesh.RecalculateAll();
            var world = SceneGraph.WorldMatrix(project, obj);
            var sample = new MeshSample
            {
                Name = obj.Name,
                Category = obj.Category.ToString(),
                Material = obj.Material.ToString(),
                Side = obj.Properties.Side.ToString()
            };
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var vertex in obj.Mesh.Vertices)
            {
                var p = Vector3.Transform(vertex.Position, world);
                sample.Vertices.Add((p.X, p.Y, p.Z));
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            foreach (var tri in obj.Mesh.Triangulate())
                sample.Triangles.Add(tri);
            sample.MinX = min.X; sample.MinY = min.Y; sample.MinZ = min.Z;
            sample.MaxX = max.X; sample.MaxY = max.Y; sample.MaxZ = max.Z;
            request.Meshes.Add(sample);
        }
        return request;
    }

    public static List<DaeExportMesh> BuildDaeMeshes(BmsProject project)
    {
        var meshes = new List<DaeExportMesh>();
        foreach (var obj in project.Objects)
        {
            if (!SceneGraph.IsEffectivelyVisible(project, obj) || obj.Mesh.Faces.Count == 0) continue;
            obj.Mesh.RecalculateAll();
            var world = SceneGraph.WorldMatrix(project, obj);
            var mesh = new DaeExportMesh
            {
                Name = JBeamGenerator.MeshId(obj.Name),
                Material = JBeamGenerator.MeshId(obj.Name)
            };
            foreach (var vertex in obj.Mesh.Vertices)
            {
                mesh.Positions.Add(Vector3.Transform(vertex.Position, world));
                var n = Vector3.TransformNormal(vertex.Normal, world);
                mesh.Normals.Add(n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : Vector3.UnitZ);
                mesh.Uvs.Add(vertex.Uv);
            }
            mesh.Triangles.AddRange(obj.Mesh.Triangulate());
            meshes.Add(mesh);
        }
        return meshes;
    }

    public static string MaterialsJson(BmsProject project, JBeamVehicle vehicle)
    {
        var materials = project.Objects
            .Where(o => o.Mesh.Faces.Count > 0)
            .Select(o => (JBeamGenerator.MeshId(o.Name), string.IsNullOrWhiteSpace(o.BaseColor) ? "#C5CDD6" : o.BaseColor));
        return JBeamWriter.WriteMaterials(vehicle, materials);
    }
}
