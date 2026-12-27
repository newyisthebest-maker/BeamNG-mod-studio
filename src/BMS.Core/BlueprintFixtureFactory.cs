// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Blueprint;
using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>
/// Builds car-specific fixtures from blueprint measurements and snaps them onto the molded hull.
/// </summary>
public static class BlueprintFixtureFactory
{
    public static void Attach(BmsProject project, BlueprintHullResult hull)
    {
        var skin = CombineSkin(hull);
        if (skin.Faces.Count == 0) return;
        var surface = new HullSurface(skin);
        var specs = BlueprintFixtureDetector.Detect(hull.Views);
        foreach (var spec in specs)
        {
            foreach (var part in BuildParts(spec, hull, surface))
                project.Objects.Add(part);
        }
        if (specs.Any(s => s.Kind == "exhaust"))
            project.Objects.Add(Diffuser(hull.Views, surface));
    }

    private static List<SceneObject> BuildParts(BlueprintFixtureSpec spec, BlueprintHullResult hull, HullSurface surface)
    {
        var views = hull.Views;
        var paint = hull.Detail.PaintHex;
        return spec.Kind switch
        {
            "grille" => Grille(spec, views, surface),
            "headlight" => Lamp(spec, views, surface, rear: false),
            "taillight" => Lamp(spec, views, surface, rear: true),
            "fog" => Fog(spec, views, surface),
            "intake" => Intake(spec, views, surface),
            "splitter" => Splitter(spec, views, surface),
            "scoop" => Scoop(spec, views, surface, paint),
            "hood-vent" => HoodVent(spec, views, surface),
            "badge" => Badge(spec, views, surface),
            "mirror" => Mirror(spec, views, surface, paint),
            "handle" => Handle(spec, views, surface),
            "fender-vent" => FenderVent(spec, views, surface),
            "roof-rail" => RoofRail(spec, views, surface),
            "wing" => Wing(spec, views, surface, paint),
            "lip" => Lip(spec, views, surface, paint),
            "exhaust" => Exhaust(spec, views, surface),
            "plate" => Plate(spec, views, surface),
            _ => []
        };
    }

    private static List<SceneObject> Grille(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var box = FrontBox(spec, views, surface);
        box.HalfHeight = Math.Min(box.HalfHeight, box.HalfWidth * (spec.Style == "twin-kidney" ? 1.15f : 0.62f));
        var frame = spec.Finish == "gold" ? "#C4A46A" : spec.Finish == "chrome" ? "#D5DCE4" : "#1A1C1E";
        var frameSurface = spec.Finish is "gold" or "chrome" ? "Chrome" : "Trim";
        var outline = spec.Style == "twin-kidney" ? KidneyOutline() : spec.Style == "double-arch" ? ArchOutline() : HexOutline();
        var parts = new List<SceneObject>();
        var shell = PolyFrame(box, outline, 0.012f, 0.006f, 0.86f);
        Seat(shell, box, 0.006f);
        parts.Add(Obj(spec, "Grille frame " + spec.Side, shell, ComponentCategory.Radiator, frameSurface, frame, 0.86f, 0.22f, 0.36f));

        var back = PolyPlate(box, ScaleOutline(outline, 0.84f), 0.004f, 0.001f);
        Seat(back, box, 0.002f);
        parts.Add(Obj(spec, "Grille pocket " + spec.Side, back, ComponentCategory.Radiator, "Trim", "#0B0C0E", 0.06f, 0.62f, 0.02f));

        var vertical = spec.Style == "twin-kidney";
        var slats = vertical ? 11 : 7;
        var mesh = SlatBars(Inset(box, 0.70f), slats, vertical);
        Seat(mesh, box, 0.004f);
        var slatHex = "#1C2024";
        parts.Add(Obj(spec, "Grille mesh " + spec.Side, mesh, ComponentCategory.Radiator, "Trim", slatHex, 0.45f, 0.36f, 0.16f));
        if (spec.Style == "double-arch")
        {
            var divider = new EditableMesh();
            AddBox(divider, box.Center + box.Outward * 0.004f, box.AxisX * 0.006f, box.Outward * 0.003f, box.AxisZ * (box.HalfHeight * 0.72f));
            Seat(divider, box, 0.005f);
            parts.Add(Obj(spec, "Grille arch divider", divider, ComponentCategory.Radiator, "Chrome", frame, 0.86f, 0.22f, 0.36f));
        }
        return parts;
    }

    private static List<SceneObject> Lamp(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface, bool rear)
    {
        var box = rear ? RearBox(spec, views, surface) : FrontBox(spec, views, surface);
        var outwardSign = spec.Side.StartsWith('R') ? -1f : 1f;
        if (!rear)
        {
            box.HalfWidth = Math.Clamp(box.HalfWidth, 0.11f, 0.20f);
            box.HalfHeight = Math.Clamp(box.HalfHeight * 0.72f, 0.045f, 0.075f);
        }
        else
        {
            box.HalfWidth = Math.Clamp(box.HalfWidth, 0.08f, 0.16f);
            box.HalfHeight = Math.Clamp(box.HalfHeight * 0.8f, 0.04f, 0.07f);
        }
        var outline = LampOutline(outwardSign, rear);
        var housing = PolyFrame(box, outline, 0.010f, 0.004f, 0.88f);
        Seat(housing, box, 0.005f);
        var reflector = PolyPlate(box, ScaleOutline(outline, 0.84f), 0.004f, 0.001f);
        Seat(reflector, box, 0.002f);
        var lens = PolyPlate(box, ScaleOutline(outline, 0.90f), 0.003f, 0.004f);
        Seat(lens, box, 0.008f);
        var kind = rear ? "Taillight" : "Headlight";
        var category = rear ? ComponentCategory.Taillight : ComponentCategory.Headlight;
        var parts = new List<SceneObject>
        {
            Obj(spec, kind + " housing " + spec.Side, housing, category, "Trim", "#1A1E22", 0.55f, 0.32f, 0.22f),
            Obj(spec, kind + " reflector " + spec.Side, reflector, category, "Trim", rear ? "#4A1216" : "#2C333A", 0.45f, 0.28f, 0.18f),
            Obj(spec, kind + " lens " + spec.Side, lens, category, rear ? "Emissive" : "Glass", rear ? "#C41620" : "#F2F6F8", 0.02f, 0.04f, 0.95f, rear ? 1f : 0.72f)
        };
        if (!rear)
        {
            foreach (var px in new[] { -0.28f, 0.22f })
            {
                var projector = Projector(box, px, 0.02f, Math.Min(box.HalfWidth, box.HalfHeight) * 0.42f);
                Seat(projector, box, 0.007f);
                parts.Add(Obj(spec, "Headlight projector " + spec.Side, projector, category, "Chrome", "#E8EEF2", 0.85f, 0.12f, 0.45f));
            }
            var drl = DrlSignature(box, outwardSign);
            Seat(drl, box, 0.010f);
            parts.Add(Obj(spec, "Headlight DRL " + spec.Side, drl, category, "Emissive", "#FFFFFF", 0.0f, 0.08f, 0.5f));
        }
        else
        {
            var drl = DrlSignature(box, outwardSign);
            Seat(drl, box, 0.009f);
            parts.Add(Obj(spec, "Taillight DRL " + spec.Side, drl, category, "Emissive", "#FF3A32", 0.0f, 0.12f, 0.3f));
        }
        return parts;
    }

