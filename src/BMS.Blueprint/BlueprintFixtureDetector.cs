// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Blueprint;

/// <summary>One exterior feature measured on a cleaned blueprint view. UVs are 0-1 on that view.</summary>
public sealed class BlueprintFixtureSpec
{
    public string Kind { get; set; } = "";
    public string Side { get; set; } = "C";
    public string View { get; set; } = "front";
    public string Style { get; set; } = "";
    public string Finish { get; set; } = "dark";
    public float U0 { get; set; }
    public float V0 { get; set; }
    public float U1 { get; set; }
    public float V1 { get; set; }
    public float CenterU => (U0 + U1) * 0.5f;
    public float CenterV => (V0 + V1) * 0.5f;
    public float Width => Math.Max(0.01f, U1 - U0);
    public float Height => Math.Max(0.01f, V1 - V0);
}

/// <summary>
/// Finds grilles, lamps, mirrors, and other small parts on the four cleaned views.
/// Positions come from the sheet pixels, not from a named car template.
/// </summary>
public static class BlueprintFixtureDetector
{
    public static List<BlueprintFixtureSpec> Detect(BlueprintFourView views)
    {
        var specs = new List<BlueprintFixtureSpec>();
        var paint = Parse(views.PaintHex);
        DetectFront(views.Front, paint, specs);
        DetectRear(views.Rear, paint, specs);
        DetectSide(views.Side, specs);
        DetectTop(views.Top, views.Side, paint, views.CarbonRoof, specs);
        return specs;
    }

    private static void DetectFront(BlueprintAlignedView front, (float R, float G, float B) paint, List<BlueprintFixtureSpec> specs)
    {
        var grille = MeasureGrille(front, paint);
        if (grille.Twin)
        {
            specs.Add(Box("grille", "L", "front", "twin-kidney", grille.Finish, grille.Left));
            specs.Add(Box("grille", "R", "front", "twin-kidney", grille.Finish, grille.Right));
        }
        else if (grille.Found)
        {
            specs.Add(Box("grille", "C", "front", grille.Style, grille.Finish, grille.Main));
        }

        var grilleU0 = grille.Found ? (grille.Twin ? grille.Left.U0 : grille.Main.U0) : 0.32f;
        var grilleU1 = grille.Found ? (grille.Twin ? grille.Right.U1 : grille.Main.U1) : 0.68f;
        var grilleV0 = grille.Found ? (grille.Twin ? Math.Min(grille.Left.V0, grille.Right.V0) : grille.Main.V0) : 0.48f;
        var grilleV1 = grille.Found ? (grille.Twin ? Math.Max(grille.Left.V1, grille.Right.V1) : grille.Main.V1) : 0.64f;

        AddLampBesideGrille(front, paint, specs, left: true, grilleU0, grilleV0, grilleV1);
        AddLampBesideGrille(front, paint, specs, left: false, grilleU1, grilleV0, grilleV1);
        AddFog(front, paint, specs, left: true);
        AddFog(front, paint, specs, left: false);

        if (grille.Found && grille.Style == "split-sport")
        {
            var lower = MeasureBand(front, paint, 0.30f, 0.70f, Math.Min(0.86f, grilleV1 + 0.02f), 0.86f, dark: true);
            if (lower.Count > 30)
                specs.Add(Box("intake", "C", "front", "lower", "dark", lower));
        }

        AddCornerIntake(front, paint, specs, left: true);
        AddCornerIntake(front, paint, specs, left: false);

        var badgeV = grille.Found ? (grilleV0 + grilleV1) * 0.5f : 0.46f;
        specs.Add(new BlueprintFixtureSpec
        {
            Kind = "badge", Side = "C", View = "front", Style = "round", Finish = "chrome",
            U0 = 0.475f, V0 = badgeV - 0.028f, U1 = 0.525f, V1 = badgeV + 0.028f
        });

        var lip = SilhouetteSpan(front, 0.90f);
        specs.Add(new BlueprintFixtureSpec
        {
            Kind = "splitter", Side = "C", View = "front", Style = "lip", Finish = "dark",
            U0 = lip.U0, V0 = 0.88f, U1 = lip.U1, V1 = 0.98f
        });
    }

    private static void DetectRear(BlueprintAlignedView rear, (float R, float G, float B) paint, List<BlueprintFixtureSpec> specs)
    {
        AddTailLamp(rear, specs, left: true);
        AddTailLamp(rear, specs, left: false);

        specs.Add(new BlueprintFixtureSpec
        {
            Kind = "badge", Side = "C", View = "rear", Style = "round", Finish = "chrome",
            U0 = 0.47f, V0 = 0.40f, U1 = 0.53f, V1 = 0.46f
        });

        var tips = FindExhaustTips(rear);
        foreach (var tip in tips)
            specs.Add(Box("exhaust", tip.CenterU < 0.5f ? "L" : "R", "rear", "tip", "chrome", tip));
        if (!tips.Any(t => t.CenterU < 0.5f))
            specs.Add(new BlueprintFixtureSpec { Kind = "exhaust", Side = "L", View = "rear", Style = "tip", Finish = "chrome", U0 = 0.24f, V0 = 0.82f, U1 = 0.32f, V1 = 0.90f });
        if (!tips.Any(t => t.CenterU > 0.5f))
            specs.Add(new BlueprintFixtureSpec { Kind = "exhaust", Side = "R", View = "rear", Style = "tip", Finish = "chrome", U0 = 0.68f, V0 = 0.82f, U1 = 0.76f, V1 = 0.90f });

        var plate = MeasureBand(rear, paint, 0.36f, 0.64f, 0.52f, 0.78f, dark: false);
        if (plate.Count < 20)
            plate = new Blob { U0 = 0.39f, V0 = 0.58f, U1 = 0.61f, V1 = 0.72f, Count = 20 };
        plate.U0 = Math.Clamp(plate.U0, 0.36f, 0.46f);
        plate.U1 = Math.Clamp(plate.U1, 0.54f, 0.64f);
        plate.V0 = Math.Clamp(plate.V0, 0.54f, 0.64f);
        plate.V1 = Math.Clamp(plate.V1, 0.66f, 0.78f);
        specs.Add(Box("plate", "C", "rear", "recess", "dark", plate));
    }

