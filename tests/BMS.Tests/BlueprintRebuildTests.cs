// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.App;
using BMS.Blueprint;
using BMS.Core;
using BMS.Geometry;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BMS.Tests;

public class BlueprintRebuildTests
{
    [Fact]
    public void Extractor_ReadsSyntheticFourViewSheet()
    {
        var path = WriteSyntheticSheet("synthetic_sedan_blueprint.png", suv: false);
        var detail = BlueprintDetailExtractor.Extract(path);
        Assert.InRange(detail.Length, 3.6f, 5.6f);
        Assert.InRange(detail.Width, 1.55f, 2.15f);
        Assert.InRange(detail.Height, 1.30f, 1.70f);
        Assert.InRange(detail.FrontAxleT, 0.10f, 0.36f);
        Assert.InRange(detail.RearAxleT, 0.62f, 0.90f);
        Assert.True(detail.RearAxleT > detail.FrontAxleT + 0.35f);
        Assert.Equal(64, detail.UpperRoofline.Length);
        Assert.True(BlueprintDetailExtractor.Sample(detail.UpperRoofline, 0.55f) > BlueprintDetailExtractor.Sample(detail.UpperRoofline, 0.08f));
        Assert.True(detail.ThreeBox);
        Assert.True(BlueprintDetailExtractor.Sample(detail.BodyHalfWidth, 0.02f) < BlueprintDetailExtractor.Sample(detail.BodyHalfWidth, 0.50f) * 0.82f);
        Assert.InRange(detail.WheelRadius, 0.33f, 0.42f);
    }