    private static List<SceneObject> Fog(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var box = FrontBox(spec, views, surface);
        box.HalfWidth = Math.Clamp(box.HalfWidth, 0.028f, 0.048f);
        box.HalfHeight = Math.Clamp(box.HalfHeight * 0.55f, 0.014f, 0.024f);
        var outline = RectOutline(0.15f);
        var bezel = PolyFrame(box, outline, 0.006f, 0.003f, 0.78f);
        Seat(bezel, box, 0.004f);
        var lens = PolyPlate(box, ScaleOutline(outline, 0.72f), 0.003f, 0.003f);
        Seat(lens, box, 0.006f);
        return
        [
            Obj(spec, "Fog bezel " + spec.Side, bezel, ComponentCategory.Headlight, "Trim", "#1C1E22", 0.25f, 0.4f, 0.1f),
            Obj(spec, "Fog lens " + spec.Side, lens, ComponentCategory.Headlight, "Glass", "#E7EEF2", 0.04f, 0.06f, 0.7f, 0.58f)
        ];
    }

    private static List<SceneObject> Intake(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var box = FrontBox(spec, views, surface);
        if (spec.Side == "C")
        {
            box.HalfWidth = Math.Max(box.HalfWidth, 0.16f);
            box.HalfHeight = Math.Clamp(box.HalfHeight, 0.028f, 0.05f);
        }
        else
        {
            box.HalfWidth = Math.Clamp(box.HalfWidth, 0.05f, 0.09f);
            box.HalfHeight = Math.Clamp(box.HalfHeight, 0.03f, 0.055f);
        }
        var outline = TrapezoidOutline(spec.Side == "C" ? 0.08f : 0.16f);
        var rim = PolyFrame(box, outline, 0.008f, 0.003f, 0.88f);
        Seat(rim, box, 0.004f);
        var pocket = SlatBars(Inset(box, 0.78f), 4, vertical: false);
        Seat(pocket, box, 0.003f);
        return
        [
            Obj(spec, "Intake frame " + spec.Side, rim, ComponentCategory.Bumper, "Trim", "#121416", 0.12f, 0.5f, 0.06f),
            Obj(spec, "Intake " + spec.Side, pocket, ComponentCategory.Bumper, "Trim", "#1A1C1E", 0.08f, 0.58f, 0.04f)
        ];
    }

    private static List<SceneObject> Splitter(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var box = FrontBox(spec, views, surface);
        box.HalfHeight = Math.Max(0.012f, box.HalfHeight * 0.45f);
        var lip = RoundedPlate(box, 0.03f, 0.01f);
        Conform(lip, surface, 0.004f, box);
        return [Obj(spec, "Front splitter", lip, ComponentCategory.Bumper, "Trim", "#16181C", 0.12f, 0.5f, 0.08f)];
    }

    private static List<SceneObject> Scoop(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface, string paint)
    {
        var hit = spec.View == "side"
            ? surface.Roof(0f, -views.Length * 0.5f + spec.CenterU * views.Length)
            : TopHit(spec, views, surface);
        var length = spec.View == "side" ? Math.Max(0.10f, spec.Width * views.Length) : Math.Max(0.08f, spec.Width * views.Length);
        var width = spec.View == "side" ? Math.Max(0.08f, views.Width * 0.16f) : Math.Max(0.08f, spec.Height * views.Width);
        var mesh = ScoopMesh(hit.Point, hit.Normal, Math.Max(length, 0.32f), Math.Max(width, 0.22f));
        SnapMount(mesh, surface, 0.004f);
        var n = hit.Normal.LengthSquared() > 1e-6f ? Vector3.Normalize(hit.Normal) : Vector3.UnitZ;
        var mouth = ScoopMouth(hit.Point, n, Math.Max(width, 0.22f) * 0.62f);
        SnapMount(mouth, surface, 0.048f);
        return
        [
            Obj(spec, "Hood scoop", mesh, ComponentCategory.Hood, "Paint", paint, 0.18f, 0.28f, 0.9f),
            Obj(spec, "Hood scoop mouth", mouth, ComponentCategory.Hood, "Trim", "#101214", 0.1f, 0.5f, 0.05f)
        ];
    }

    private static List<SceneObject> HoodVent(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var hit = TopHit(spec, views, surface);
        var parts = new List<SceneObject>();
        foreach (var sign in new[] { -1f, 1f })
        {
            var origin = hit.Point + new Vector3(sign * views.Width * 0.12f, 0f, 0.006f);
            var vent = HoodVentMesh(origin, 0.055f, 0.11f);
            SnapMount(vent, surface, 0.003f);
            parts.Add(Obj(spec, sign < 0 ? "Hood vent R" : "Hood vent L", vent, ComponentCategory.Hood, "Trim", "#15171A", 0.2f, 0.45f, 0.1f));
        }
        return parts;
    }

    private static List<SceneObject> Badge(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var box = spec.View == "rear" ? RearBox(spec, views, surface) : FrontBox(spec, views, surface);
        box.HalfWidth = Math.Clamp(box.HalfWidth, 0.018f, 0.045f);
        box.HalfHeight = Math.Clamp(box.HalfHeight, 0.018f, 0.045f);
        var disc = Disc(box, 0.008f);
        Seat(disc, box, 0.008f);
        return [Obj(spec, spec.View == "rear" ? "Rear badge" : "Front badge", disc, ComponentCategory.Unclassified, "Chrome", "#E4E8EE", 0.9f, 0.18f, 0.4f)];
    }

    private static List<SceneObject> Mirror(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface, string paint)
    {
        var sign = spec.Side.StartsWith('R') ? -1f : 1f;
        var y = -views.Length * 0.5f + spec.CenterU * views.Length;
        var z = (1f - spec.CenterV) * views.Height;
        var flank = surface.Flank(sign, y, z);
        var outward = new Vector3(sign, 0f, 0f);
        var stalk = BoxMesh(flank.Point + outward * 0.028f, new Vector3(0.028f, 0.012f, 0.010f));
        var housing = MirrorHousing(flank.Point + outward * 0.078f, sign);
        SnapMount(stalk, surface, 0.002f);
        return
        [
            Obj(spec, "Mirror stalk " + spec.Side, stalk, ComponentCategory.Mirror, "Paint", paint, 0.16f, 0.3f, 0.85f),
            Obj(spec, "Mirror " + spec.Side, housing, ComponentCategory.Mirror, "Paint", paint, 0.16f, 0.28f, 0.9f)
        ];
    }