    private static void DetectSide(BlueprintAlignedView side, List<BlueprintFixtureSpec> specs)
    {
        var mirror = FindSideBlob(side, 0.24f, 0.40f, 0.30f, 0.50f);
        var mu0 = mirror?.U0 ?? 0.27f;
        var mv0 = mirror?.V0 ?? 0.34f;
        var mu1 = mirror?.U1 ?? 0.34f;
        var mv1 = mirror?.V1 ?? 0.46f;
        specs.Add(new BlueprintFixtureSpec { Kind = "mirror", Side = "L", View = "side", Style = "stalk", Finish = "paint", U0 = mu0, V0 = mv0, U1 = mu1, V1 = mv1 });
        specs.Add(new BlueprintFixtureSpec { Kind = "mirror", Side = "R", View = "side", Style = "stalk", Finish = "paint", U0 = mu0, V0 = mv0, U1 = mu1, V1 = mv1 });

        var belt = WindowBelt(side);
        var handleV = Math.Clamp(belt + 0.02f, 0.46f, 0.58f);
        var handles = Components(side, (r, g, b, bri, sat) => bri < 78f)
            .Where(c => Math.Abs(c.CenterV - handleV) < 0.05f && c.Width is > 0.02f and < 0.09f && c.Height < 0.05f && c.CenterU is > 0.38f and < 0.76f)
            .OrderBy(c => c.CenterU)
            .Take(2)
            .ToList();
        if (handles.Count < 2)
        {
            handles =
            [
                new Blob { U0 = 0.46f, V0 = handleV, U1 = 0.52f, V1 = handleV + 0.028f, Count = 8 },
                new Blob { U0 = 0.64f, V0 = handleV, U1 = 0.70f, V1 = handleV + 0.028f, Count = 8 }
            ];
        }
        for (var i = 0; i < handles.Count; i++)
        {
            var door = i == 0 ? "F" : "R";
            specs.Add(Box("handle", "L" + door, "side", "flush", "chrome", handles[i]));
            specs.Add(Box("handle", "R" + door, "side", "flush", "chrome", handles[i]));
        }

        var vent = Components(side, (r, g, b, bri, sat) => bri < 70f)
            .FirstOrDefault(c => c.CenterU is > 0.24f and < 0.36f && c.CenterV is > 0.48f and < 0.64f
                                 && c.Width is > 0.012f and < 0.045f && c.Height > c.Width * 1.15f && c.Height < 0.12f && c.Count < 180);
        if (vent != null)
        {
            specs.Add(Box("fender-vent", "L", "side", "slot", "dark", vent));
            specs.Add(Box("fender-vent", "R", "side", "slot", "dark", vent));
        }

        MeasureWingOrLip(side, specs);
    }

    private static void DetectTop(BlueprintAlignedView top, BlueprintAlignedView side, (float R, float G, float B) paint, bool carbonRoof, List<BlueprintFixtureSpec> specs)
    {
        if (!specs.Any(s => s.Kind == "scoop"))
        {
            var scoop = Components(top, (r, g, b, bri, sat) =>
            {
                var dist = Math.Abs(r - paint.R) + Math.Abs(g - paint.G) + Math.Abs(b - paint.B);
                return bri < 120f && sat < 0.28f && dist > 28f;
            })
            .Where(c => c.CenterU is > 0.16f and < 0.30f && c.CenterV is > 0.32f and < 0.68f
                        && c.Width is > 0.028f and < 0.12f && c.Height is > 0.14f and < 0.48f
                        && c.V0 > 0.08f && c.V1 < 0.90f && c.Count >= 40)
            .OrderByDescending(c => c.Count)
            .FirstOrDefault();
            scoop ??= HoodScoopBox(top, paint);
            if (scoop != null)
                specs.Add(Box("scoop", "C", "top", "scoop", "paint", scoop));
        }

        var vents = FindHoodVents(top, paint);
        if (vents.Count >= 2 && vents.Any(v => v.CenterV < 0.46f) && vents.Any(v => v.CenterV > 0.54f) && !specs.Any(s => s.Kind == "scoop"))
        {
            var u0 = vents.Min(v => v.U0);
            var u1 = vents.Max(v => v.U1);
            specs.Add(new BlueprintFixtureSpec
            {
                Kind = "hood-vent", Side = "C", View = "top", Style = "dual-vents", Finish = "dark",
                U0 = u0, V0 = 0.28f, U1 = u1, V1 = 0.72f
            });
        }

        // A roof rail is a dark line on the side view with body paint between the rail and the glass.
        // A window header sits directly on the glass, and a carbon roof is not a rail.
        if (!carbonRoof && SideHasRoofRail(side))
        {
            specs.Add(new BlueprintFixtureSpec { Kind = "roof-rail", Side = "L", View = "top", Style = "rail", Finish = "dark", U0 = 0.36f, V0 = 0.06f, U1 = 0.78f, V1 = 0.14f });
            specs.Add(new BlueprintFixtureSpec { Kind = "roof-rail", Side = "R", View = "top", Style = "rail", Finish = "dark", U0 = 0.36f, V0 = 0.86f, U1 = 0.78f, V1 = 0.94f });
        }
    }