    [Fact]
    public void Builder_MakesGlassInteriorAndRoundWheelStations()
    {
        var path = WriteSyntheticSheet("synthetic_builder_blueprint.png", suv: false);
        var built = BlueprintRebuild.Build(path);
        var detail = built.Detail;
        var project = built.Project;

        Assert.Contains(project.Objects, o => o.Surface == "Paint" && o.Mesh.TriangleCount > 200);
        Assert.Contains(project.Objects, o => o.Surface == "Paint" && o.Name.Contains("body", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(o.BaseColor) && o.Mesh.Vertices.All(v => !v.HasVertexColor));
        Assert.Contains(project.Objects, o => o.Surface == "Glass" && o.Opacity is > 0.55f and < 0.75f);
        Assert.Contains(project.Objects, o => o.FixtureId.StartsWith("custom_blueprint_", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4, project.WheelHubs.Count);
        Assert.Equal(4, project.Objects.Where(o => o.FixtureId == "beamng_wheel" && o.Surface == "Rubber").Select(o => o.Name.Split(' ')[1]).Distinct().Count());
        Assert.All(project.WheelHubs, hub => Assert.InRange(hub.Z, detail.WheelRadius - 0.02f, detail.WheelRadius + 0.02f));

        var body = project.Objects.Where(o => o.Surface == "Paint").SelectMany(o => o.Mesh.Vertices).ToList();
        Assert.NotEmpty(body);
        var front = project.WheelHubs.First(h => h.Corner == "FL");
        var nearArch = body.Where(v => Math.Abs(v.Position.Y - front.Y) < detail.WheelRadius * 0.35f && v.Position.X > detail.Width * 0.28f).ToList();
        Assert.NotEmpty(nearArch);
        Assert.True(nearArch.Min(v => v.Position.Z) > detail.WheelRadius * 0.55f);
    }

    [Fact]
    public void NamedSheets_KeepDistinctSilhouettesWhenPresent()
    {
        var wrx = FirstExisting(
            "/tmp/bp-sheets/subaru_wrx_sti_mid.jpg",
            "/tmp/bp-sheets/subaru_wrx_sti.jpg");
        var qx = FirstExisting("/tmp/bp-sheets/infiniti_qx60_2016_wm.jpg", "/tmp/bp-sheets/infiniti_qx60_2016.jpg");
        var m5 = FirstExisting("/tmp/bp-sheets/bmw_m5_cs_2021_wm.jpg", "/tmp/bp-sheets/bmw_m5_cs_2021.jpg");
        if (wrx == null || qx == null || m5 == null) return;

        var wrxDetail = BlueprintDetailExtractor.Extract(wrx);
        var qxDetail = BlueprintDetailExtractor.Extract(qx);
        var m5Detail = BlueprintDetailExtractor.Extract(m5);
        Assert.Equal("SportSedan", wrxDetail.BodyClass);
        Assert.Equal("tall-wing", wrxDetail.SpoilerType);
        Assert.Equal("scoop", wrxDetail.HoodFeature);
        Assert.Equal("SUV", qxDetail.BodyClass);
        Assert.False(qxDetail.ThreeBox);
        Assert.True(qxDetail.RoofRails);
        Assert.True(qxDetail.Height > m5Detail.Height + 0.12f);
        Assert.Equal("twin-kidney", m5Detail.GrilleType);
        Assert.True(m5Detail.ThreeBox);
        Assert.Equal(4, m5Detail.ExhaustCount);
        Assert.InRange(wrxDetail.WheelRadius, 0.34f, 0.37f);
        Assert.InRange(qxDetail.WheelRadius, 0.39f, 0.42f);
        var wrxRoof = BlueprintDetailExtractor.Sample(wrxDetail.UpperRoofline, 0.55f);
        var wrxHood = BlueprintDetailExtractor.Sample(wrxDetail.UpperRoofline, 0.16f);
        var wrxTrunk = BlueprintDetailExtractor.Sample(wrxDetail.UpperRoofline, 0.88f);
        Assert.True(wrxHood < wrxRoof * 0.64f);
        Assert.True(wrxTrunk < wrxRoof * 0.74f);
        Assert.True(wrxDetail.RoofEndT < 0.78f);
        var qxRoof = BlueprintDetailExtractor.Sample(qxDetail.UpperRoofline, 0.55f);
        var qxTail = BlueprintDetailExtractor.Sample(qxDetail.UpperRoofline, 0.92f);
        Assert.True(qxTail < qxRoof * 0.92f);
        Assert.True(qxDetail.RoofEndT > 0.80f);

        var qxViews = Blueprint4ViewSegmenter.Segment(qx);
        var m5Views = Blueprint4ViewSegmenter.Segment(m5);
        var wrxViews = Blueprint4ViewSegmenter.Segment(wrx);
        var qxFixtures = BlueprintFixtureDetector.Detect(qxViews);
        var m5Fixtures = BlueprintFixtureDetector.Detect(m5Views);
        var wrxFixtures = BlueprintFixtureDetector.Detect(wrxViews);
        Assert.Single(qxFixtures.Where(f => f.Kind == "grille"));
        Assert.Equal("double-arch", qxFixtures.Single(f => f.Kind == "grille").Style);
        Assert.Equal(2, qxFixtures.Count(f => f.Kind == "roof-rail"));
        Assert.Equal(2, m5Fixtures.Count(f => f.Kind == "grille" && f.Style == "twin-kidney"));
        Assert.DoesNotContain(m5Fixtures, f => f.Kind == "roof-rail");
        Assert.True(m5Views.CarbonRoof);
        Assert.Contains(wrxFixtures, f => f.Kind == "scoop");
        Assert.Contains(wrxFixtures, f => f.Kind == "wing");
        Assert.Single(wrxFixtures.Where(f => f.Kind == "grille"));
        Assert.DoesNotContain(wrxFixtures, f => f.Kind == "roof-rail");
    }

    private static string? FirstExisting(params string[] paths) => paths.FirstOrDefault(File.Exists);

    private static string WriteSyntheticSheet(string fileName, bool suv)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bms-blueprint-tests");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        using var image = new Image<Rgba32>(900, 640, new Rgba32(255, 255, 255));
        var paint = suv ? new Rgba32(40, 70, 120) : new Rgba32(30, 90, 170);
        var glass = new Rgba32(190, 215, 230);
        DrawSide(image, 40, 40, 500, 230, paint, glass, suv);
        DrawFront(image, 600, 50, 240, 210, paint, glass);
        DrawTop(image, 50, 340, 500, 230, paint, glass);
        DrawFront(image, 600, 350, 240, 210, paint, glass);
        image.SaveAsPng(path);
        return path;
    }

    private static void DrawSide(Image<Rgba32> image, int x, int y, int w, int h, Rgba32 paint, Rgba32 glass, bool suv)
    {
        var roof = suv ? 0.18f : 0.28f;
        for (var py = 0; py < h; py++)
        {
            for (var px = 0; px < w; px++)
            {
                var u = px / (float)(w - 1);
                var v = py / (float)(h - 1);
                var top = u < 0.28f ? 0.48f - u * 0.4f : u < 0.42f ? 0.36f - (u - 0.28f) : u < 0.72f ? roof : suv ? roof + (u - 0.72f) * 0.4f : 0.42f;
                var bottom = 0.78f;
                if (Math.Abs(u - 0.22f) < 0.08f || Math.Abs(u - 0.78f) < 0.08f) bottom = 0.96f;
                if (v < top || v > bottom) continue;
                var window = u > 0.34f && u < 0.70f && v > top + 0.03f && v < 0.50f;
                image[x + px, y + py] = window ? glass : paint;
            }
        }
        FillCircle(image, x + (int)(w * 0.22f), y + (int)(h * 0.82f), (int)(h * 0.16f), new Rgba32(20, 20, 22));
        FillCircle(image, x + (int)(w * 0.78f), y + (int)(h * 0.82f), (int)(h * 0.16f), new Rgba32(20, 20, 22));
    }

    private static void DrawTop(Image<Rgba32> image, int x, int y, int w, int h, Rgba32 paint, Rgba32 glass)
    {
        for (var py = 0; py < h; py++)
        {
            for (var px = 0; px < w; px++)
            {
                var u = px / (float)(w - 1);
                var v = Math.Abs(py / (float)(h - 1) - 0.5f) * 2f;
                var half = u < 0.12f ? 0.55f + u : u > 0.88f ? 0.62f : 0.86f;
                if (v > half) continue;
                var window = u > 0.36f && u < 0.68f && v < 0.62f;
                image[x + px, y + py] = window ? glass : paint;
            }
        }
    }

    private static void DrawFront(Image<Rgba32> image, int x, int y, int w, int h, Rgba32 paint, Rgba32 glass)
    {
        for (var py = 0; py < h; py++)
        {
            for (var px = 0; px < w; px++)
            {
                var u = Math.Abs(px / (float)(w - 1) - 0.5f) * 2f;
                var v = py / (float)(h - 1);
                if (u > 0.82f || v < 0.08f || v > 0.92f) continue;
                var window = v > 0.16f && v < 0.46f && u < 0.62f;
                var lamp = v > 0.48f && v < 0.62f && u > 0.48f;
                image[x + px, y + py] = window ? glass : lamp ? new Rgba32(230, 235, 240) : paint;
            }
        }
    }

    private static void FillCircle(Image<Rgba32> image, int cx, int cy, int r, Rgba32 color)
    {
        for (var y = cy - r; y <= cy + r; y++)
        for (var x = cx - r; x <= cx + r; x++)
        {
            if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
            if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r)
                image[x, y] = color;
        }
    }
}