    private static List<SceneObject> Handle(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var sign = spec.Side.StartsWith('R') ? -1f : 1f;
        var y = -views.Length * 0.5f + spec.CenterU * views.Length;
        var z = (1f - spec.CenterV) * views.Height;
        var flank = surface.Flank(sign, y, z);
        var handle = BoxMesh(flank.Point + new Vector3(sign, 0f, 0f) * 0.006f, new Vector3(0.008f, 0.048f, 0.008f));
        Conform(handle, surface, 0.006f, new Vector3(sign, 0f, 0f), flank.Point);
        return [Obj(spec, "Door handle " + spec.Side, handle, ComponentCategory.Door, "Chrome", "#C9D0D6", 0.82f, 0.24f, 0.3f)];
    }

    private static List<SceneObject> FenderVent(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var sign = spec.Side.StartsWith('R') ? -1f : 1f;
        var y = -views.Length * 0.5f + spec.CenterU * views.Length;
        var z = (1f - spec.CenterV) * views.Height;
        var flank = surface.Flank(sign, y, z);
        var vent = SlatBox(flank.Point + new Vector3(sign, 0f, 0f) * 0.004f, new Vector3(sign, 0f, 0f), 0.012f, 0.05f, 0.07f);
        Conform(vent, surface, 0.004f, new Vector3(sign, 0f, 0f), flank.Point);
        return [Obj(spec, "Fender vent " + spec.Side, vent, ComponentCategory.Fender, "Trim", "#141618", 0.15f, 0.5f, 0.06f)];
    }

    private static List<SceneObject> RoofRail(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var sign = spec.Side.StartsWith('R') ? -1f : 1f;
        var mesh = new EditableMesh();
        var y0 = -views.Length * 0.5f + spec.U0 * views.Length;
        var y1 = -views.Length * 0.5f + spec.U1 * views.Length;
        const int steps = 10;
        var prevL = -1;
        var prevR = -1;
        for (var i = 0; i <= steps; i++)
        {
            var y = y0 + (y1 - y0) * i / steps;
            var x = sign * views.Width * 0.28f;
            var hit = surface.Roof(x, y);
            var p = hit.Point + hit.Normal * 0.018f;
            var a = mesh.AddVertex(p + new Vector3(sign * 0.012f, 0f, 0f));
            var b = mesh.AddVertex(p - new Vector3(sign * 0.012f, 0f, 0.0f) + hit.Normal * 0.012f);
            if (prevL >= 0)
            {
                mesh.AddFace(prevL, a, b, prevR);
            }
            prevL = a;
            prevR = b;
        }
        mesh.RecalculateAll();
        return [Obj(spec, "Roof rail " + spec.Side, mesh, ComponentCategory.Unclassified, "Trim", "#1A1C1F", 0.25f, 0.4f, 0.12f)];
    }

    private static List<SceneObject> Wing(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface, string paint)
    {
        // The hull already follows the side silhouette, including a tall wing.
        // Seat the crisp blade on that molded top, with posts down to the deck ahead of it.
        var deckY = views.Length * 0.32f;
        var wingY = views.Length * 0.5f - Math.Max(0.04f, spec.Width * views.Length * 0.35f);
        wingY = Math.Clamp(wingY, views.Length * 0.40f, views.Length * 0.48f);
        var deck = surface.Roof(0f, deckY);
        var molded = surface.Roof(0f, wingY);
        var measuredTop = (1f - spec.V0) * views.Height;
        var bladeZ = Math.Max(molded.Point.Z + 0.012f, Math.Min(measuredTop, deck.Point.Z + 0.30f));
        var halfSpan = views.Width * 0.38f;
        var blade = BoxMesh(new Vector3(0f, wingY, bladeZ), new Vector3(halfSpan, 0.048f, 0.012f));
        var parts = new List<SceneObject>
        {
            Obj(spec, "Rear wing", blade, ComponentCategory.Wing, "Paint", paint, 0.16f, 0.28f, 0.92f)
        };
        foreach (var sign in new[] { -1f, 1f })
        {
            var foot = surface.Roof(sign * views.Width * 0.18f, deckY);
            var postTop = bladeZ - 0.008f;
            var postH = Math.Max(0.06f, postTop - foot.Point.Z);
            var post = BoxMesh(new Vector3(foot.Point.X, wingY - 0.01f, foot.Point.Z + postH * 0.5f), new Vector3(0.014f, 0.020f, postH * 0.5f));
            parts.Add(Obj(spec, sign < 0 ? "Wing post R" : "Wing post L", post, ComponentCategory.Wing, "Trim", "#1A1C1F", 0.2f, 0.4f, 0.1f));
            var plate = BoxMesh(new Vector3(sign * (halfSpan + 0.006f), wingY, bladeZ - 0.01f), new Vector3(0.008f, 0.062f, 0.055f));
            parts.Add(Obj(spec, sign < 0 ? "Wing endplate R" : "Wing endplate L", plate, ComponentCategory.Wing, "Paint", paint, 0.16f, 0.28f, 0.88f));
        }
        return parts;
    }

    private static List<SceneObject> Lip(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface, string paint)
    {
        var y = views.Length * 0.46f;
        var deck = surface.Roof(0f, y);
        var lip = BoxMesh(deck.Point + new Vector3(0f, 0.01f, 0.012f), new Vector3(views.Width * 0.28f, 0.035f, 0.01f));
        Conform(lip, surface, 0.008f, Vector3.UnitZ, deck.Point);
        return [Obj(spec, "Lip spoiler", lip, ComponentCategory.Wing, "Paint", paint, 0.16f, 0.3f, 0.88f)];
    }

    private static List<SceneObject> Exhaust(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var x = (0.5f - spec.CenterU) * views.Width;
        var z = Math.Clamp((1f - spec.CenterV) * views.Height, 0.16f, views.WheelRadius * 0.95f);
        var hit = surface.Nose(x, z, front: false);
        hit = PullToFascia(surface, hit, x, z, front: false);
        // Seat the tip on the bumper at this station. The global rear extreme can be a wing, which leaves the tip floating.
        if (hit.Point.Y < views.Length * 0.28f || hit.Normal.Y < 0.20f) return [];
        var outward = hit.Normal.Y > 0.25f ? Vector3.Normalize(hit.Normal) : Vector3.UnitY;
        var seat = hit.Point + outward * 0.012f;
        var tip = Cylinder(seat + outward * 0.022f, outward, 0.038f, 0.055f);
        var bore = Cylinder(seat + outward * 0.046f, outward, 0.024f, 0.016f);
        return
        [
            Obj(spec, "Exhaust tip " + spec.Side, tip, ComponentCategory.Exhaust, "Chrome", "#E2E6EA", 0.94f, 0.14f, 0.40f),
            Obj(spec, "Exhaust bore " + spec.Side, bore, ComponentCategory.Exhaust, "Trim", "#121416", 0.08f, 0.55f, 0.04f)
        ];
    }