    private static void MeasureWingOrLip(BlueprintAlignedView side, List<BlueprintFixtureSpec> specs)
    {
        var tops = ColumnTops(side);
        if (tops.Length < 8) return;
        // The deck is the lowest point of the rear silhouette. A wing or lip is a rise after that point.
        var deck = 0f;
        var deckU = 0.86f;
        for (var u = 0.78f; u <= 0.96f; u += 0.005f)
        {
            var t = SampleTop(tops, u);
            if (t >= deck) { deck = t; deckU = u; }
        }
        var tail = deck;
        var tailU = deckU;
        for (var u = deckU; u <= 0.99f; u += 0.005f)
        {
            var t = SampleTop(tops, u);
            if (t < tail) { tail = t; tailU = u; }
        }
        var roof = SampleTop(tops, 0.55f);
        var rise = deck - tail;
        if (rise > 0.055f && tail < roof + 0.14f)
        {
            specs.Add(new BlueprintFixtureSpec
            {
                Kind = "wing", Side = "C", View = "side", Style = "tall-wing", Finish = "paint",
                U0 = Math.Clamp(tailU - 0.06f, 0.84f, 0.94f), V0 = Math.Clamp(tail, 0.02f, 0.28f),
                U1 = 0.99f, V1 = Math.Clamp(deck, 0.16f, 0.46f)
            });
        }
        else if (rise > 0.012f)
        {
            specs.Add(new BlueprintFixtureSpec
            {
                Kind = "lip", Side = "C", View = "side", Style = "lip", Finish = "paint",
                U0 = 0.90f, V0 = Math.Clamp(tail, 0.18f, 0.48f), U1 = 0.99f, V1 = Math.Clamp(deck + 0.02f, 0.24f, 0.56f)
            });
        }
    }

    private static void AddLampBesideGrille(BlueprintAlignedView front, (float R, float G, float B) paint, List<BlueprintFixtureSpec> specs, bool left, float grilleEdge, float grilleV0, float grilleV1)
    {
        var u0 = left ? 0.03f : Math.Min(0.92f, grilleEdge + 0.012f);
        var u1 = left ? Math.Max(0.08f, grilleEdge - 0.012f) : 0.97f;
        var v0 = Math.Clamp(grilleV0 - 0.05f, 0.36f, 0.58f);
        var v1 = Math.Clamp(grilleV1 + 0.03f, 0.50f, 0.70f);
        var box = MeasureContrast(front, paint, u0, u1, v0, v1);
        if (box.Count < 18) return;
        // Keep the lamp on the lamp band. A tall box is usually a bumper edge, not the housing.
        if (box.Height > 0.20f)
        {
            var mid = (grilleV0 + grilleV1) * 0.5f;
            box.V0 = mid - 0.07f;
            box.V1 = mid + 0.07f;
        }
        if (box.Width < 0.06f) return;
        specs.Add(Box("headlight", left ? "L" : "R", "front", "lamp", "clear", box));
    }

    private static void AddFog(BlueprintAlignedView front, (float R, float G, float B) paint, List<BlueprintFixtureSpec> specs, bool left)
    {
        var u0 = left ? 0.05f : 0.70f;
        var u1 = left ? 0.30f : 0.95f;
        var yellow = MeasureYellow(front, u0, u1, 0.64f, 0.88f);
        if (yellow.Count >= 10 && yellow.Width is > 0.025f and < 0.16f && yellow.Height is > 0.02f and < 0.12f)
        {
            specs.Add(Box("fog", left ? "L" : "R", "front", "lamp", "amber", yellow));
            return;
        }
        var box = MeasureGreyHousing(front, paint, u0, u1, 0.66f, 0.86f);
        if (box.Count < 16)
            box = MeasureDarkHousing(front, paint, u0, u1, 0.68f, 0.86f);
        if (box.Count < 16) return;
        // A fog lamp sits in the lower corner. A tall grey patch is the intake around it.
        if (box.Width > 0.16f || box.Height > 0.11f)
            box = LampCore(box);
        if (box.Width is < 0.03f or > 0.16f || box.Height is < 0.022f or > 0.12f) return;
        specs.Add(Box("fog", left ? "L" : "R", "front", "lamp", "clear", box));
    }

    private static void AddCornerIntake(BlueprintAlignedView front, (float R, float G, float B) paint, List<BlueprintFixtureSpec> specs, bool left)
    {
        var u0 = left ? 0.04f : 0.68f;
        var u1 = left ? 0.32f : 0.96f;
        var box = MeasureBand(front, paint, u0, u1, 0.64f, 0.86f, dark: true);
        if (box.Count < 40 || box.Width < 0.06f || box.Height < 0.04f) return;
        // Leave room for a fog lamp if one was measured inside this pocket.
        specs.Add(Box("intake", left ? "L" : "R", "front", "corner", "dark", box));
    }

    private static void AddTailLamp(BlueprintAlignedView rear, List<BlueprintFixtureSpec> specs, bool left)
    {
        var blobs = Components(rear, (r, g, b, bri, sat) => r > 110 && r > g + 22 && r > b + 22);
        var lamp = blobs
            .Where(c => left ? c.CenterU < 0.46f : c.CenterU > 0.54f)
            .Where(c => c.CenterV is > 0.28f and < 0.62f && c.Width is > 0.05f and < 0.36f && c.Height is > 0.03f and < 0.22f && c.Count >= 12)
            .OrderByDescending(c => c.Count)
            .FirstOrDefault();
        if (lamp == null) return;
        specs.Add(Box("taillight", left ? "L" : "R", "rear", "led", "red", lamp));
    }

    private readonly record struct GrilleHit(bool Found, bool Twin, string Style, string Finish, Blob Main, Blob Left, Blob Right);

