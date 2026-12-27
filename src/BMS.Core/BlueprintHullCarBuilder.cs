// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Blueprint;
using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>
/// Turns a 4-view visual hull into a studio car and mounts the showroom wheels.
/// The body mesh is reconstructed from the uploaded sheet.
/// </summary>
public static class BlueprintHullCarBuilder
{
    public static void Build(BmsProject project, BlueprintHullResult hull)
    {
        project.Objects.Clear();
        project.WheelHubs.Clear();
        var detail = hull.Detail;
        project.BodyClass = detail.BodyClass;
        project.Name = "Blueprint " + detail.BodyClass;

        var paint = string.IsNullOrWhiteSpace(detail.PaintHex) ? "#4A6A88" : detail.PaintHex;
        if (hull.Body.Faces.Count > 0)
            Add(project, "Blueprint body", hull.Body, ComponentCategory.BodyShell, "Paint", paint, 0.16f, 0.24f, 1f, 1f);
        if (hull.Roof.Faces.Count > 0)
            Add(project, "Blueprint roof", hull.Roof, ComponentCategory.Unclassified, "Trim", "#1A1C1E", 0.22f, 0.42f, 0.28f, 1f);
        if (hull.Glass.Faces.Count > 0)
            Add(project, "Blueprint glass", hull.Glass, ComponentCategory.Window, "Glass", "#2E4658", 0.04f, 0.04f, 1f, 0.68f);
        if (hull.Trim.Faces.Count > 0)
            Add(project, "Blueprint trim", hull.Trim, ComponentCategory.Unclassified, "Trim", "#1C1E22", 0.08f, 0.58f, 0.08f, 1f);

        BlueprintFixtureFactory.Attach(project, hull);

        var halfL = detail.Length * 0.5f;
        var frontY = -halfL + detail.FrontAxleT * detail.Length;
        var rearY = -halfL + detail.RearAxleT * detail.Length;
        var stance = hull.Views.BodyWidth > 1.2f ? hull.Views.BodyWidth : detail.Width;
        var track = Math.Max(0.54f, stance * 0.5f - detail.WheelWidth * 0.55f);
        var hubZ = detail.WheelRadius;
        project.WheelHubs =
        [
            new WheelHubMark { Corner = "FL", X = track, Y = frontY, Z = hubZ },
            new WheelHubMark { Corner = "FR", X = -track, Y = frontY, Z = hubZ },
            new WheelHubMark { Corner = "RL", X = track, Y = rearY, Z = hubZ },
            new WheelHubMark { Corner = "RR", X = -track, Y = rearY, Z = hubZ }
        ];
    }

    public static void MountWheels(BmsProject project, BlueprintDetail detail, IReadOnlyList<AssetPart> wheelParts) =>
        PrecisionBlueprintCarBuilder.MountWheels(project, detail, wheelParts);

    private static void Add(BmsProject project, string name, EditableMesh mesh, ComponentCategory category, string surface, string hex, float metallic, float roughness, float clearcoat, float opacity)
    {
        mesh.RecalculateAll();
        project.Objects.Add(new SceneObject
        {
            Name = SceneGraph.UniqueName(project, name),
            Mesh = mesh,
            Category = category,
            CategoryManuallySet = true,
            Properties = ComponentPropertyFactory.Create(category),
            ClassificationReason = "Reconstructed from the uploaded blueprint views.",
            Surface = surface,
            BaseColor = hex,
            Metallic = metallic,
            Roughness = roughness,
            Clearcoat = clearcoat,
            Opacity = opacity,
            Gloss = 1f - roughness,
            TwoSided = surface == "Glass"
        });
    }
}