    private static List<SceneObject> Plate(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var box = RearBox(spec, views, surface);
        box.HalfWidth = Math.Clamp(box.HalfWidth, 0.12f, 0.22f);
        box.HalfHeight = Math.Clamp(box.HalfHeight, 0.05f, 0.09f);
        var recess = PolyPlate(box, RectOutline(0.08f), 0.008f, 0.004f);
        Conform(recess, surface, -0.006f, box);
        return [Obj(spec, "License plate recess", recess, ComponentCategory.Bumper, "Trim", "#1A1C20", 0.1f, 0.55f, 0.05f)];
    }

    private static SceneObject Obj(BlueprintFixtureSpec spec, string name, EditableMesh mesh, ComponentCategory category, string surface, string hex, float metallic, float roughness, float clearcoat, float opacity = 1f)
    {
        mesh.RecalculateAll();
        var id = "custom_blueprint_" + spec.Kind + "_" + spec.Side.ToLowerInvariant();
        return new SceneObject
        {
            Name = name,
            Mesh = mesh,
            Category = category,
            CategoryManuallySet = true,
            Properties = ComponentPropertyFactory.Create(category),
            ClassificationReason = name,
            Surface = surface,
            BaseColor = hex,
            Metallic = metallic,
            Roughness = roughness,
            Clearcoat = clearcoat,
            Opacity = opacity,
            Gloss = 1f - roughness,
            TwoSided = true,
            FixtureId = id,
            FixtureGroup = id
        };
    }

    private sealed class Patch
    {
        public Vector3 Center;
        public Vector3 Outward;
        public Vector3 AxisX;
        public Vector3 AxisZ;
        public float HalfWidth;
        public float HalfHeight;
    }

    private static Patch FrontBox(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var x = (0.5f - spec.CenterU) * views.Width;
        var z = (1f - spec.CenterV) * views.Height;
        var hit = surface.Nose(x, z, front: true);
        hit = PullToFascia(surface, hit, x, z, front: true);
        return PatchFromHit(hit, front: true, spec, views);
    }

    private static Patch RearBox(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var x = (0.5f - spec.CenterU) * views.Width;
        var z = (1f - spec.CenterV) * views.Height;
        var hit = surface.Nose(x, z, front: false);
        // A corner lamp ray can miss the rear face and land on the flank. Walk inward until the hit faces rearward.
        if (hit.Normal.Y < 0.35f)
        {
            for (var scale = 0.92f; scale >= 0.35f; scale -= 0.08f)
            {
                var trial = surface.Nose(x * scale, z, front: false);
                if (trial.Normal.Y < 0.35f) continue;
                hit = trial;
                break;
            }
        }
        hit = PullToFascia(surface, hit, x, z, front: false);
        return PatchFromHit(hit, front: false, spec, views);
    }

    private static HullHit PullToFascia(HullSurface surface, HullHit hit, float x, float z, bool front)
    {
        var end = front ? surface.MinY : surface.MaxY;
        var slack = front ? hit.Point.Y - end : end - hit.Point.Y;
        if (slack < 0.10f) return hit;
        HullHit best = hit;
        var bestSlack = slack;
        for (var dz = -0.06f; dz <= 0.08f; dz += 0.02f)
        for (var dx = -0.04f; dx <= 0.04f; dx += 0.02f)
        {
            var trial = surface.Nose(x + dx, z + dz, front);
            var facing = front ? trial.Normal.Y < -0.25f : trial.Normal.Y > 0.25f;
            if (!facing) continue;
            var trialSlack = front ? trial.Point.Y - end : end - trial.Point.Y;
            if (trialSlack >= bestSlack) continue;
            best = trial;
            bestSlack = trialSlack;
        }
        return best;
    }

    private static Patch PatchFromHit(HullHit hit, bool front, BlueprintFixtureSpec spec, BlueprintFourView views)
    {
        var outward = hit.Normal;
        if (front && outward.Y > -0.15f) outward = -Vector3.UnitY;
        if (!front && outward.Y < 0.15f) outward = Vector3.UnitY;
        outward = Vector3.Normalize(outward);
        var axisX = Vector3.Cross(Vector3.UnitZ, outward);
        if (axisX.LengthSquared() < 1e-6f) axisX = Vector3.UnitX;
        axisX = Vector3.Normalize(axisX);
        var axisZ = Vector3.Normalize(Vector3.Cross(outward, axisX));
        return new Patch
        {
            Center = hit.Point,
            Outward = outward,
            AxisX = axisX,
            AxisZ = axisZ,
            HalfWidth = Math.Max(0.02f, spec.Width * views.Width * 0.5f),
            HalfHeight = Math.Max(0.015f, spec.Height * views.Height * 0.5f)
        };
    }

    private static HullHit TopHit(BlueprintFixtureSpec spec, BlueprintFourView views, HullSurface surface)
    {
        var y = -views.Length * 0.5f + spec.CenterU * views.Length;
        var x = (0.5f - spec.CenterV) * views.Width;
        return surface.Roof(x, y);
    }

    private static Patch Inset(Patch box, float scale) => new()
    {
        Center = box.Center,
        Outward = box.Outward,
        AxisX = box.AxisX,
        AxisZ = box.AxisZ,
        HalfWidth = box.HalfWidth * scale,
        HalfHeight = box.HalfHeight * scale
    };

    private static SceneObject Diffuser(BlueprintFourView views, HullSurface surface)
    {
        var hit = surface.Nose(0f, Math.Max(0.16f, views.WheelRadius * 0.55f), front: false);
        var box = new Patch
        {
            Center = hit.Point,
            Outward = Vector3.UnitY,
            AxisX = Vector3.UnitX,
            AxisZ = Vector3.UnitZ,
            HalfWidth = views.Width * 0.28f,
            HalfHeight = 0.035f
        };
        var mesh = PolyPlate(box, TrapezoidOutline(0.12f), 0.006f, 0.002f);
        Conform(mesh, surface, 0.004f, box);
        var spec = new BlueprintFixtureSpec { Kind = "exhaust", Side = "C", View = "rear", Style = "diffuser", Finish = "dark" };
        return Obj(spec, "Rear diffuser", mesh, ComponentCategory.Bumper, "Trim", "#141618", 0.12f, 0.5f, 0.06f);
    }

    private static Vector2[] RectOutline(float chamfer) =>
    [
        new(-1f + chamfer, -1f), new(1f - chamfer, -1f), new(1f, -1f + chamfer), new(1f, 1f - chamfer),
        new(1f - chamfer, 1f), new(-1f + chamfer, 1f), new(-1f, 1f - chamfer), new(-1f, -1f + chamfer)
    ];

    private static Vector2[] TrapezoidOutline(float taper) =>
    [
        new(-1f, -1f), new(1f, -1f), new(1f - taper, 1f), new(-1f + taper, 1f)
    ];

    private static Vector2[] HexOutline() =>
    [
        new(-0.58f, -1f), new(0.58f, -1f), new(1f, 0f), new(0.58f, 1f), new(-0.58f, 1f), new(-1f, 0f)
    ];