    private static GrilleHit MeasureGrille(BlueprintAlignedView front, (float R, float G, float B) paint)
    {
        var w = front.Width;
        var h = front.Height;
        var dark = new float[w];
        var y0 = (int)(h * 0.44f);
        var y1 = (int)(h * 0.68f);
        var paintBri = (paint.R + paint.G + paint.B) / 3f;
        for (var x = 0; x < w; x++)
        {
            var n = 0;
            var d = 0;
            for (var y = y0; y <= y1; y++)
            {
                var i = y * w + x;
                if (!front.Mask[i]) continue;
                n++;
                var bri = (front.Rgb[i * 3] + front.Rgb[i * 3 + 1] + front.Rgb[i * 3 + 2]) / 3f;
                if (bri < Math.Min(78f, paintBri * 0.78f)) d++;
            }
            dark[x] = n == 0 ? 0f : d / (float)n;
        }

        var runs = new List<(int A, int B)>();
        var start = -1;
        for (var x = 0; x < w; x++)
        {
            var on = dark[x] >= 0.24f && x > w * 0.18f && x < w * 0.82f;
            if (on && start < 0) start = x;
            if ((!on || x == w - 1) && start >= 0)
            {
                var end = on ? x : x - 1;
                if (end - start > w * 0.04f) runs.Add((start, end));
                start = -1;
            }
        }

        Blob RunBlob(int a, int b)
        {
            var minY = h;
            var maxY = 0;
            var count = 0;
            for (var x = a; x <= b; x++)
            for (var y = y0; y <= y1; y++)
            {
                var i = y * w + x;
                if (!front.Mask[i]) continue;
                var bri = (front.Rgb[i * 3] + front.Rgb[i * 3 + 1] + front.Rgb[i * 3 + 2]) / 3f;
                if (bri >= 78f) continue;
                count++;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            return new Blob
            {
                U0 = a / (float)Math.Max(1, w - 1),
                U1 = b / (float)Math.Max(1, w - 1),
                V0 = minY / (float)Math.Max(1, h - 1),
                V1 = maxY / (float)Math.Max(1, h - 1),
                Count = count
            };
        }

        if (runs.Count >= 2)
        {
            var left = runs.Where(r => (r.A + r.B) * 0.5f < w * 0.50f).OrderByDescending(r => r.B - r.A).FirstOrDefault();
            var right = runs.Where(r => (r.A + r.B) * 0.5f > w * 0.50f).OrderByDescending(r => r.B - r.A).FirstOrDefault();
            if (left.B > left.A && right.B > right.A && right.A - left.B < w * 0.16f && (left.B - left.A) < w * 0.28f && (right.B - right.A) < w * 0.28f
                && PaintDivider(front, left.B, right.A, left.A, right.B, y0, y1))
            {
                var lb = RunBlob(left.A, left.B);
                var rb = RunBlob(right.A, right.B);
                var gold = GoldRim(front, lb) || GoldRim(front, rb);
                return new GrilleHit(true, true, "twin-kidney", gold ? "gold" : "chrome", lb, lb, rb);
            }
        }

        if (runs.Count == 1 && runs[0].B - runs[0].A > w * 0.28f)
        {
            var a = runs[0].A;
            var b = runs[0].B;
            var mid = (a + b) / 2;
            var gap = mid;
            var gapScore = 1f;
            for (var x = mid - w / 16; x <= mid + w / 16; x++)
            {
                if ((uint)x >= (uint)w) continue;
                if (dark[x] < gapScore) { gapScore = dark[x]; gap = x; }
            }
            var sideDark = 0f;
            var sideN = 0;
            for (var x = a; x <= b; x++)
            {
                if (Math.Abs(x - gap) < w * 0.04f) continue;
                sideDark += dark[x];
                sideN++;
            }
            var sideAvg = sideN == 0 ? 0f : sideDark / sideN;
            if (gapScore < 0.42f && sideAvg > gapScore + 0.12f && gap - a > w * 0.05f && b - gap > w * 0.05f
                && PaintDivider(front, gap - 2, gap + 2, a, b, y0, y1))
            {
                runs.Clear();
                runs.Add((a, gap - 1));
                runs.Add((gap + 1, b));
                var lb = RunBlob(a, gap - 1);
                var rb = RunBlob(gap + 1, b);
                var gold = GoldRim(front, lb) || GoldRim(front, rb);
                return new GrilleHit(true, true, "twin-kidney", gold ? "gold" : "chrome", lb, lb, rb);
            }
        }

        if (runs.Count == 0 || runs.Max(r => r.B - r.A) < w * 0.12f)
        {
            // Chrome kidneys can break into short dark runs. Recover them from the grille band.
            var leftA = -1; var leftB = -1; var rightA = -1; var rightB = -1;
            for (var x = (int)(w * 0.28f); x < (int)(w * 0.72f); x++)
            {
                if (dark[x] < 0.24f) continue;
                if (x < w * 0.50f)
                {
                    if (leftA < 0) leftA = x;
                    leftB = x;
                }
                else
                {
                    if (rightA < 0) rightA = x;
                    rightB = x;
                }
            }
            var centerDark = dark[Math.Clamp(w / 2, 0, w - 1)];
            if (leftA >= 0 && rightA >= 0 && centerDark < 0.22f && leftB - leftA > w * 0.06f && rightB - rightA > w * 0.06f
                && PaintDivider(front, leftB, rightA, leftA, rightB, y0, y1))
            {
                var lb = RunBlob(leftA, leftB);
                var rb = RunBlob(rightA, rightB);
                var gold = GoldRim(front, lb) || GoldRim(front, rb);
                return new GrilleHit(true, true, "twin-kidney", gold ? "gold" : "chrome", lb, lb, rb);
            }
        }

        if (runs.Count >= 2)
        {
            // A double-arch or sport grille is one opening. Two dark lobes without a painted divider stay one grille.
            var a = runs.Min(r => r.A);
            var b = runs.Max(r => r.B);
            runs.Clear();
            runs.Add((a, b));
        }

        if (runs.Count == 0) return default;
        var best = runs.OrderByDescending(r => r.B - r.A).First();
        var main = RunBlob(best.A, best.B);
        if (main.Width < 0.16f) return default;
        var chrome = BrightBorder(front, main);
        var style = chrome ? "double-arch" : main.V0 > 0.56f || HasLowerSlot(front, main) ? "split-sport" : "single-hex";
        return new GrilleHit(true, false, style, chrome ? "chrome" : "dark", main, main, main);
    }

    private static List<Blob> FindExhaustTips(BlueprintAlignedView rear)
    {
        var raw = Components(rear, (r, g, b, bri, sat) => bri < 58f || (bri > 150f && sat < 0.25f))
            .Where(c => c.V0 > 0.68f && c.Width is > 0.015f and < 0.10f && c.Height is > 0.015f and < 0.10f && c.Count is >= 8 and <= 220)
            .OrderBy(c => c.CenterU)
            .ToList();
        var kept = new List<Blob>();
        foreach (var tip in raw)
        {
            if (tip.CenterU is > 0.36f and < 0.64f) continue;
            if (kept.Any(k => Math.Abs(k.CenterU - tip.CenterU) < 0.045f))
                continue;
            if (kept.Count(k => (k.CenterU < 0.5f) == (tip.CenterU < 0.5f)) >= 2) continue;
            kept.Add(tip);
        }
        return kept;
    }

    private static Blob? HoodScoopBox(BlueprintAlignedView top, (float R, float G, float B) paint)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        var x0 = (int)(top.Width * 0.10f);
        var x1 = (int)(top.Width * 0.28f);
        var y0 = (int)(top.Height * 0.28f);
        var y1 = (int)(top.Height * 0.72f);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var i = y * top.Width + x;
            if (!top.Mask[i]) continue;
            var r = top.Rgb[i * 3];
            var g = top.Rgb[i * 3 + 1];
            var b = top.Rgb[i * 3 + 2];
            var bri = (r + g + b) / 3f;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            var dist = Math.Abs(r - paint.R) + Math.Abs(g - paint.G) + Math.Abs(b - paint.B);
            if (sat < 0.22f && bri is > 55f and < 130f && dist > 36f)
            {
                xs.Add(x);
                ys.Add(y);
            }
        }
        var box = PercentileBox(xs, ys, top.Width, top.Height);
        if (box.Count < 40 || box.Width is < 0.028f or > 0.12f || box.Height is < 0.14f or > 0.50f) return null;
        if (box.CenterU is < 0.16f or > 0.30f) return null;
        if (box.CenterV is < 0.32f or > 0.68f) return null;
        return box;
    }

    private static bool SideHasRoofRail(BlueprintAlignedView side)
    {
        var hits = 0;
        var cols = 0;
        var x0 = (int)(side.Width * 0.40f);
        var x1 = (int)(side.Width * 0.72f);
        for (var x = x0; x <= x1; x++)
        {
            var topY = -1;
            for (var y = 0; y < side.Height; y++)
            {
                if (!side.Mask[y * side.Width + x]) continue;
                topY = y;
                break;
            }
            if (topY < 0) continue;
            cols++;
            var glassY = -1;
            var limit = Math.Min(side.Height - 1, topY + Math.Max(8, side.Height / 4));
            var sawPaint = false;
            var glassRun = 0;
            for (var y = topY; y <= limit; y++)
            {
                var i = y * side.Width + x;
                if (!side.Mask[i]) { glassRun = 0; continue; }
                var r = side.Rgb[i * 3];
                var g = side.Rgb[i * 3 + 1];
                var b = side.Rgb[i * 3 + 2];
                var bri = (r + g + b) / 3f;
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                if (sat > 0.28f && bri > 55f) sawPaint = true;
                // A bright roof edge is only a highlight. The window is a taller glass band below the roof paint.
                if (sawPaint && bri > 148f && sat < 0.22f) glassRun++;
                else glassRun = 0;
                if (glassRun >= 6) { glassY = y - glassRun + 1; break; }
            }
            if (glassY < 0) continue;
            var railY = -1;
            for (var y = topY + 1; y < glassY - 2; y++)
            {
                var i = y * side.Width + x;
                if (!side.Mask[i]) continue;
                var r = side.Rgb[i * 3];
                var g = side.Rgb[i * 3 + 1];
                var b = side.Rgb[i * 3 + 2];
                var bri = (r + g + b) / 3f;
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                var darkRail = bri < 78f && sat > 0.25f;
                var chromeRail = bri > 145f && sat < 0.22f;
                if (darkRail || chromeRail) railY = y;
            }
            if (railY < 0) continue;
            var paint = 0;
            for (var y = railY + 1; y < glassY; y++)
            {
                var i = y * side.Width + x;
                if (!side.Mask[i]) continue;
                var r = side.Rgb[i * 3];
                var g = side.Rgb[i * 3 + 1];
                var b = side.Rgb[i * 3 + 2];
                var bri = (r + g + b) / 3f;
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                if (sat > 0.28f && bri > 60f) paint++;
            }
            // The rail sits on the roof. Body paint continues below it before the glass.
            if (glassY - railY >= 5 && paint >= 3) hits++;
        }
        return cols > 0 && hits > cols * 0.45f;
    }

    private static float WindowBelt(BlueprintAlignedView side)
    {
        var glassRows = new List<float>();
        for (var y = 0; y < side.Height; y++)
        {
            var glass = 0;
            var n = 0;
            for (var x = (int)(side.Width * 0.34f); x < (int)(side.Width * 0.72f); x++)
            {
                var i = y * side.Width + x;
                if (!side.Mask[i]) continue;
                n++;
                var r = side.Rgb[i * 3];
                var g = side.Rgb[i * 3 + 1];
                var b = side.Rgb[i * 3 + 2];
                var bri = (r + g + b) / 3f;
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                if (bri > 150f && sat < 0.28f) glass++;
            }
            var v = y / (float)Math.Max(1, side.Height - 1);
            if (v is < 0.18f or > 0.58f) continue;
            if (n > 0 && glass > n * 0.35f)
                glassRows.Add(v);
        }
        return glassRows.Count == 0 ? 0.50f : glassRows.Max();
    }

    private static Blob MeasureContrast(BlueprintAlignedView view, (float R, float G, float B) paint, float u0, float u1, float v0, float v1)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        var paintBri = (paint.R + paint.G + paint.B) / 3f;
        var x0 = (int)(u0 * (view.Width - 1));
        var x1 = (int)(u1 * (view.Width - 1));
        var y0 = (int)(v0 * (view.Height - 1));
        var y1 = (int)(v1 * (view.Height - 1));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            var i = y * view.Width + x;
            if (!view.Mask[i]) continue;
            var r = view.Rgb[i * 3];
            var g = view.Rgb[i * 3 + 1];
            var b = view.Rgb[i * 3 + 2];
            var bri = (r + g + b) / 3f;
            var dist = Math.Abs(r - paint.R) + Math.Abs(g - paint.G) + Math.Abs(b - paint.B);
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            if (bri > 188f) continue;
            if (dist > 36f || bri < paintBri - 16f || sat < 0.22f)
            {
                xs.Add(x);
                ys.Add(y);
            }
        }
        return PercentileBox(xs, ys, view.Width, view.Height);
    }

    private static Blob MeasureGreyHousing(BlueprintAlignedView view, (float R, float G, float B) paint, float u0, float u1, float v0, float v1)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        var x0 = (int)(u0 * (view.Width - 1));
        var x1 = (int)(u1 * (view.Width - 1));
        var y0 = (int)(v0 * (view.Height - 1));
        var y1 = (int)(v1 * (view.Height - 1));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            var i = y * view.Width + x;
            if (!view.Mask[i]) continue;
            var r = view.Rgb[i * 3];
            var g = view.Rgb[i * 3 + 1];
            var b = view.Rgb[i * 3 + 2];
            var bri = (r + g + b) / 3f;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            var dist = Math.Abs(r - paint.R) + Math.Abs(g - paint.G) + Math.Abs(b - paint.B);
            if (sat < 0.34f && bri is > 28f and < 150f && dist > 24f)
            {
                xs.Add(x);
                ys.Add(y);
            }
        }
        return PercentileBox(xs, ys, view.Width, view.Height);
    }

    private static Blob MeasureDarkHousing(BlueprintAlignedView view, (float R, float G, float B) paint, float u0, float u1, float v0, float v1)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        var x0 = (int)(u0 * (view.Width - 1));
        var x1 = (int)(u1 * (view.Width - 1));
        var y0 = (int)(v0 * (view.Height - 1));
        var y1 = (int)(v1 * (view.Height - 1));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            var i = y * view.Width + x;
            if (!view.Mask[i]) continue;
            var r = view.Rgb[i * 3];
            var g = view.Rgb[i * 3 + 1];
            var b = view.Rgb[i * 3 + 2];
            var bri = (r + g + b) / 3f;
            var dist = Math.Abs(r - paint.R) + Math.Abs(g - paint.G) + Math.Abs(b - paint.B);
            if (bri < 92f && dist > 22f)
            {
                xs.Add(x);
                ys.Add(y);
            }
        }
        return PercentileBox(xs, ys, view.Width, view.Height);
    }

    private static Blob LampCore(Blob box)
    {
        var cu = box.CenterU;
        var cv = box.CenterV;
        var halfW = Math.Min(box.Width, 0.10f) * 0.5f;
        var halfH = Math.Min(box.Height, 0.07f) * 0.5f;
        return new Blob
        {
            U0 = cu - halfW,
            U1 = cu + halfW,
            V0 = cv - halfH,
            V1 = cv + halfH,
            Count = box.Count
        };
    }

    private static Blob MeasureBand(BlueprintAlignedView view, (float R, float G, float B) paint, float u0, float u1, float v0, float v1, bool dark)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        var paintBri = (paint.R + paint.G + paint.B) / 3f;
        var x0 = (int)(u0 * (view.Width - 1));
        var x1 = (int)(u1 * (view.Width - 1));
        var y0 = (int)(Math.Clamp(v0, 0f, 1f) * (view.Height - 1));
        var y1 = (int)(Math.Clamp(v1, 0f, 1f) * (view.Height - 1));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            var i = y * view.Width + x;
            if (!view.Mask[i]) continue;
            var bri = (view.Rgb[i * 3] + view.Rgb[i * 3 + 1] + view.Rgb[i * 3 + 2]) / 3f;
            if (dark ? bri < Math.Min(72f, paintBri * 0.7f) : bri > 90f)
            {
                xs.Add(x);
                ys.Add(y);
            }
        }
        return PercentileBox(xs, ys, view.Width, view.Height);
    }

    private static Blob PercentileBox(List<int> xs, List<int> ys, int w, int h)
    {
        if (xs.Count < 8) return new Blob();
        xs.Sort();
        ys.Sort();
        int At(List<int> values, float t) => values[Math.Clamp((int)(t * (values.Count - 1)), 0, values.Count - 1)];
        return new Blob
        {
            U0 = At(xs, 0.08f) / (float)Math.Max(1, w - 1),
            U1 = At(xs, 0.92f) / (float)Math.Max(1, w - 1),
            V0 = At(ys, 0.10f) / (float)Math.Max(1, h - 1),
            V1 = At(ys, 0.90f) / (float)Math.Max(1, h - 1),
            Count = xs.Count
        };
    }

    private static (float U0, float U1) SilhouetteSpan(BlueprintAlignedView view, float v)
    {
        var y = Math.Clamp((int)(v * (view.Height - 1)), 0, view.Height - 1);
        var min = view.Width;
        var max = 0;
        for (var x = 0; x < view.Width; x++)
        {
            if (!view.Mask[y * view.Width + x]) continue;
            if (x < min) min = x;
            if (x > max) max = x;
        }
        if (max <= min) return (0.16f, 0.84f);
        return (min / (float)(view.Width - 1) + 0.04f, max / (float)(view.Width - 1) - 0.04f);
    }

    private static float[] ColumnTops(BlueprintAlignedView side)
    {
        var tops = new float[side.Width];
        for (var x = 0; x < side.Width; x++)
        {
            tops[x] = 1f;
            for (var y = 0; y < side.Height; y++)
            {
                if (!side.Mask[y * side.Width + x]) continue;
                tops[x] = y / (float)Math.Max(1, side.Height - 1);
                break;
            }
        }
        return tops;
    }

    private static float SampleTop(float[] tops, float u)
    {
        var x = Math.Clamp((int)MathF.Round(u * (tops.Length - 1)), 0, tops.Length - 1);
        return tops[x];
    }

    private static bool HasLowerSlot(BlueprintAlignedView front, Blob grille)
    {
        var y = Math.Clamp((int)((grille.V1 + 0.06f) * (front.Height - 1)), 0, front.Height - 1);
        var dark = 0;
        var n = 0;
        for (var x = (int)(front.Width * 0.30f); x <= (int)(front.Width * 0.70f); x++)
        {
            var i = y * front.Width + x;
            if (!front.Mask[i]) continue;
            n++;
            if ((front.Rgb[i * 3] + front.Rgb[i * 3 + 1] + front.Rgb[i * 3 + 2]) / 3f < 70f) dark++;
        }
        return n > 0 && dark > n * 0.28f;
    }

    private static bool PaintDivider(BlueprintAlignedView front, int gap0, int gap1, int leftA, int rightB, int y0, int y1)
    {
        if (gap1 < gap0) (gap0, gap1) = (gap1, gap0);
        var leftX = Math.Clamp((leftA + gap0) / 2, 0, front.Width - 1);
        var rightX = Math.Clamp((gap1 + rightB) / 2, 0, front.Width - 1);
        var rows = 0;
        var brighter = 0;
        var deltas = new List<float>();
        for (var y = y0; y <= y1; y++)
        {
            if (!DarkAt(front, leftX, y) || !DarkAt(front, rightX, y)) continue;
            var gapBri = 0f;
            var gapN = 0;
            for (var x = Math.Max(0, gap0); x <= Math.Min(front.Width - 1, gap1); x++)
            {
                var i = y * front.Width + x;
                if (!front.Mask[i]) continue;
                gapBri += (front.Rgb[i * 3] + front.Rgb[i * 3 + 1] + front.Rgb[i * 3 + 2]) / 3f;
                gapN++;
            }
            if (gapN == 0) continue;
            gapBri /= gapN;
            var leftBri = BrightnessAt(front, leftX, y);
            var rightBri = BrightnessAt(front, rightX, y);
            rows++;
            deltas.Add(gapBri - 0.5f * (leftBri + rightBri));
            // A kidney divider is a lighter strip between two dark openings. Grille mesh stays dark across the middle.
            if (gapBri > leftBri + 10f && gapBri > rightBri + 10f) brighter++;
        }
        if (rows < 6 || deltas.Count == 0) return false;
        deltas.Sort();
        var median = deltas[deltas.Count / 2];
        return brighter > rows * 0.55f && median > 13f;
    }

    private static float BrightnessAt(BlueprintAlignedView view, int x, int y)
    {
        var i = y * view.Width + x;
        return (view.Rgb[i * 3] + view.Rgb[i * 3 + 1] + view.Rgb[i * 3 + 2]) / 3f;
    }

    private static bool DarkAt(BlueprintAlignedView view, int x, int y)
    {
        if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) return false;
        var i = y * view.Width + x;
        if (!view.Mask[i]) return false;
        return (view.Rgb[i * 3] + view.Rgb[i * 3 + 1] + view.Rgb[i * 3 + 2]) / 3f < 78f;
    }

    private static List<Blob> FindHoodVents(BlueprintAlignedView top, (float R, float G, float B) paint)
    {
        var paintBri = (paint.R + paint.G + paint.B) / 3f;
        var blobs = new List<Blob>();
        foreach (var band in new[] { (0.24f, 0.44f), (0.56f, 0.78f) })
        {
            var box = MeasureDarkSlot(top, paint, 0.14f, 0.36f, band.Item1, band.Item2);
            var area = top.Width * top.Height;
            var minCount = Math.Max(12, area / 18000);
            var maxCount = Math.Max(280, area / 400);
            if (box.Count >= minCount && box.Count <= maxCount && box.Width is > 0.03f and < 0.20f && box.Height is > 0.02f and < 0.18f)
                blobs.Add(box);
        }
        return blobs;
    }

    private static Blob MeasureDarkSlot(BlueprintAlignedView top, (float R, float G, float B) paint, float u0, float u1, float v0, float v1)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        var paintBri = (paint.R + paint.G + paint.B) / 3f;
        var x0 = (int)(u0 * (top.Width - 1));
        var x1 = (int)(u1 * (top.Width - 1));
        var y0 = (int)(v0 * (top.Height - 1));
        var y1 = (int)(v1 * (top.Height - 1));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if ((uint)x >= (uint)top.Width || (uint)y >= (uint)top.Height) continue;
            var i = y * top.Width + x;
            if (!top.Mask[i]) continue;
            var r = top.Rgb[i * 3];
            var g = top.Rgb[i * 3 + 1];
            var b = top.Rgb[i * 3 + 2];
            var bri = (r + g + b) / 3f;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            if (bri < Math.Min(78f, paintBri - 22f) && sat < 0.42f)
            {
                xs.Add(x);
                ys.Add(y);
            }
        }
        return PercentileBox(xs, ys, top.Width, top.Height);
    }

    private static Blob MeasureYellow(BlueprintAlignedView view, float u0, float u1, float v0, float v1)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        var x0 = (int)(u0 * (view.Width - 1));
        var x1 = (int)(u1 * (view.Width - 1));
        var y0 = (int)(v0 * (view.Height - 1));
        var y1 = (int)(v1 * (view.Height - 1));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            var i = y * view.Width + x;
            if (!view.Mask[i]) continue;
            var r = view.Rgb[i * 3];
            var g = view.Rgb[i * 3 + 1];
            var b = view.Rgb[i * 3 + 2];
            if (r > 140 && g > 100 && b < 100 && r > b + 40 && g > b + 20)
            {
                xs.Add(x);
                ys.Add(y);
            }
        }
        return PercentileBox(xs, ys, view.Width, view.Height);
    }

    private static bool GoldRim(BlueprintAlignedView view, Blob blob)
    {
        var gold = 0;
        var n = 0;
        var x0 = (int)(blob.U0 * (view.Width - 1));
        var x1 = (int)(blob.U1 * (view.Width - 1));
        var y0 = (int)(blob.V0 * (view.Height - 1));
        var y1 = (int)(blob.V1 * (view.Height - 1));
        for (var y = y0 - 3; y <= y1 + 3; y++)
        for (var x = x0 - 3; x <= x1 + 3; x++)
        {
            if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
            var i = y * view.Width + x;
            if (!view.Mask[i]) continue;
            var r = view.Rgb[i * 3];
            var g = view.Rgb[i * 3 + 1];
            var b = view.Rgb[i * 3 + 2];
            n++;
            if (r > 120 && g > 90 && b < 120 && r > b + 20 && g > b + 8) gold++;
        }
        return n > 0 && gold > n * 0.03f;
    }

    private static bool BrightBorder(BlueprintAlignedView view, Blob blob)
    {
        var bright = 0;
        var n = 0;
        var x0 = (int)(blob.U0 * (view.Width - 1));
        var x1 = (int)(blob.U1 * (view.Width - 1));
        var y0 = (int)(blob.V0 * (view.Height - 1));
        var y1 = (int)(blob.V1 * (view.Height - 1));
        var rimRows = 0;
        // The chrome surround can sit just above the dark opening after a legend crop.
        var lookUp = Math.Max(4, view.Height / 18);
        for (var y = Math.Max(0, y0 - lookUp); y <= Math.Min(view.Height - 1, y1 + 2); y++)
        {
            var rowBright = 0;
            var rowN = 0;
            for (var x = x0; x <= x1; x++)
            {
                if ((uint)x >= (uint)view.Width) continue;
                var i = y * view.Width + x;
                if (!view.Mask[i]) continue;
                var r = view.Rgb[i * 3];
                var g = view.Rgb[i * 3 + 1];
                var b = view.Rgb[i * 3 + 2];
                var bri = (r + g + b) / 3f;
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                n++;
                rowN++;
                if (bri > 140f && sat < 0.28f) { bright++; rowBright++; }
            }
            if (rowN > 0 && rowBright > rowN * 0.35f) rimRows++;
        }
        return n > 0 && bright > n * 0.03f && rimRows >= 2;
    }

    private static Blob? FindSideBlob(BlueprintAlignedView side, float u0, float u1, float v0, float v1)
    {
        return Components(side, (r, g, b, bri, sat) => bri < 100f)
            .Where(c => c.CenterU > u0 && c.CenterU < u1 && c.CenterV > v0 && c.CenterV < v1 && c.Count >= 8)
            .OrderByDescending(c => c.Count)
            .FirstOrDefault();
    }

    private static BlueprintFixtureSpec Box(string kind, string side, string view, string style, string finish, Blob blob) => new()
    {
        Kind = kind, Side = side, View = view, Style = style, Finish = finish,
        U0 = blob.U0, V0 = blob.V0, U1 = blob.U1, V1 = blob.V1
    };

    private static (float R, float G, float B) Parse(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length < 7) return (74, 106, 136);
        return (Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));
    }

    private sealed class Blob
    {
        public float U0, V0, U1, V1;
        public int Count;
        public float CenterU => (U0 + U1) * 0.5f;
        public float CenterV => (V0 + V1) * 0.5f;
        public float Width => U1 - U0;
        public float Height => V1 - V0;
    }

    private static List<Blob> Components(BlueprintAlignedView view, Func<byte, byte, byte, float, float, bool> match)
    {
        var w = view.Width;
        var h = view.Height;
        var seen = new bool[w * h];
        var blobs = new List<Blob>();
        var qx = new int[w * h];
        var qy = new int[w * h];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var start = y * w + x;
            if (seen[start] || !view.Mask[start]) continue;
            var r = view.Rgb[start * 3];
            var g = view.Rgb[start * 3 + 1];
            var b = view.Rgb[start * 3 + 2];
            var bri = (r + g + b) / 3f;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            if (!match(r, g, b, bri, sat)) continue;

            var head = 0;
            var tail = 0;
            qx[tail] = x;
            qy[tail] = y;
            tail++;
            seen[start] = true;
            var minX = x;
            var maxX = x;
            var minY = y;
            var maxY = y;
            var count = 0;
            while (head < tail)
            {
                var cx = qx[head];
                var cy = qy[head];
                head++;
                count++;
                if (cx < minX) minX = cx;
                if (cx > maxX) maxX = cx;
                if (cy < minY) minY = cy;
                if (cy > maxY) maxY = cy;
                for (var oy = -1; oy <= 1; oy++)
                for (var ox = -1; ox <= 1; ox++)
                {
                    if (ox == 0 && oy == 0) continue;
                    var nx = cx + ox;
                    var ny = cy + oy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    var ni = ny * w + nx;
                    if (seen[ni] || !view.Mask[ni]) continue;
                    var nr = view.Rgb[ni * 3];
                    var ng = view.Rgb[ni * 3 + 1];
                    var nb = view.Rgb[ni * 3 + 2];
                    var nbri = (nr + ng + nb) / 3f;
                    var nmax = Math.Max(nr, Math.Max(ng, nb));
                    var nmin = Math.Min(nr, Math.Min(ng, nb));
                    var nsat = nmax == 0 ? 0f : (nmax - nmin) / (float)nmax;
                    if (!match(nr, ng, nb, nbri, nsat)) continue;
                    seen[ni] = true;
                    qx[tail] = nx;
                    qy[tail] = ny;
                    tail++;
                }
            }
            if (count < 6) continue;
            blobs.Add(new Blob
            {
                U0 = minX / (float)Math.Max(1, w - 1),
                V0 = minY / (float)Math.Max(1, h - 1),
                U1 = maxX / (float)Math.Max(1, w - 1),
                V1 = maxY / (float)Math.Max(1, h - 1),
                Count = count
            });
        }
        return blobs;
    }
}
