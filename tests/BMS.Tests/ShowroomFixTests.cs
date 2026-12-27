// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO.Compression;
using System.Numerics;
using System.Text;
using BMS.App;
using BMS.Blueprint;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;

namespace BMS.Tests;

public class ShowroomFixTests
{
    [Fact]
    public void FactoryConfig_PicksSportSedanPcAndReadsRelaxedJbeamMeshes()
    {
        var picked = BeamNGFactoryConfig.PickConfigName(
            ["wagon_M.pc", "rally.pc", "sport_RS_M.pc", "police.pc", "base_M.pc"],
            "base_M",
            sportTrim: true,
            bodyClass: "SportSedan");
        Assert.Equal("sport_RS_M.pc", picked);

        var parts = BeamNGFactoryConfig.ReadActiveParts("""
            {
              // factory sport sedan
              "parts": {
                "sunburst2_body": "sunburst_body_sedan",
                "sunburst2_hood": "sunburst_hood_sport",
                "sunburst2_wagon": "",
                "sunburst2_rally": "none",
              },
            }
            """);
        Assert.Contains("sunburst_body_sedan", parts);
        Assert.Contains("sunburst_hood_sport", parts);
        Assert.DoesNotContain("none", parts);

        var meshes = BeamNGFactoryConfig.ReadFlexbodyMeshes("""
            {
              "sunburst_body_sedan": {
                "flexbodies": [
                  ["mesh", ["group"]],
                  ["sunburst2_body", ["sunburst2_body"]],
                  ["sunburst2_hood_sport", ["sunburst2"]],
                ],
              },
              "sunburst_wagon_body": {
                "flexbodies": [
                  ["mesh", ["group"]],
                  ["sunburst2_tailgate_wagon", ["sunburst2"]],
                ],
              },
            }
            """, parts);
        Assert.Contains("sunburst2_body", meshes);
        Assert.Contains("sunburst2_hood_sport", meshes);
        Assert.DoesNotContain("sunburst2_tailgate_wagon", meshes);
    }

    [Fact]
    public void JbeamScanner_ReadsActivePartsWithMissingCommasAndComments()
    {
        var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sunburst2_body_sedan",
            "sunburst2_door_FL",
            "sunburst2_fender_L",
            "sunburst2_hood_sport",
            "sunburst2_windshield",
            "sunburst2_seat_FL"
        };
        var meshes = BeamNGFactoryConfig.ReadFlexbodyMeshes("""
            {
              "sunburst2_body_sedan": {
                "information": {
                  "authors": "BeamNG"
                  "name": "Sedan Body"
                }
                // body shell, glass, and lettering live on the sedan part
                "slotType": "sunburst2_body"
                "flexbodies": [
                  ["mesh", "[group]:", "nonFlexMaterials"]
                  ["sunburst2_body", ["sunburst2_body"]]
                  ["sunburst2_lettering", "sunburst2_body"]
                  ["sunburst2_windshield_dmg", ["sunburst2_body"]]
                  ["sunburst2_body_wagon", ["sunburst2_body"]]
                ]
              }
              /* doors are a separate relaxed jbeam part */
              "sunburst2_door_FL": {
                "slotType": "sunburst2_door_FL"
                "flexbodies": [
                  ["mesh", "[group]:"]
                  ["sunburst2_door_FL", ["sunburst2_door_FL", "sunburst2_door_FL_int"]]
                ]
              }
              "sunburst2_fender_L": {
                "flexbodies": [
                  ["sunburst2_fender_L", ["sunburst2_fender_L"]]
                ]
              }
              "sunburst2_hood_sport": {
                "flexbodies": [
                  ["sunburst2_hood_sport", "sunburst2_hood"]
                ]
              }
              "sunburst2_windshield": {
                "flexbodies": [
                  ["sunburst2_windshield", ["sunburst2_glass"]]
                ]
              }
              "sunburst2_seat_FL": {
                "flexbodies": [
                  ["sunburst2_seat_FL", ["sunburst2_interior"]]
                ]
              }
              "sunburst2_tailgate_wagon": {
                "flexbodies": [
                  ["sunburst2_tailgate_wagon", ["sunburst2_wagon"]]
                ]
              }
            }
            """, parts);