    private static Vector2[] KidneyOutline() =>
    [
        new(-0.78f, -1f), new(0.78f, -1f), new(1f, -0.62f), new(0.92f, 0.72f), new(0.62f, 1f), new(-0.62f, 1f), new(-0.92f, 0.72f), new(-1f, -0.62f)
    ];

    private static Vector2[] ArchOutline() =>
    [
        new(-1f, -1f), new(1f, -1f), new(0.92f, 0.35f), new(0.62f, 1f), new(-0.62f, 1f), new(-0.92f, 0.35f)
    ];

    private static Vector2[] LampOutline(float outwardSign, bool rear)
    {
        var sweep = rear ? 0.18f : 0.28f;
        return
        [
            new(-outwardSign * 1f, -0.72f),
            new(outwardSign * 1f, -1f),
            new(outwardSign * 0.92f, 0.55f),
            new(outwardSign * 0.35f, 1f),
            new(-outwardSign * (1f - sweep), 0.62f),
            new(-outwardSign * 0.78f, -0.15f)
        ];
    }

    private static Vector2[] ScaleOutline(Vector2[] outline, float scale)
    {
        var scaled = new Vector2[outline.Length];
        for (var i = 0; i < outline.Length; i++) scaled[i] = outline[i] * scale;
        return scaled;
    }

    private static Vector3 Corner(Patch box, Vector2 p, float along) =>
        box.Center + box.AxisX * (p.X * box.HalfWidth) + box.AxisZ * (p.Y * box.HalfHeight) + box.Outward * along;

    private static EditableMesh PolyPlate(Patch box, Vector2[] outline, float depth, float lip)
    {
        var mesh = new EditableMesh();
        var front = new int[outline.Length];
        var back = new int[outline.Length];
        for (var i = 0; i < outline.Length; i++)
        {
            front[i] = mesh.AddVertex(Corner(box, outline[i], lip));
            back[i] = mesh.AddVertex(Corner(box, outline[i], -depth));
        }
        var cf = mesh.AddVertex(box.Center + box.Outward * lip);
        var cb = mesh.AddVertex(box.Center - box.Outward * depth);
        for (var i = 0; i < outline.Length; i++)
        {
            var j = (i + 1) % outline.Length;
            mesh.AddFace(cf, front[i], front[j]);
            mesh.AddFace(cb, back[j], back[i]);
            mesh.AddFace(front[i], back[i], back[j], front[j]);
        }
        return mesh;
    }

    private static EditableMesh PolyFrame(Patch box, Vector2[] outline, float depth, float lip, float innerScale)
    {
        var mesh = new EditableMesh();
        var outerF = new int[outline.Length];
        var outerB = new int[outline.Length];
        var innerF = new int[outline.Length];
        var innerB = new int[outline.Length];
        for (var i = 0; i < outline.Length; i++)
        {
            var inner = outline[i] * innerScale;
            outerF[i] = mesh.AddVertex(Corner(box, outline[i], lip));
            outerB[i] = mesh.AddVertex(Corner(box, outline[i], -depth));
            innerF[i] = mesh.AddVertex(Corner(box, inner, lip));
            innerB[i] = mesh.AddVertex(Corner(box, inner, -depth));
        }
        for (var i = 0; i < outline.Length; i++)
        {
            var j = (i + 1) % outline.Length;
            mesh.AddFace(outerF[i], innerF[i], innerF[j], outerF[j]);
            mesh.AddFace(outerB[j], innerB[j], innerB[i], outerB[i]);
            mesh.AddFace(outerF[i], outerF[j], outerB[j], outerB[i]);
            mesh.AddFace(innerF[j], innerF[i], innerB[i], innerB[j]);
        }
        return mesh;
    }

    private static EditableMesh Projector(Patch box, float px, float pz, float radius)
    {
        var mesh = new EditableMesh();
        const int seg = 12;
        var center = box.Center + box.AxisX * (px * box.HalfWidth) + box.AxisZ * (pz * box.HalfHeight) + box.Outward * 0.004f;
        var ring = new int[seg];
        var rim = new int[seg];
        for (var i = 0; i < seg; i++)
        {
            var a = i / (float)seg * MathF.PI * 2f;
            var offset = box.AxisX * (MathF.Cos(a) * radius) + box.AxisZ * (MathF.Sin(a) * radius);
            ring[i] = mesh.AddVertex(center + offset);
            rim[i] = mesh.AddVertex(center + offset * 1.18f - box.Outward * 0.002f);
        }
        var c = mesh.AddVertex(center + box.Outward * 0.003f);
        for (var i = 0; i < seg; i++)
        {
            var j = (i + 1) % seg;
            mesh.AddFace(c, ring[i], ring[j]);
            mesh.AddFace(ring[i], rim[i], rim[j], ring[j]);
        }
        return mesh;
    }

    private static EditableMesh DrlSignature(Patch box, float outwardSign)
    {
        var mesh = new EditableMesh();
        var bar = box.Center + box.AxisZ * (-box.HalfHeight * 0.62f) + box.Outward * 0.005f;
        AddBox(mesh, bar, box.AxisX * (box.HalfWidth * 0.72f), box.Outward * 0.0035f, box.AxisZ * 0.0075f);
        var rise = box.Center + box.AxisX * (outwardSign * box.HalfWidth * 0.62f) + box.AxisZ * (-box.HalfHeight * 0.15f) + box.Outward * 0.005f;
        AddBox(mesh, rise, box.AxisX * 0.0075f, box.Outward * 0.0035f, box.AxisZ * (box.HalfHeight * 0.42f));
        return mesh;
    }

    private static EditableMesh ScoopMouth(Vector3 origin, Vector3 normal, float width)
    {
        var mesh = new EditableMesh();
        var mouth = origin + normal * 0.055f - Vector3.UnitY * 0.10f;
        AddBox(mesh, mouth, Vector3.UnitX * (width * 0.5f), Vector3.UnitY * 0.012f, Vector3.UnitZ * 0.022f);
        for (var i = -2; i <= 2; i++)
            AddBox(mesh, mouth - Vector3.UnitY * 0.004f + Vector3.UnitX * (i * width * 0.14f), Vector3.UnitX * 0.003f, Vector3.UnitY * 0.008f, Vector3.UnitZ * 0.016f);
        return mesh;
    }

    private static EditableMesh HoodVentMesh(Vector3 origin, float halfW, float halfL)
    {
        var mesh = new EditableMesh();
        AddBox(mesh, origin, Vector3.UnitX * halfW, Vector3.UnitY * halfL, Vector3.UnitZ * 0.006f);
        for (var i = -1; i <= 1; i++)
            AddBox(mesh, origin + Vector3.UnitZ * 0.004f + Vector3.UnitY * (i * halfL * 0.45f), Vector3.UnitX * (halfW * 0.82f), Vector3.UnitY * 0.006f, Vector3.UnitZ * 0.004f);
        return mesh;
    }

