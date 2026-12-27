// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Blueprint;
using BMS.Core;

namespace BMS.App;

/// <summary>Rebuilds a car from the uploaded 4-view blueprint and mounts the showroom wheels.</summary>
public static class BlueprintRebuild
{
    public static (BmsProject Project, BlueprintDetail Detail) Build(string imagePath)
    {
        var hull = BlueprintVisualHull.Build(imagePath);
        var project = new BmsProject();
        BlueprintHullCarBuilder.Build(project, hull);
        var wheels = BeamNGStudioLoader.BuildShowroomWheel(hull.Detail.WheelRadius, hull.Detail.WheelWidth);
        BlueprintHullCarBuilder.MountWheels(project, hull.Detail, wheels);
        project.Name = "Blueprint " + hull.Detail.BodyClass;
        project.ShowBlueprint = false;
        project.ShowJBeam = false;
        try
        {
            CustomFixtureCatalogService.Capture(project, hull.Detail);
            CustomFixturePreview.WriteThumbnails();
        }
        catch
        {
            // The catalog is a convenience. A write failure must not block the rebuild.
        }
        return (project, hull.Detail);
    }
}