        Assert.Contains("sunburst2_body", meshes);
        Assert.Contains("sunburst2_lettering", meshes);
        Assert.Contains("sunburst2_door_FL", meshes);
        Assert.Contains("sunburst2_fender_L", meshes);
        Assert.Contains("sunburst2_hood_sport", meshes);
        Assert.Contains("sunburst2_windshield", meshes);
        Assert.Contains("sunburst2_seat_FL", meshes);
        Assert.DoesNotContain("sunburst2_windshield_dmg", meshes);
        Assert.DoesNotContain("sunburst2_tailgate_wagon", meshes);
        Assert.DoesNotContain("mesh", meshes);
        Assert.True(BeamNGFactoryConfig.IsBodyOrChassisMesh("sunburst2_body"));
    }

    [Fact]
    public void FallbackFilter_DropsLeakedWagonRallyAndDamagedMeshes()
    {
        string[] leaked =
        [
            "sunburst2_rallylights_L",
            "sunburst2_roundlight_inner_lowhighbeam_R",
            "sunburst2_roof_scope",
            "sunburst2_roofscoop_int",
            "sunburst2_tailgate_wagon",
            "sunburst2_tailgate_glass",
            "sunburst2_quarterpanels_wagon",
            "sunburst2_roof_plain_wagon",
            "sunburst2_headliner_wagon",
            "sunburst2_interior_wagon",
            "sunburst2_body_cup_R",
            "sunburst2_fenderfalre_F",
            "sunburst2_windshield_dmg"
        ];
        foreach (var name in leaked)
            Assert.False(BeamNGStockFilter.KeepStockNode(name, sportTrim: true, sedan: true), name);

        Assert.True(BeamNGStockFilter.KeepStockNode("sunburst2_body", sportTrim: true, sedan: true));
        Assert.True(BeamNGStockFilter.KeepStockNode("sunburst2_hood_sport", sportTrim: true, sedan: true));
        Assert.True(BeamNGStockFilter.KeepStockNode("sunburst2_windshield", sportTrim: true, sedan: true));
        Assert.False(BeamNGStockFilter.KeepStockNode("sunburst2_fender_widebody_L", sportTrim: true, sedan: true));
    }

    [Fact]
    public void FactoryWhitelist_KeepsWidebodyMeshesTheNameFilterWouldDrop()
    {
        var factory = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sunburst2_body",
            "sunburst2_fender_widebody_L",
            "sunburst2_fender_widebody_R",
            "sunburst2_quarterpanels_widebody",
            "sunburst2_bumper_widebody_F",
            "sunburst2_bumper_widebody_R",
            "sunburst2_door_sheet_widebody_RL",
            "sunburst2_windshield_dmg"
        };
        for (var i = 0; i < 20; i++)
            factory.Add("sunburst2_trim_" + i);
        var cached = factory.Select(name => new CachedBeamNGPart { Name = name, Mesh = PrimitiveFactory.Box(0.2f, 0.2f, 0.2f) }).ToList();
        var kept = BeamNGStudioLoader.FilterShowroomParts(cached, factory, includeMechanical: false, sportTrim: true, sedan: true, out var useFactory);
        Assert.True(useFactory);
        var names = kept.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("sunburst2_fender_widebody_L", names);
        Assert.Contains("sunburst2_quarterpanels_widebody", names);
        Assert.Contains("sunburst2_bumper_widebody_F", names);
        Assert.Contains("sunburst2_door_sheet_widebody_RL", names);
        Assert.DoesNotContain("sunburst2_windshield_dmg", names);
    }

    [Fact]
    public void LoadStockCar_KeepsOnlyFactorySportSedanMeshes()
    {
        var zip = WriteFactoryZip();
        try
        {
            var car = new BeamNGVehicleZip
            {
                Id = "sunburst2",
                DisplayName = "Sunburst",
                ZipPath = zip,
                DaeEntry = "vehicles/sunburst2/sunburst2.dae"
            };
            var model = BeamNGStudioLoader.LoadStockCar(car, sportTrim: true, sedan: true, bodyClass: "SportSedan");
            var names = model.Objects.Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.Contains("sunburst2_body", names);
            Assert.Contains("sunburst2_hood_sport", names);
            Assert.Contains("sunburst2_fender_widebody_L", names);
            Assert.Contains("sunburst2_bumper_widebody_F", names);
            Assert.DoesNotContain("sunburst2_tailgate_wagon", names);
            Assert.DoesNotContain("sunburst2_roof_scope", names);
            Assert.DoesNotContain("sunburst2_rallylights_L", names);
            Assert.DoesNotContain("sunburst2_fenderfalre_F", names);
            Assert.DoesNotContain("sunburst2_windshield_dmg", names);
            Assert.Equal(4, model.WheelHubs.Count);
            Assert.Contains("factory config", model.Log);
        }
        finally
        {
            File.Delete(zip);
        }
    }

    [Fact]
    public void ShowroomWheel_HasTireRimRotorAndStaysCircularInTheArches()
    {
        var parts = BeamNGStudioLoader.BuildShowroomWheel(0.33f, 0.225f);
        Assert.Equal(5, parts.Count);
        var tire = parts.Single(p => p.Surface == "Rubber");
        Assert.InRange(tire.BaseColor.X, 0.07f, 0.09f);
        Assert.Equal(0.88f, tire.Roughness, 0.01f);
        Assert.Equal(0.00f, tire.Metallic, 0.01f);
        var rim = parts.Single(p => p.Name == "Rim");
        Assert.Equal(0.85f, rim.Metallic, 0.01f);
        Assert.Contains(parts, p => p.Name == "Barrel");
        Assert.Contains(parts, p => p.Name == "Brake disc");
        Assert.Contains(parts, p => p.Name == "Caliper");
        Assert.True(tire.Mesh.Faces.Count > 32 * 10);
        Assert.True(rim.Mesh.Faces.Count >= 10 * 6);
        AssertOutwardWheel(tire.Mesh, tire: true, sideSign: 1f);
        AssertOutwardWheel(rim.Mesh, tire: false, sideSign: 1f);
        Assert.True(rim.Mesh.Vertices.Count(v => v.Position.X > 0.225f * 0.28f) > 40);
        Assert.InRange(rim.BaseColor.X, 0.80f, 0.84f);
        Assert.Equal(0.22f, rim.Roughness, 0.01f);
        var barrel = parts.Single(p => p.Name == "Barrel");
        Assert.InRange(barrel.BaseColor.X, 0.13f, 0.16f);
        var rotor = parts.Single(p => p.Name == "Brake disc");
        Assert.InRange(rotor.BaseColor.X, 0.66f, 0.70f);
        var caliper = parts.Single(p => p.Name == "Caliper");
        Assert.InRange(caliper.BaseColor.X, 0.76f, 0.80f);
        Assert.True(caliper.BaseColor.Y < 0.14f);

        tire.Mesh.RecalculateBounds();
        Assert.InRange(tire.Mesh.Bounds.Size.X, 0.20f, 0.24f);
        Assert.InRange(tire.Mesh.Bounds.Size.Y, 0.64f, 0.70f);
        Assert.InRange(tire.Mesh.Bounds.Size.Z, 0.64f, 0.70f);
        Assert.True(MathF.Abs(tire.Mesh.Bounds.Size.Y - tire.Mesh.Bounds.Size.Z) < 0.02f);

        var project = MakeDonorCar();
        project.WheelHubs =
        [
            new WheelHubMark { Corner = "FL", X = 0.78f, Y = -1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "FR", X = -0.78f, Y = -1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "RL", X = 0.78f, Y = 1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "RR", X = -0.78f, Y = 1.35f, Z = 0.33f }
        ];
        BeamNGStudioLoader.MountMissingWheels(project);
        var tires = project.Objects.Where(o => o.Surface == "Rubber").ToList();
        Assert.Equal(4, tires.Count);
        var bodyHalf = project.Objects.Where(o => o.Name == "body").Max(o =>
        {
            o.Mesh.RecalculateBounds();
            return MathF.Max(MathF.Abs(o.Mesh.Bounds.Min.X), MathF.Abs(o.Mesh.Bounds.Max.X));
        });
        foreach (var wheel in tires)
        {
            wheel.Mesh.RecalculateBounds();
            var outer = MathF.Max(MathF.Abs(wheel.Mesh.Bounds.Min.X), MathF.Abs(wheel.Mesh.Bounds.Max.X));
            Assert.InRange(outer, bodyHalf - 0.02f, bodyHalf + 0.02f);
            Assert.InRange(wheel.Mesh.Bounds.Size.X, 0.23f, 0.26f);
            Assert.True(wheel.Mesh.Bounds.Min.Z >= -0.01f);
            Assert.True(MathF.Abs(wheel.Mesh.Bounds.Size.Y - wheel.Mesh.Bounds.Size.Z) < 0.03f);
        }
        var leftTrack = tires.Where(t => t.Mesh.Bounds.Center.X > 0f).Average(t => t.Mesh.Bounds.Center.X);
        var rightTrack = tires.Where(t => t.Mesh.Bounds.Center.X < 0f).Average(t => -t.Mesh.Bounds.Center.X);
        Assert.True(MathF.Abs(leftTrack - rightTrack) < 0.01f);
        Assert.Contains(tires, t => t.Mesh.Bounds.Center.Y < 0f);
        Assert.Contains(tires, t => t.Mesh.Bounds.Center.Y > 0f);
        foreach (var wheel in project.Objects.Where(o => o.FixtureId == "beamng_wheel" && o.Surface == "Rubber"))
        {
            var side = wheel.Mesh.Bounds.Center.X >= 0f ? 1f : -1f;
            AssertOutwardWheel(wheel.Mesh, tire: true, sideSign: side, center: wheel.Mesh.Bounds.Center);
        }
        foreach (var wheel in project.Objects.Where(o => o.FixtureId == "beamng_wheel" && o.Name.Contains("Chrome", StringComparison.OrdinalIgnoreCase)))
        {
            var side = wheel.Mesh.Bounds.Center.X >= 0f ? 1f : -1f;
            AssertOutwardWheel(wheel.Mesh, tire: false, sideSign: side, center: wheel.Mesh.Bounds.Center);
        }
    }

    private static void AssertOutwardWheel(BMS.Geometry.EditableMesh mesh, bool tire, float sideSign, Vector3? center = null)
    {
        mesh.RecalculateBounds();
        var origin = center ?? mesh.Bounds.Center;
        var outer = MathF.Max(mesh.Bounds.Size.Y, mesh.Bounds.Size.Z) * 0.5f;
        var halfWidth = mesh.Bounds.Size.X * 0.5f;
        var checkedFaces = 0;
        foreach (var face in mesh.Faces)
        {
            if (face.Indices.Count < 3) continue;
            var p0 = mesh.Vertices[face.Indices[0]].Position;
            var p1 = mesh.Vertices[face.Indices[1]].Position;
            var p2 = mesh.Vertices[face.Indices[2]].Position;
            var normal = Vector3.Cross(p1 - p0, p2 - p0);
            if (normal.LengthSquared() < 1e-12f) continue;
            var mid = Vector3.Zero;
            foreach (var index in face.Indices)
                mid += mesh.Vertices[index].Position;
            mid /= face.Indices.Count;
            var local = mid - origin;
            var radial = new Vector3(0f, local.Y, local.Z);
            var radius = radial.Length();
            if (radius < 1e-4f) continue;
            radial /= radius;
            if (tire)
            {
                Vector3 outward;
                if (radius > outer * 0.94f) outward = radial;
                else if (MathF.Abs(local.X) > halfWidth * 0.78f) outward = new Vector3(MathF.Sign(local.X), 0f, 0f);
                else if (radius < outer * 0.70f) outward = -radial;
                else continue;
                Assert.True(Vector3.Dot(Vector3.Normalize(normal), outward) > 0.15f, "Tire face winding points inward.");
            }
            else if (local.X * sideSign > halfWidth * 0.35f && MathF.Abs(normal.X) > MathF.Abs(Vector3.Dot(normal, radial)))
            {
                Assert.True(normal.X * sideSign > 0f, "Outer rim face winding points inward.");
            }
            checkedFaces++;
        }
        Assert.True(checkedFaces > 20);
    }

    [Fact]
    public void BeamNGMorph_UsesUniformScaleAndKeepsFactoryRideHeight()
    {
        var project = MakeDonorCar();
        foreach (var obj in project.Objects)
            obj.ClassificationReason = "Imported read-only from the local BeamNG.drive install.";
        project.WheelHubs =
        [
            new WheelHubMark { Corner = "FL", X = 0.78f, Y = -1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "FR", X = -0.78f, Y = -1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "RL", X = 0.78f, Y = 1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "RR", X = -0.78f, Y = 1.35f, Z = 0.33f }
        ];
        var body = project.Objects.First(o => o.Name == "body");
        foreach (var v in body.Mesh.Vertices)
            v.Position = new Vector3(v.Position.X, v.Position.Y, v.Position.Z + 0.15f);
        body.Mesh.RecalculateAll();
        BeamNGStudioLoader.MountMissingWheels(project, bodyClass: "SportSedan");

        var tires = project.Objects.Where(o => o.Surface == "Rubber").ToList();
        Assert.Equal(4, tires.Count);
        var left = tires.Where(t => t.Mesh.Bounds.Center.X > 0f).Select(t => t.Mesh.Bounds.Center.X).ToList();
        var right = tires.Where(t => t.Mesh.Bounds.Center.X < 0f).Select(t => -t.Mesh.Bounds.Center.X).ToList();
        Assert.True(MathF.Abs(left.Average() - right.Average()) < 0.01f);
        Assert.True(tires.Min(t => t.Mesh.Bounds.Min.Z) >= -0.01f);
        body.Mesh.RecalculateBounds();
        Assert.InRange(body.Mesh.Bounds.Min.Z, 0.12f, 0.22f);
        Assert.InRange(tires[0].Mesh.Bounds.Size.Z, 0.67f, 0.72f);

        var before = BodyBounds(project);
        var roofBefore = body.Mesh.Vertices.Max(v => v.Position.Z);
        BlueprintFfdMorph.Apply(project, new BlueprintMorphTarget
        {
            Length = before.Size.Y * 0.65f,
            Width = before.Size.X * 1.20f,
            Height = before.Size.Z,
            BodyClass = "SportSedan",
            PaintHex = "#1A4BA6",
            FrontAxleY = 0.22f,
            RearAxleY = 0.78f,
            WindshieldBaseY = 0.32f,
            RoofStartY = 0.42f,
            RoofEndY = 0.72f,
            WheelRadius = 0.33f
        });
        var after = BodyBounds(project);
        Assert.InRange(after.Size.Y / before.Size.Y, 0.98f, 1.02f);
        Assert.InRange(after.Size.X / before.Size.X, 0.96f, 1.04f);
        body.Mesh.RecalculateBounds();
        Assert.True(MathF.Abs(body.Mesh.Vertices.Max(v => v.Position.Z) - roofBefore) < 0.08f);
        foreach (var wheel in project.Objects.Where(o => o.Surface == "Rubber"))
        {
            wheel.Mesh.RecalculateBounds();
            Assert.True(MathF.Abs(wheel.Mesh.Bounds.Size.Y - wheel.Mesh.Bounds.Size.Z) < 0.04f);
        }
    }

    [Fact]
    public void Morph_ClampsLengthAndKeepsSportSedanProportions()
    {
        var project = MakeDonorCar();
        BeamNGStudioLoader.MountMissingWheels(project);
        var before = BodyBounds(project);
        var target = new BlueprintMorphTarget
        {
            Length = before.Size.Y * 0.65f,
            Width = before.Size.X,
            Height = before.Size.Z,
            BodyClass = "SportSedan",
            PaintHex = "#1A4BA6",
            FrontAxleY = 0.22f,
            RearAxleY = 0.78f,
            WindshieldBaseY = 0.32f,
            RoofStartY = 0.42f,
            RoofEndY = 0.72f,
            WheelRadius = 0.33f,
            RoofHeightRatio = 0.92f,
            HoodHeightRatio = 0.55f,
            TrunkHeightRatio = 0.62f
        };
        BlueprintFfdMorph.Apply(project, target);
        var after = BodyBounds(project);
        Assert.True(after.Size.Y >= before.Size.Y * 0.93f - 0.02f);
        Assert.True(after.Size.Y <= before.Size.Y * 1.07f + 0.02f);
        var ratio = after.Size.Y / MathF.Max(0.2f, after.Max.Z);
        Assert.InRange(ratio, 2.90f, 3.40f);

        var paint = project.Objects.First(o => o.Name == "body");
        Assert.Equal("#1A4BA6", paint.BaseColor);
        Assert.Equal(0.55f, paint.Metallic, 0.01f);
        Assert.Equal(0.18f, paint.Roughness, 0.01f);
        Assert.Equal(1f, paint.Clearcoat, 0.01f);

        var glass = project.Objects.First(o => o.Surface == "Glass");
        Assert.Equal(0.36f, glass.Opacity, 0.01f);

        foreach (var wheel in project.Objects.Where(o => o.Surface == "Rubber"))
        {
            wheel.Mesh.RecalculateBounds();
            Assert.True(MathF.Abs(wheel.Mesh.Bounds.Size.Y - wheel.Mesh.Bounds.Size.Z) < 0.04f);
        }

        var bounds = BlueprintFfdMorph.ClassLengthOverHeight("SportSedan");
        Assert.Equal(2.95f, bounds.Min);
        Assert.Equal(3.35f, bounds.Max);
        Assert.Equal((3.05f, 3.55f), BlueprintFfdMorph.ClassLengthOverHeight("Coupe"));
        Assert.Equal((2.50f, 2.95f), BlueprintFfdMorph.ClassLengthOverHeight("SUV"));
        Assert.Equal((2.75f, 3.45f), BlueprintFfdMorph.ClassLengthOverHeight("Pickup"));
        Assert.Equal((2.65f, 3.05f), BlueprintFfdMorph.ClassLengthOverHeight("Hatchback"));
    }

    [Fact]
    public void SurfacePresets_UseCharcoalTrimAndSmokedGlass()
    {
        var trim = new AssetPart { Surface = "Trim" };
        BeamNGSurface.ApplyPreset(trim);
        Assert.Equal(0x1A / 255f, trim.BaseColor.X, 0.001f);
        Assert.Equal(0x1C / 255f, trim.BaseColor.Y, 0.001f);
        Assert.Equal(0x20 / 255f, trim.BaseColor.Z, 0.001f);

        var glass = new AssetPart { Surface = "Glass" };
        BeamNGSurface.ApplyPreset(glass);
        Assert.Equal(0.36f, glass.Opacity, 0.01f);

        Assert.Equal("Trim", BeamNGSurface.Classify("sunburst2_grille"));
        Assert.Equal("Trim", BeamNGSurface.Classify("windshield_wiper"));
        Assert.Equal("Chrome", BeamNGSurface.Classify("headlight_L"));
        Assert.Equal("Taillight", BeamNGSurface.Classify("taillight_R"));
        Assert.Equal("Signal", BeamNGSurface.Classify("signal_FL"));
        Assert.Equal("Taillight", BeamNGSurface.Classify("sunburst2_taillightglass"));
        Assert.Equal("Glass", BeamNGSurface.Classify("headlightglass"));
        Assert.Equal("Glass", BeamNGSurface.Classify("etk800_glass-material"));
        Assert.Equal("Paint", BeamNGSurface.Classify("etk800-material"));
        Assert.Equal("Paint", BeamNGSurface.Classify("sunburst2_main-material"));
        Assert.Equal("Trim", BeamNGSurface.Classify("grille-material"));
        Assert.Equal("Trim", BeamNGSurface.Classify("glass_invisible-material"));
        Assert.Equal("Trim", BeamNGSurface.Classify("trim-material"));
        Assert.Equal("Interior", BeamNGSurface.Classify("roamer_interior-material"));
        Assert.Equal("Paint", BeamNGSurface.Classify("pickup-material"));
        Assert.Equal("Paint", BeamNGSurface.Classify("roamer_ext"));
        Assert.Equal("Paint", BeamNGSurface.Classify("roamer_main"));
        Assert.Equal("Paint", BeamNGSurface.Classify("roamer-material"));
        var tanJson = new Dictionary<string, BeamNGSurface.MaterialInfo>
        {
            ["pickup-material"] = new BeamNGSurface.MaterialInfo { Name = "pickup-material", Surface = "Trim", Translucent = false }
        };
        Assert.Equal("Paint", BeamNGSurface.Resolve("roamer_quarterpanel_R", "pickup-material", tanJson));
        Assert.False(BeamNGStockFilter.IsHubLocator("roamer_driveshaft"));
        Assert.False(BeamNGStockFilter.IsHubLocator("roamer_halfshaft_F"));
        Assert.False(BeamNGStockFilter.IsHubLocator("roamer_strut_F"));
        Assert.True(BeamNGStockFilter.IsHubLocator("etk800_hub_FL"));
        Assert.True(BeamNGStockFilter.IsHubLocator("roamer_brake_FL"));
    }

    [Fact]
    public void MountMissingWheels_ClampsBadSuvAxlesAndFlushesSedanTrack()
    {
        var suv = MakeDonorCar();
        suv.BodyClass = "SUV";
        suv.WheelHubs =
        [
            new WheelHubMark { Corner = "FL", X = 0.55f, Y = -0.15f, Z = 0.36f },
            new WheelHubMark { Corner = "FR", X = -0.55f, Y = -0.15f, Z = 0.36f },
            new WheelHubMark { Corner = "RL", X = 0.55f, Y = 1.35f, Z = 0.36f },
            new WheelHubMark { Corner = "RR", X = -0.55f, Y = 1.35f, Z = 0.36f }
        ];
        BeamNGStudioLoader.MountMissingWheels(suv, bodyClass: "SUV");
        var suvTires = suv.Objects.Where(o => o.Surface == "Rubber").ToList();
        Assert.Equal(4, suvTires.Count);
        var frontY = suvTires.Where(t => t.Mesh.Bounds.Center.Y < 0f).Average(t => t.Mesh.Bounds.Center.Y);
        Assert.InRange(frontY, -1.55f, -1.20f);
        Assert.InRange(suvTires[0].Mesh.Bounds.Size.Z, 0.78f, 0.84f);
        Assert.InRange(suvTires[0].Mesh.Bounds.Size.X, 0.26f, 0.29f);

        var sedan = MakeDonorCar();
        sedan.WheelHubs =
        [
            new WheelHubMark { Corner = "FL", X = 0.62f, Y = -1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "FR", X = -0.62f, Y = -1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "RL", X = 0.62f, Y = 1.35f, Z = 0.33f },
            new WheelHubMark { Corner = "RR", X = -0.62f, Y = 1.35f, Z = 0.33f }
        ];
        BeamNGStudioLoader.MountMissingWheels(sedan, bodyClass: "Sedan");
        var sedanTire = sedan.Objects.First(o => o.Surface == "Rubber");
        sedanTire.Mesh.RecalculateBounds();
        Assert.True(MathF.Abs(sedanTire.Mesh.Bounds.Center.X) > 0.74f);
    }

    [Fact]
    public void ColladaImport_SplitsBumperMaterialsAndSkipsInvisibleGlass()
    {
        var xml = """
            <COLLADA>
              <asset><up_axis>Z_UP</up_axis></asset>
              <library_geometries>
                <geometry id="bumper-mesh" name="sunburst2_bumper_widebody_F">
                  <mesh>
                    <source id="bumper-pos"><float_array id="bumper-pos-array" count="18">0 0 0 1 0 0 0 1 0 0 0 1 1 0 1 0 1 1</float_array></source>
                    <vertices id="bumper-vtx"><input semantic="POSITION" source="#bumper-pos"/></vertices>
                    <triangles material="grille-material" count="1"><input semantic="VERTEX" source="#bumper-vtx" offset="0"/><p>0 1 2</p></triangles>
                    <triangles material="sunburst2_main-material" count="1"><input semantic="VERTEX" source="#bumper-vtx" offset="0"/><p>3 4 5</p></triangles>
                    <triangles material="glass_invisible-material" count="1"><input semantic="VERTEX" source="#bumper-vtx" offset="0"/><p>0 1 2</p></triangles>
                  </mesh>
                </geometry>
              </library_geometries>
              <library_visual_scenes>
                <visual_scene id="Scene">
                  <node id="sunburst2_bumper_widebody_F" name="sunburst2_bumper_widebody_F">
                    <instance_geometry url="#bumper-mesh">
                      <bind_material>
                        <technique_common>
                          <instance_material symbol="grille-material" target="#grille-material"/>
                          <instance_material symbol="sunburst2_main-material" target="#sunburst2_main-material"/>
                          <instance_material symbol="glass_invisible-material" target="#glass_invisible-material"/>
                        </technique_common>
                      </bind_material>
                    </instance_geometry>
                  </node>
                </visual_scene>
              </library_visual_scenes>
            </COLLADA>
            """;
        var model = DaeImport.ImportXml(xml, "bumper.dae", new ImportOptions { AlignToBeamNG = false, UpAxis = UpAxisPreference.ZUp });
        var parts = model.Objects.Where(o => o.Mesh.Faces.Count > 0).ToList();
        Assert.Equal(2, parts.Count);
        Assert.Contains(parts, p => p.Material.Contains("grille", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parts, p => p.Material.Contains("sunburst2_main", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(parts, p => p.Material.Contains("glass_invisible", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Trim", BeamNGSurface.Resolve("sunburst2_bumper_widebody_F", parts.First(p => p.Material.Contains("grille")).Material, new Dictionary<string, BeamNGSurface.MaterialInfo>()));
        Assert.Equal("Paint", BeamNGSurface.Resolve("sunburst2_bumper_widebody_F", parts.First(p => p.Material.Contains("sunburst2_main")).Material, new Dictionary<string, BeamNGSurface.MaterialInfo>()));
    }

    [Fact]
    public void FactoryConfig_PicksSedanAndLuxurySuvWithoutWagonsOrOffroad()
    {
        Assert.Equal("846x_ttsport_plus_DCT.pc", BeamNGFactoryConfig.PickConfigName(
            ["854_wagon.pc", "856_touring.pc", "846_340_M.pc", "846x_ttsport_plus_DCT.pc", "844_base.pc"],
            "854_wagon",
            sportTrim: false,
            bodyClass: "Sedan"));
        Assert.Equal("4wd_facelift.pc", BeamNGFactoryConfig.PickConfigName(
            ["offroad.pc", "bullbar.pc", "v8_4wd_lxt.pc", "4wd_lxt_facelift.pc", "4wd_facelift.pc", "roofrack.pc", "sheriff.pc"],
            "offroad",
            sportTrim: false,
            bodyClass: "SUV"));
        Assert.Equal(("Sedan", "etk800"), BlueprintMorphAnalyzer.HintFromFile("alpina_b5_2018.jpg"));
        Assert.Equal(("Sedan", "etk800"), BlueprintMorphAnalyzer.HintFromFile("bmw_m5_cs_2021.jpg"));
        Assert.Equal(("SUV", "roamer"), BlueprintMorphAnalyzer.HintFromFile("infiniti_qx60_2016.jpg"));
        Assert.Equal(("SportSedan", "sunburst2"), BlueprintMorphAnalyzer.HintFromFile("subaru_wrx_sti.jpg"));
    }

    private static BmsProject MakeDonorCar()
    {
        var project = new BmsProject();
        var body = PrimitiveFactory.Box(1.80f, 4.60f, 1.46f);
        project.Objects.Add(new SceneObject
        {
            Name = "body",
            Mesh = body,
            Surface = "Paint",
            Category = ComponentCategory.BodyShell,
            BaseColor = "#88AACC"
        });
        var glass = PrimitiveFactory.Box(1.40f, 1.20f, 0.40f);
        foreach (var v in glass.Vertices)
            v.Position = new Vector3(v.Position.X, v.Position.Y, v.Position.Z + 0.90f);
        glass.RecalculateAll();
        project.Objects.Add(new SceneObject
        {
            Name = "windshield",
            Mesh = glass,
            Surface = "Glass",
            Category = ComponentCategory.Window,
            Opacity = 0.36f
        });
        return project;
    }

    private static Aabb BodyBounds(BmsProject project)
    {
        var box = Aabb.Empty;
        foreach (var obj in project.Objects.Where(o => o.Category != ComponentCategory.Wheel))
        {
            obj.Mesh.RecalculateBounds();
            box = Aabb.Union(box, obj.Mesh.Bounds);
        }
        return box;
    }

    private static string WriteFactoryZip()
    {
        var path = Path.Combine(Path.GetTempPath(), "sunburst2-factory-" + Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var extra = Enumerable.Range(1, 16).Select(i => "sunburst2_trim_" + i).ToArray();
        var pcParts = string.Join(",\n", extra.Select((name, i) => "                \"trim_" + (i + 1) + "\": \"" + name + "\""));
        Write(zip, "vehicles/sunburst2/sport_RS_M.pc", """
            {
              "parts": {
                "body": "sunburst_body_sedan",
                "hood": "sunburst_hood_sport",
                "door_L": "sunburst_door_L",
                "door_R": "sunburst_door_R",
                "fender_L": "sunburst_fender_L",
                "fender_R": "sunburst_fender_R",
                "bumper_F": "sunburst_bumper_F",
                "bumper_R": "sunburst_bumper_R",
                "glass": "sunburst_glass",
                "interior": "sunburst_interior",
                "trunk": "sunburst_trunk",
                "grille": "sunburst_grille",
                "fender_wide_L": "sunburst_fender_wide_L",
                "bumper_wide_F": "sunburst_bumper_wide_F",
            """ + "\n" + pcParts + """
            
              }
            }
            """);
        Write(zip, "vehicles/sunburst2/wagon.pc", """{ "parts": { "body": "sunburst_body_wagon" } }""");
        var extraFlex = string.Join("\n", extra.Select(name =>
            "              \"" + name + "\": {\n                \"flexbodies\": [\n                  [\"" + name + "\", [\"sunburst2\"]]\n                ]\n              }"));
        Write(zip, "vehicles/sunburst2/sunburst2_body.jbeam", """
            {
              "sunburst_body_sedan": {
                "slotType": "sunburst2_body"
                "flexbodies": [
                  ["mesh", "[group]:", "nonFlexMaterials"]
                  ["sunburst2_body", ["sunburst2_body"]]
                  ["sunburst2_lettering", ["sunburst2_body"]]
                ]
              }
              "sunburst_hood_sport": {
                "flexbodies": [
                  ["sunburst2_hood_sport", ["sunburst2"]]
                ]
              }
              "sunburst_door_L": {
                "flexbodies": [
                  ["sunburst2_door_L", ["sunburst2"]]
                ]
              }
              "sunburst_door_R": {
                "flexbodies": [
                  ["sunburst2_door_R", ["sunburst2"]]
                ]
              }
              "sunburst_fender_L": {
                "flexbodies": [
                  ["sunburst2_fender_L", ["sunburst2"]]
                ]
              }
              "sunburst_fender_R": {
                "flexbodies": [
                  ["sunburst2_fender_R", ["sunburst2"]]
                ]
              }
              "sunburst_bumper_F": {
                "flexbodies": [
                  ["sunburst2_bumper_F", ["sunburst2"]]
                ]
              }
              "sunburst_bumper_R": {
                "flexbodies": [
                  ["sunburst2_bumper_R", ["sunburst2"]]
                ]
              }
              "sunburst_glass": {
                "flexbodies": [
                  ["sunburst2_windshield", ["sunburst2"]]
                ]
              }
              "sunburst_interior": {
                "flexbodies": [
                  ["sunburst2_interior", ["sunburst2"]]
                ]
              }
              "sunburst_trunk": {
                "flexbodies": [
                  ["sunburst2_trunk", ["sunburst2"]]
                ]
              }
              "sunburst_grille": {
                "flexbodies": [
                  ["sunburst2_grille", ["sunburst2"]]
                ]
              }
              "sunburst_fender_wide_L": {
                "flexbodies": [
                  ["sunburst2_fender_widebody_L", ["sunburst2"]]
                ]
              }
              "sunburst_bumper_wide_F": {
                "flexbodies": [
                  ["sunburst2_bumper_widebody_F", ["sunburst2"]]
                ]
              }
            """ + "\n" + extraFlex + """
            
              "sunburst_body_wagon": {
                "flexbodies": [
                  ["sunburst2_tailgate_wagon", ["sunburst2"]]
                  ["sunburst2_roof_scope", ["sunburst2"]]
                ]
              }
            }
            """);
        Write(zip, "vehicles/sunburst2/sunburst2.dae", BuildDae());
        return path;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, Encoding.UTF8);
        writer.Write(text);
    }

    private static string BuildDae()
    {
        var nodes = new (string Name, float X, float Y, float Z, float Sx, float Sy, float Sz)[]
        {
            ("sunburst2_body", 0f, 0f, 0.2f, 1.8f, 4.5f, 1.2f),
            ("sunburst2_hood_sport", 0f, -1.5f, 0.7f, 1.4f, 1.0f, 0.1f),
            ("sunburst2_door_L", 0.85f, 0f, 0.4f, 0.08f, 1.0f, 0.8f),
            ("sunburst2_door_R", -0.85f, 0f, 0.4f, 0.08f, 1.0f, 0.8f),
            ("sunburst2_fender_L", 0.88f, -1.3f, 0.3f, 0.08f, 0.7f, 0.5f),
            ("sunburst2_fender_R", -0.88f, -1.3f, 0.3f, 0.08f, 0.7f, 0.5f),
            ("sunburst2_bumper_F", 0f, -2.2f, 0.25f, 1.6f, 0.2f, 0.3f),
            ("sunburst2_bumper_R", 0f, 2.2f, 0.25f, 1.6f, 0.2f, 0.3f),
            ("sunburst2_windshield", 0f, -0.6f, 0.9f, 1.3f, 0.6f, 0.4f),
            ("sunburst2_interior", 0f, 0.1f, 0.5f, 1.2f, 1.6f, 0.6f),
            ("sunburst2_trunk", 0f, 1.8f, 0.7f, 1.3f, 0.6f, 0.1f),
            ("sunburst2_grille", 0f, -2.15f, 0.4f, 0.8f, 0.08f, 0.25f),
            ("sunburst2_fender_widebody_L", 0.92f, -1.3f, 0.32f, 0.08f, 0.7f, 0.45f),
            ("sunburst2_bumper_widebody_F", 0f, -2.25f, 0.28f, 1.7f, 0.18f, 0.28f),
            ("sunburst2_lettering", 0f, -2.0f, 0.55f, 0.4f, 0.04f, 0.08f),
            ("sunburst2_trim_1", 0.2f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_2", 0.3f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_3", 0.4f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_4", 0.5f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_5", -0.2f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_6", -0.3f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_7", -0.4f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_8", -0.5f, 0.2f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_9", 0.2f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_10", 0.3f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_11", 0.4f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_12", 0.5f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_13", -0.2f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_14", -0.3f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_15", -0.4f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_trim_16", -0.5f, 0.4f, 0.6f, 0.1f, 0.1f, 0.1f),
            ("sunburst2_tailgate_wagon", 0f, 2.3f, 0.8f, 1.4f, 0.1f, 0.7f),
            ("sunburst2_roof_scope", 0f, 0.2f, 1.45f, 0.3f, 0.4f, 0.12f),
            ("sunburst2_rallylights_L", 0.4f, -2.0f, 0.45f, 0.12f, 0.12f, 0.12f),
            ("sunburst2_fenderfalre_F", 0.95f, -1.3f, 0.35f, 0.1f, 0.6f, 0.2f),
            ("sunburst2_windshield_dmg", 0f, -0.6f, 0.9f, 1.3f, 0.6f, 0.4f),
            ("sunburst2_hub_FL", 0.76f, -1.35f, 0.33f, 0.08f, 0.08f, 0.08f),
            ("sunburst2_hub_FR", -0.76f, -1.35f, 0.33f, 0.08f, 0.08f, 0.08f),
            ("sunburst2_hub_RL", 0.76f, 1.35f, 0.33f, 0.08f, 0.08f, 0.08f),
            ("sunburst2_hub_RR", -0.76f, 1.35f, 0.33f, 0.08f, 0.08f, 0.08f)
        };

        var sb = new StringBuilder();
        sb.AppendLine("""<?xml version="1.0"?>""");
        sb.AppendLine("""<COLLADA xmlns="http://www.collada.org/2005/11/COLLADASchema" version="1.4.1">""");
        sb.AppendLine("<asset><up_axis>Z_UP</up_axis></asset>");
        sb.AppendLine("<library_geometries>");
        foreach (var node in nodes)
            AppendGeometry(sb, node.Name, node.Sx, node.Sy, node.Sz);
        sb.AppendLine("</library_geometries>");
        sb.AppendLine("<library_visual_scenes><visual_scene id=\"Scene\">");
        foreach (var node in nodes)
        {
            sb.Append("<node id=\"").Append(node.Name).Append("\" name=\"").Append(node.Name).Append("\">");
            sb.Append("<matrix>1 0 0 ").Append(node.X.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" 0 1 0 ").Append(node.Y.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" 0 0 1 ").Append(node.Z.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" 0 0 0 1</matrix>");
            sb.Append("<instance_geometry url=\"#").Append(node.Name).Append("-geom\"/></node>");
        }
        sb.AppendLine("</visual_scene></library_visual_scenes>");
        sb.AppendLine("<scene><instance_visual_scene url=\"#Scene\"/></scene></COLLADA>");
        return sb.ToString();
    }

    private static void AppendGeometry(StringBuilder sb, string name, float sx, float sy, float sz)
    {
        var hx = sx * 0.5f;
        var hy = sy * 0.5f;
        var hz = sz * 0.5f;
        var pts = new[]
        {
            -hx, -hy, -hz, hx, -hy, -hz, hx, hy, -hz, -hx, hy, -hz,
            -hx, -hy, hz, hx, -hy, hz, hx, hy, hz, -hx, hy, hz
        };
        sb.Append("<geometry id=\"").Append(name).Append("-geom\" name=\"").Append(name).Append("\"><mesh>");
        sb.Append("<source id=\"").Append(name).Append("-pos\"><float_array id=\"").Append(name).Append("-arr\" count=\"24\">");
        sb.Append(string.Join(" ", pts.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        sb.Append("</float_array><technique_common><accessor source=\"#").Append(name).Append("-arr\" count=\"8\" stride=\"3\">");
        sb.Append("<param name=\"X\" type=\"float\"/><param name=\"Y\" type=\"float\"/><param name=\"Z\" type=\"float\"/>");
        sb.Append("</accessor></technique_common></source>");
        sb.Append("<vertices id=\"").Append(name).Append("-vtx\"><input semantic=\"POSITION\" source=\"#").Append(name).Append("-pos\"/></vertices>");
        sb.Append("<triangles count=\"12\"><input semantic=\"VERTEX\" source=\"#").Append(name).Append("-vtx\" offset=\"0\"/><p>");
        sb.Append("0 1 2 0 2 3 4 6 5 4 7 6 0 4 5 0 5 1 1 5 6 1 6 2 2 6 7 2 7 3 3 7 4 3 4 0");
        sb.Append("</p></triangles></mesh></geometry>");
    }
}