    private static EditableMesh MirrorHousing(Vector3 origin, float sign)
    {
        var mesh = new EditableMesh();
        AddBox(mesh, origin + new Vector3(sign * 0.01f, 0.01f, 0.008f), Vector3.UnitX * 0.046f, Vector3.UnitY * 0.062f, Vector3.UnitZ * 0.028f);
        AddBox(mesh, origin + new Vector3(sign * 0.02f, -0.03f, 0.0f), Vector3.UnitX * 0.030f, Vector3.UnitY * 0.028f, Vector3.UnitZ * 0.020f);
        return mesh;
    }

    private static EditableMesh RoundedPlate(Patch box, float depth, float lip)
    {
        var mesh = new EditableMesh();
        const int seg = 16;
        var front = new int[seg];
        var back = new int[seg];
        for (var i = 0; i < seg; i++)
        {
            var a = i / (float)seg * MathF.PI * 2f;
            var ox = MathF.Cos(a) * box.HalfWidth;
            var oz = MathF.Sin(a) * box.HalfHeight;
            var rim = box.Center + box.AxisX * ox + box.AxisZ * oz;
            front[i] = mesh.AddVertex(rim + box.Outward * lip);
            back[i] = mesh.AddVertex(rim - box.Outward * depth);
        }
        var cf = mesh.AddVertex(box.Center + box.Outward * lip);
        var cb = mesh.AddVertex(box.Center - box.Outward * depth);
        for (var i = 0; i < seg; i++)
        {
            var j = (i + 1) % seg;
            mesh.AddFace(cf, front[i], front[j]);
            mesh.AddFace(cb, back[j], back[i]);
            mesh.AddFace(front[i], back[i], back[j], front[j]);
        }
        return mesh;
    }

    private static EditableMesh FrameRing(Patch box, float depth, float lip, float innerScale)
    {
        var mesh = new EditableMesh();
        const int seg = 16;
        var outerF = new int[seg];
        var outerB = new int[seg];
        var innerF = new int[seg];
        var innerB = new int[seg];
        for (var i = 0; i < seg; i++)
        {
            var a = i / (float)seg * MathF.PI * 2f;
            var cx = MathF.Cos(a);
            var cz = MathF.Sin(a);
            var outer = box.Center + box.AxisX * (cx * box.HalfWidth) + box.AxisZ * (cz * box.HalfHeight);
            var inner = box.Center + box.AxisX * (cx * box.HalfWidth * innerScale) + box.AxisZ * (cz * box.HalfHeight * innerScale);
            outerF[i] = mesh.AddVertex(outer + box.Outward * lip);
            outerB[i] = mesh.AddVertex(outer - box.Outward * depth);
            innerF[i] = mesh.AddVertex(inner + box.Outward * lip);
            innerB[i] = mesh.AddVertex(inner - box.Outward * depth);
        }
        for (var i = 0; i < seg; i++)
        {
            var j = (i + 1) % seg;
            mesh.AddFace(outerF[i], innerF[i], innerF[j], outerF[j]);
            mesh.AddFace(outerB[j], innerB[j], innerB[i], outerB[i]);
            mesh.AddFace(outerF[i], outerF[j], outerB[j], outerB[i]);
            mesh.AddFace(innerF[j], innerF[i], innerB[i], innerB[j]);
        }
        return mesh;
    }

    private static EditableMesh SlatBars(Patch box, int slats, bool vertical)
    {
        var mesh = new EditableMesh();
        for (var s = 0; s < slats; s++)
        {
            var t = (s + 0.5f) / slats * 2f - 1f;
            Vector3 c, hx, hz;
            if (vertical)
            {
                c = box.Center + box.AxisX * (t * box.HalfWidth * 0.86f);
                hx = box.AxisX * Math.Max(0.0035f, box.HalfWidth * 0.055f);
                hz = box.AxisZ * (box.HalfHeight * 0.88f);
            }
            else
            {
                c = box.Center + box.AxisZ * (t * box.HalfHeight * 0.86f);
                hx = box.AxisX * (box.HalfWidth * 0.88f);
                hz = box.AxisZ * Math.Max(0.0035f, box.HalfHeight * 0.07f);
            }
            var hd = box.Outward * 0.004f;
            AddBox(mesh, c, hx, hd, hz);
        }
        return mesh;
    }

    private static EditableMesh StripBar(Patch box)
    {
        var mesh = new EditableMesh();
        var c = box.Center + box.AxisZ * box.HalfHeight * 0.42f;
        var hx = box.AxisX * box.HalfWidth;
        var hz = box.AxisZ * Math.Max(0.004f, box.HalfHeight * 0.10f);
        var hd = box.Outward * 0.0035f;
        AddBox(mesh, c, hx, hd, hz);
        return mesh;
    }

    private static void AddBox(EditableMesh mesh, Vector3 c, Vector3 hx, Vector3 hy, Vector3 hz)
    {
        var p = new Vector3[8];
        var n = 0;
        for (var z = -1; z <= 1; z += 2)
        for (var y = -1; y <= 1; y += 2)
        for (var x = -1; x <= 1; x += 2)
            p[n++] = c + hx * x + hy * y + hz * z;
        int[][] faces =
        [
            [0, 1, 3, 2],
            [4, 6, 7, 5],
            [0, 4, 5, 1],
            [2, 3, 7, 6],
            [0, 2, 6, 4],
            [1, 5, 7, 3]
        ];
        var ids = new int[8];
        for (var i = 0; i < 8; i++) ids[i] = mesh.AddVertex(p[i]);
        foreach (var f in faces) mesh.AddFace(ids[f[0]], ids[f[1]], ids[f[2]], ids[f[3]]);
    }

    private static EditableMesh SlatPlate(Patch box, int slats, bool vertical)
    {
        var mesh = new EditableMesh();
        for (var s = 0; s < slats; s++)
        {
            var t = (s + 0.5f) / slats * 2f - 1f;
            Vector3 c, hx, hz;
            if (vertical)
            {
                c = box.Center + box.AxisX * (t * box.HalfWidth * 0.86f);
                hx = box.AxisX * (box.HalfWidth * 0.045f);
                hz = box.AxisZ * (box.HalfHeight * 0.86f);
            }
            else
            {
                c = box.Center + box.AxisZ * (t * box.HalfHeight * 0.86f);
                hx = box.AxisX * (box.HalfWidth * 0.86f);
                hz = box.AxisZ * Math.Max(0.004f, box.HalfHeight * 0.055f);
            }
            AddQuad(mesh, c - hx - hz, c + hx - hz, c + hx + hz, c - hx + hz);
        }
        return mesh;
    }

    private static EditableMesh Strip(Patch box, Vector3 outward)
    {
        var mesh = new EditableMesh();
        var c = box.Center + outward * 0.002f + box.AxisZ * box.HalfHeight * 0.35f;
        var hx = box.AxisX * box.HalfWidth;
        var hz = box.AxisZ * Math.Max(0.004f, box.HalfHeight * 0.08f);
        AddQuad(mesh, c - hx - hz, c + hx - hz, c + hx + hz, c - hx + hz);
        return mesh;
    }

    private static EditableMesh Disc(Patch box, float depth)
    {
        return RoundedPlate(box, depth, 0.004f);
    }

    private static EditableMesh ScoopMesh(Vector3 origin, Vector3 normal, float length, float width)
    {
        var mesh = new EditableMesh();
        var n = normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : Vector3.UnitZ;
        var y = Vector3.UnitY;
        var x = Vector3.Normalize(Vector3.Cross(y, n));
        var hw = width * 0.5f;
        var hl = length * 0.5f;
        var h = 0.118f;
        var b0 = mesh.AddVertex(origin - x * hw - y * hl);
        var b1 = mesh.AddVertex(origin + x * hw - y * hl);
        var b2 = mesh.AddVertex(origin + x * hw + y * hl);
        var b3 = mesh.AddVertex(origin - x * hw + y * hl);
        var t0 = mesh.AddVertex(origin - x * hw * 0.7f - y * hl * 0.2f + n * h);
        var t1 = mesh.AddVertex(origin + x * hw * 0.7f - y * hl * 0.2f + n * h);
        var t2 = mesh.AddVertex(origin + x * hw * 0.55f + y * hl * 0.7f + n * h * 0.45f);
        var t3 = mesh.AddVertex(origin - x * hw * 0.55f + y * hl * 0.7f + n * h * 0.45f);
        mesh.AddFace(t0, t1, t2, t3);
        mesh.AddFace(b0, t0, t1, b1);
        mesh.AddFace(b1, t1, t2, b2);
        mesh.AddFace(b3, b2, t2, t3);
        mesh.AddFace(b0, b3, t3, t0);
        return mesh;
    }

    private static EditableMesh SlatBox(Vector3 origin, Vector3 normal, float sx, float sy, float sz)
    {
        var mesh = BoxMesh(origin, new Vector3(sx, sy, sz));
        _ = normal;
        return mesh;
    }

    private static EditableMesh BoxMesh(Vector3 center, Vector3 half)
    {
        var mesh = new EditableMesh();
        var p = new Vector3[8];
        var n = 0;
        for (var z = -1; z <= 1; z += 2)
        for (var y = -1; y <= 1; y += 2)
        for (var x = -1; x <= 1; x += 2)
            p[n++] = center + new Vector3(half.X * x, half.Y * y, half.Z * z);
        // The loop order is x-fastest: 0 (-,-,-), 1 (+,-,-), 2 (-,+,-), 3 (+,+,-), 4 (-,-,+), 5 (+,-,+), 6 (-,+,+), 7 (+,+,+)
        int[][] faces =
        [
            [0, 1, 3, 2],
            [4, 6, 7, 5],
            [0, 4, 5, 1],
            [2, 3, 7, 6],
            [0, 2, 6, 4],
            [1, 5, 7, 3]
        ];
        var ids = new int[8];
        for (var i = 0; i < 8; i++) ids[i] = mesh.AddVertex(p[i]);
        foreach (var f in faces) mesh.AddFace(ids[f[0]], ids[f[1]], ids[f[2]], ids[f[3]]);
        return mesh;
    }

    private static EditableMesh Cylinder(Vector3 center, Vector3 axis, float radius, float length)
    {
        var mesh = new EditableMesh();
        var nrm = axis.LengthSquared() > 1e-6f ? Vector3.Normalize(axis) : Vector3.UnitY;
        var helper = MathF.Abs(nrm.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        var x = Vector3.Normalize(Vector3.Cross(helper, nrm));
        var y = Vector3.Cross(nrm, x);
        const int seg = 12;
        var a = new int[seg];
        var b = new int[seg];
        for (var i = 0; i < seg; i++)
        {
            var ang = i / (float)seg * MathF.PI * 2f;
            var rim = x * MathF.Cos(ang) * radius + y * MathF.Sin(ang) * radius;
            a[i] = mesh.AddVertex(center - nrm * length * 0.5f + rim);
            b[i] = mesh.AddVertex(center + nrm * length * 0.5f + rim);
        }
        var ca = mesh.AddVertex(center - nrm * length * 0.5f);
        var cb = mesh.AddVertex(center + nrm * length * 0.5f);
        for (var i = 0; i < seg; i++)
        {
            var j = (i + 1) % seg;
            mesh.AddFace(a[i], a[j], b[j], b[i]);
            mesh.AddFace(ca, a[j], a[i]);
            mesh.AddFace(cb, b[i], b[j]);
        }
        return mesh;
    }

    private static void AddQuad(EditableMesh mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var ia = mesh.AddVertex(a);
        var ib = mesh.AddVertex(b);
        var ic = mesh.AddVertex(c);
        var id = mesh.AddVertex(d);
        mesh.AddFace(ia, ib, ic, id);
    }

    private static void Conform(EditableMesh mesh, HullSurface surface, float standOff, Patch box) =>
        Conform(mesh, surface, standOff, box.Outward, box.Center);

    private static void Conform(EditableMesh mesh, HullSurface surface, float standOff, Vector3 outward, Vector3 center)
    {
        var nOut = outward.LengthSquared() > 1e-6f ? Vector3.Normalize(outward) : Vector3.UnitY;
        foreach (var v in mesh.Vertices)
        {
            // Keep the authored depth. Only the contact plane is seated on the hull.
            var along = Vector3.Dot(v.Position - center, nOut);
            var planar = v.Position - nOut * Vector3.Dot(v.Position - center, nOut);
            var hit = surface.Nearest(planar);
            var n = hit.Normal;
            if (Vector3.Dot(n, nOut) < 0f) n = -n;
            // Do not let a rear or front fixture slide onto the flank.
            if (MathF.Abs(nOut.Y) > 0.55f && MathF.Abs(n.Y) < 0.35f)
            {
                v.Position = planar + nOut * (standOff + along);
                continue;
            }
            if (n.LengthSquared() < 1e-6f) n = nOut;
            v.Position = hit.Point + Vector3.Normalize(n) * (standOff + along);
        }
    }

    private static void Seat(EditableMesh mesh, Patch box, float standOff)
    {
        var n = box.Outward.LengthSquared() > 1e-6f ? Vector3.Normalize(box.Outward) : -Vector3.UnitY;
        foreach (var v in mesh.Vertices) v.Position += n * standOff;
    }

    private static void SnapMount(EditableMesh mesh, HullSurface surface, float standOff)
    {
        if (mesh.Vertices.Count == 0) return;
        var nearest = mesh.Vertices.OrderBy(v => surface.Nearest(v.Position).Distance).First();
        var hit = surface.Nearest(nearest.Position);
        var delta = hit.Point + hit.Normal * standOff - nearest.Position;
        foreach (var v in mesh.Vertices) v.Position += delta;
    }

    private static EditableMesh CombineSkin(BlueprintHullResult hull)
    {
        var mesh = new EditableMesh();
        void Absorb(EditableMesh src)
        {
            var start = mesh.Vertices.Count;
            foreach (var v in src.Vertices) mesh.Vertices.Add(v.Clone());
            foreach (var f in src.Faces) mesh.AddFace(f.Indices.Select(i => i + start));
        }
        Absorb(hull.Body);
        Absorb(hull.Glass);
        Absorb(hull.Trim);
        Absorb(hull.Roof);
        mesh.RecalculateAll();
        return mesh;
    }

    private readonly record struct HullHit(Vector3 Point, Vector3 Normal, float Distance);

    private sealed class HullSurface
    {
        private readonly EditableMesh _mesh;
        private readonly List<int>[] _bins;
        private readonly Vector3 _min;
        private readonly Vector3 _size;
        private const int Bx = 20;
        private const int By = 36;
        private const int Bz = 16;

        public HullSurface(EditableMesh mesh)
        {
            _mesh = mesh;
            mesh.RecalculateBounds();
            _min = mesh.Bounds.Min - new Vector3(0.05f);
            var max = mesh.Bounds.Max + new Vector3(0.05f);
            _size = Vector3.Max(max - _min, new Vector3(0.1f));
            _bins = new List<int>[Bx * By * Bz];
            for (var i = 0; i < _bins.Length; i++) _bins[i] = new List<int>();
            for (var f = 0; f < mesh.Faces.Count; f++)
            {
                var face = mesh.Faces[f];
                if (face.Indices.Count < 3) continue;
                var c = Vector3.Zero;
                foreach (var i in face.Indices) c += mesh.Vertices[i].Position;
                c /= face.Indices.Count;
                _bins[Bin(c)].Add(f);
            }
        }

        public HullHit Nearest(Vector3 p)
        {
            var best = new HullHit(p, Vector3.UnitZ, float.PositiveInfinity);
            var cx = (int)Math.Clamp((p.X - _min.X) / _size.X * Bx, 0, Bx - 1);
            var cy = (int)Math.Clamp((p.Y - _min.Y) / _size.Y * By, 0, By - 1);
            var cz = (int)Math.Clamp((p.Z - _min.Z) / _size.Z * Bz, 0, Bz - 1);
            for (var radius = 0; radius <= 3; radius++)
            {
                for (var iz = cz - radius; iz <= cz + radius; iz++)
                for (var iy = cy - radius; iy <= cy + radius; iy++)
                for (var ix = cx - radius; ix <= cx + radius; ix++)
                {
                    if ((uint)ix >= Bx || (uint)iy >= By || (uint)iz >= Bz) continue;
                    foreach (var f in _bins[(iz * By + iy) * Bx + ix])
                        Consider(p, f, ref best);
                }
                if (best.Distance < 0.08f && radius >= 1) break;
            }
            if (!float.IsFinite(best.Distance))
            {
                for (var f = 0; f < _mesh.Faces.Count; f++)
                    Consider(p, f, ref best);
            }
            return best;
        }

        public float MinY => _mesh.Bounds.Min.Y;
        public float MaxY => _mesh.Bounds.Max.Y;

        public HullHit Nose(float x, float z, bool front)
        {
            var start = new Vector3(x, front ? _mesh.Bounds.Min.Y - 0.2f : _mesh.Bounds.Max.Y + 0.2f, z);
            var dir = front ? Vector3.UnitY : -Vector3.UnitY;
            return Ray(start, dir);
        }

        public HullHit Flank(float sign, float y, float z)
        {
            var start = new Vector3(sign * (_mesh.Bounds.Max.X + 0.25f), y, z);
            return Ray(start, new Vector3(-sign, 0f, 0f));
        }

        public HullHit Roof(float x, float y)
        {
            var start = new Vector3(x, y, _mesh.Bounds.Max.Z + 0.25f);
            return Ray(start, -Vector3.UnitZ);
        }

        private HullHit Ray(Vector3 origin, Vector3 dir)
        {
            var bestT = float.PositiveInfinity;
            var best = new HullHit(origin, -dir, float.PositiveInfinity);
            foreach (var face in _mesh.Faces)
            {
                if (face.Indices.Count < 3) continue;
                var a = _mesh.Vertices[face.Indices[0]].Position;
                for (var i = 1; i < face.Indices.Count - 1; i++)
                {
                    var b = _mesh.Vertices[face.Indices[i]].Position;
                    var c = _mesh.Vertices[face.Indices[i + 1]].Position;
                    if (!RayTriangle(origin, dir, a, b, c, out var t) || t < 0f || t >= bestT) continue;
                    bestT = t;
                    var n = Vector3.Cross(b - a, c - a);
                    n = n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : -dir;
                    if (Vector3.Dot(n, -dir) < 0f) n = -n;
                    best = new HullHit(origin + dir * t, n, 0f);
                }
            }
            if (float.IsFinite(bestT)) return best;
            return Nearest(origin + dir * 0.4f);
        }

        private void Consider(Vector3 p, int faceIndex, ref HullHit best)
        {
            var face = _mesh.Faces[faceIndex];
            if (face.Indices.Count < 3) return;
            var a = _mesh.Vertices[face.Indices[0]].Position;
            for (var i = 1; i < face.Indices.Count - 1; i++)
            {
                var b = _mesh.Vertices[face.Indices[i]].Position;
                var c = _mesh.Vertices[face.Indices[i + 1]].Position;
                var q = ClosestPoint(p, a, b, c);
                var d = Vector3.Distance(p, q);
                if (d >= best.Distance) continue;
                var n = Vector3.Cross(b - a, c - a);
                n = n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : Vector3.UnitZ;
                best = new HullHit(q, n, d);
            }
        }

        private int Bin(Vector3 p)
        {
            var ix = (int)Math.Clamp((p.X - _min.X) / _size.X * Bx, 0, Bx - 1);
            var iy = (int)Math.Clamp((p.Y - _min.Y) / _size.Y * By, 0, By - 1);
            var iz = (int)Math.Clamp((p.Z - _min.Z) / _size.Z * Bz, 0, Bz - 1);
            return (iz * By + iy) * Bx + ix;
        }

        private static Vector3 ClosestPoint(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a;
            var ac = c - a;
            var ap = p - a;
            var d1 = Vector3.Dot(ab, ap);
            var d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            var bp = p - b;
            var d3 = Vector3.Dot(ab, bp);
            var d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            var vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                var v = d1 / (d1 - d3);
                return a + ab * v;
            }
            var cp = p - c;
            var d5 = Vector3.Dot(ab, cp);
            var d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            var vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                var w = d2 / (d2 - d6);
                return a + ac * w;
            }
            var va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            {
                var w = (d4 - d3) / (d4 - d3 + (d5 - d6));
                return b + (c - b) * w;
            }
            var denom = 1f / (va + vb + vc);
            var vv = vb * denom;
            var ww = vc * denom;
            return a + ab * vv + ac * ww;
        }

        private static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            var e1 = b - a;
            var e2 = c - a;
            var p = Vector3.Cross(dir, e2);
            var det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-8f) return false;
            var inv = 1f / det;
            var tv = origin - a;
            var u = Vector3.Dot(tv, p) * inv;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(tv, e1);
            var v = Vector3.Dot(dir, q) * inv;
            if (v < 0f || u + v > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t >= 0f;
        }
    }
}
