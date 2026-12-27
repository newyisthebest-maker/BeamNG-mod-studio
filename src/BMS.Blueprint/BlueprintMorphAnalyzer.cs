// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BMS.Blueprint;

/// <summary>
/// Measures a 4-view car blueprint. Rejects blank images, UI screenshots, and anything that is not a car sheet.
/// </summary>
public static class BlueprintMorphAnalyzer
{
    public static bool DetectIsFourViewBlueprint(string path) =>
        BlueprintFourViewDetector.DetectIsFourViewBlueprint(path);

    public static bool LooksLikeFourViewBlueprint(string path) => DetectIsFourViewBlueprint(path);

    public static BlueprintMorphTarget Analyze(string path)
    {
        using var image = BlueprintFourViewDetector.LoadSheet(path);
        if (!BlueprintFourViewDetector.Detect(image))
            throw new InvalidOperationException("This image is not a 4-view car blueprint. Upload a light sheet with side, front, top, and rear views.");

        var w = image.Width;
        var h = image.Height;
        var mask = BlueprintFourViewDetector.BuildCarMask(image);
        var views = QuadrantViews(mask, w, h);
        if (views.Count < 4)
            views = Components(mask, w, h);
        if (views.Count < 4)
            throw new InvalidOperationException("Could not find four car views on this blueprint sheet.");

        var side = views.Where(v => v.Aspect >= 1.35f).OrderByDescending(v => v.Wheels * 2f + v.Aspect).FirstOrDefault()
            ?? views.OrderByDescending(v => v.Aspect).First();
        var top = views.Where(v => v != side && v.Aspect >= 1.20f).OrderByDescending(v => v.Aspect).FirstOrDefault()
            ?? views.Where(v => v != side).OrderByDescending(v => v.W * v.H).First();
        var narrow = views.Where(v => v != side && v != top).OrderBy(v => v.Cy).ToList();
        if (narrow.Count < 2)
            throw new InvalidOperationException("The front and rear views of the car blueprint are missing.");
        var front = narrow[0];
        var rear = narrow[1];
        var paint = SamplePaint(image, mask, w, h, side, top);

        OrientNoseLeft(mask, w, side);
        OrientNoseLeft(mask, w, top);

        var rawTop = ColumnTop(mask, w, side);
        var rawBot = ColumnBottom(mask, w, side);
        var rawProfile = ProfileFromColumns(rawTop, rawBot, side);
        var spoilerHint = DetectSpoiler(rawProfile, 0.78f);
        var cleanMask = OpenSideMask(mask, w, h, side);
        var sideTop = ColumnTop(cleanMask, w, side);
        var sideBot = ColumnBottom(cleanMask, w, side);
        var bodyHeightPx = BodyHeightPx(cleanMask, w, side, sideTop, sideBot);
        var arches = DetectWheelLobes(sideBot, side.H);
        if (arches.Count < 2)
            arches = DetectArches(sideBot, side.H);
        arches = arches.Where(a => a.Radius >= side.H * 0.16f && a.Radius <= side.H * 0.48f).ToList();
        if (arches.Count < 2)
        {
            // Watermark cleanup can soften the wheel circles. Use typical axle stations and a sedan wheel.
            arches.Clear();
            arches.Add((side.X0 + side.W * 0.22f, side.H * 0.30f));
            arches.Add((side.X0 + side.W * 0.78f, side.H * 0.30f));
        }

        var radiusPx = arches.Average(a => a.Radius);
        if (radiusPx < side.H * 0.12f || radiusPx > side.H * 0.46f)
            radiusPx = side.H * 0.30f;
        // Start from a passenger-car wheel. A tall side box alone is not an SUV.
        var radiusM = 0.33f;
        var mpp = radiusM / Math.Max(4f, radiusPx);
        var length = side.W * mpp;
        var height = Math.Max(8f, bodyHeightPx) * mpp;
        if (height > 1.72f && height / Math.Max(0.2f, length) > 0.40f)
        {
            radiusM = 0.38f;
            mpp = radiusM / Math.Max(4f, radiusPx);
            length = side.W * mpp;
            height = Math.Max(8f, bodyHeightPx) * mpp;
        }
        var aspect = length / Math.Max(0.2f, height);
        if (aspect < 2.35f || aspect > 4.05f)
        {
            // A leftover dimension line or a missed wheel must not stretch the artist car to the clamp ceiling.
            height = height > 1.58f ? 1.62f : 1.46f;
            mpp = height / Math.Max(1f, side.H);
            length = side.W * mpp;
            radiusM = Math.Clamp(radiusPx * mpp, 0.28f, 0.40f);
        }
        var width = Math.Max(BodyWidthPx(mask, w, front, horizontal: true), BodyWidthPx(mask, w, rear, horizontal: true)) * mpp;
        var topWidth = BodyWidthPx(mask, w, top, horizontal: top.W < top.H) * (side.W / (float)Math.Max(1, Math.Max(top.W, top.H))) * mpp;
        if (topWidth > 1.35f && topWidth < 2.35f)
            width = topWidth;
        else if (width > 2.35f)
            width = 2.05f;

        length = Math.Clamp(length, 2.6f, 6.6f);
        width = Math.Clamp(width, 1.35f, 2.45f);
        height = Math.Clamp(height, 1.05f, 2.35f);

        const int stations = 64;
        var topZ = new float[stations];
        var half = new float[stations];
        for (var i = 0; i < stations; i++)
        {
            var u = i / (float)(stations - 1);
            var sx = side.X0 + (int)Math.Round(u * (side.W - 1));
            var tx = top.X0 + (int)Math.Round(u * (top.W - 1));
            topZ[i] = (side.Y1 - sideTop[sx]) * mpp;
            half[i] = HalfAt(mask, w, top, tx) * (side.W / (float)Math.Max(1, top.W)) * mpp;
        }
        Smooth(topZ, 7);
        Smooth(half, 7);
        for (var i = 0; i < stations; i++)
        {
            topZ[i] = Math.Clamp(topZ[i], 0.2f, height * 1.05f);
            half[i] = Math.Clamp(half[i], width * 0.16f, width * 0.54f);
        }

        var frontU = (arches[0].Center - side.X0) / Math.Max(1f, side.W - 1);
        var rearU = (arches[1].Center - side.X0) / Math.Max(1f, side.W - 1);
        if (rearU < frontU) (frontU, rearU) = (rearU, frontU);
        frontU = Math.Clamp(frontU, 0.08f, 0.42f);
        rearU = Math.Clamp(rearU, 0.55f, 0.92f);

        var landmarks = Landmarks(topZ);
        var spoiler = spoilerHint || DetectSpoiler(rawProfile, landmarks.Trunk) || DetectSpoiler(topZ, landmarks.Trunk);
        var clearance = GroundClearance(sideBot, side, bodyHeightPx);
        var hint = HintFromFile(path);
        var body = hint.BodyClass ?? Classify(length, height, landmarks, topZ, spoiler, clearance);
        var preferred = hint.PreferredId ?? PreferredFor(body, spoiler);
        if (body is "SUV" or "Pickup")
        {
            var suvRadius = 0.38f;
            var scale = suvRadius / radiusM;
            radiusM = suvRadius;
            length = Math.Clamp(length * scale, 2.6f, 6.6f);
            width = Math.Clamp(width * scale, 1.35f, 2.45f);
            height = Math.Clamp(height * scale, 1.05f, 2.35f);
            for (var i = 0; i < stations; i++)
            {
                topZ[i] = Math.Clamp(topZ[i] * scale, 0.2f, height * 1.05f);
                half[i] = Math.Clamp(half[i] * scale, width * 0.16f, width * 0.54f);
            }
        }
        var hoodZ = Sample(topZ, Math.Clamp(landmarks.Windshield * 0.55f, 0.04f, 0.3f));
        var roofZ = topZ.Max();
        var trunkZ = Sample(topZ, Math.Clamp(landmarks.Trunk + 0.04f, 0.7f, 0.96f));
        return new BlueprintMorphTarget
        {
            Length = length,
            Width = width,
            Height = height,
            WheelbaseRatio = rearU - frontU,
            FrontOverhangRatio = frontU,
            RearOverhangRatio = 1f - rearU,
            HoodHeightRatio = hoodZ / Math.Max(0.2f, height),
            WindshieldBaseY = landmarks.Windshield,
            RoofStartY = landmarks.RoofStart,
            RoofEndY = landmarks.RoofEnd,
            RoofHeightRatio = roofZ / Math.Max(0.2f, height),
            TrunkHeightRatio = trunkZ / Math.Max(0.2f, height),
            FrontAxleY = frontU,
            RearAxleY = rearU,
            WheelRadius = radiusM,
            Track = width * 0.86f,
            HasRearSpoiler = spoiler,
            BodyClass = body,
            PreferredVehicle = preferred,
            SportTrim = spoiler || body is "SportSedan" or "SportsCar",
            PaintHex = paint,
            TargetTopZ = topZ,
            TargetHalfWidth = half
        };
    }

    private static List<ViewBox> QuadrantViews(bool[] mask, int w, int h)
    {
        var views = new List<ViewBox>();
        foreach (var q in BlueprintFourViewDetector.MeasureQuadrants(mask, w, h))
        {
            if (q.Pixels < 40 || q.W < 18 || q.H < 12) continue;
            if (!LargestClusterBox(mask, w, h, q, out var box)) continue;
            box.Wheels = CountWheelDips(mask, w, box);
            views.Add(box);
        }
        return views;
    }

    private sealed class ViewBox
    {
        public int X0, Y0, X1, Y1;
        public int W => X1 - X0 + 1;
        public int H => Y1 - Y0 + 1;
        public float Aspect => W / (float)Math.Max(1, H);
        public float Cy => (Y0 + Y1) * 0.5f;
        public int Wheels;
    }

    private static List<ViewBox> Components(bool[] mask, int w, int h)
    {
        var seen = new bool[mask.Length];
        var found = new List<ViewBox>();
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var start = y * w + x;
                if (!mask[start] || seen[start]) continue;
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
                var area = 0;
                while (head < tail)
                {
                    var cx = qx[head];
                    var cy = qy[head];
                    head++;
                    area++;
                    minX = Math.Min(minX, cx);
                    maxX = Math.Max(maxX, cx);
                    minY = Math.Min(minY, cy);
                    maxY = Math.Max(maxY, cy);
                    for (var oy = -1; oy <= 1; oy++)
                    {
                        for (var ox = -1; ox <= 1; ox++)
                        {
                            if (ox == 0 && oy == 0) continue;
                            var nx = cx + ox;
                            var ny = cy + oy;
                            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                            var ni = ny * w + nx;
                            if (!mask[ni] || seen[ni]) continue;
                            seen[ni] = true;
                            qx[tail] = nx;
                            qy[tail] = ny;
                            tail++;
                        }
                    }
                }

                if (area < Math.Max(80, w * h / 400)) continue;
                var box = new ViewBox { X0 = minX, Y0 = minY, X1 = maxX, Y1 = maxY };
                if (box.W < 24 || box.H < 16) continue;
                box.Wheels = CountWheelDips(mask, w, box);
                found.Add(box);
            }
        }

        return found.OrderByDescending(v => v.W * v.H).Take(6).ToList();
    }

    private static int CountWheelDips(bool[] mask, int w, ViewBox box)
    {
        var bot = ColumnBottom(mask, w, box);
        var baseY = Median(bot.Where(v => v >= 0).Select(v => (float)v).ToArray());
        var dips = 0;
        var inside = false;
        for (var x = box.X0; x <= box.X1; x++)
        {
            var raised = bot[x] >= 0 && bot[x] < baseY - Math.Max(3, box.H * 0.04f);
            if (raised && !inside) dips++;
            inside = raised;
        }
        return dips;
    }

    private static void OrientNoseLeft(bool[] mask, int w, ViewBox box)
    {
        float HeightAt(int x0, int x1)
        {
            var sum = 0f;
            var n = 0;
            for (var x = x0; x <= x1; x++)
            {
                var top = -1;
                var bot = -1;
                for (var y = box.Y0; y <= box.Y1; y++)
                {
                    if (!mask[y * w + x]) continue;
                    if (top < 0) top = y;
                    bot = y;
                }
                if (top >= 0)
                {
                    sum += bot - top;
                    n++;
                }
            }
            return n == 0 ? 0 : sum / n;
        }

        var left = HeightAt(box.X0, box.X0 + Math.Max(2, box.W / 8));
        var right = HeightAt(box.X1 - Math.Max(2, box.W / 8), box.X1);
        if (right + 1f < left)
        {
            // Nose is on the right. Mirror the mask columns inside this view so later samples read front-to-rear.
            for (var y = box.Y0; y <= box.Y1; y++)
            {
                var row = y * w;
                for (var x = 0; x < box.W / 2; x++)
                {
                    var a = row + box.X0 + x;
                    var b = row + box.X1 - x;
                    (mask[a], mask[b]) = (mask[b], mask[a]);
                }
            }
        }
    }

    private static int[] ColumnTop(bool[] mask, int w, ViewBox box)
    {
        var top = new int[box.X1 + 1];
        Array.Fill(top, -1);
        for (var x = box.X0; x <= box.X1; x++)
        {
            for (var y = box.Y0; y <= box.Y1; y++)
            {
                if (!mask[y * w + x]) continue;
                top[x] = y;
                break;
            }
        }
        FillMissing(top, box);
        return top;
    }

    private static int[] ColumnBottom(bool[] mask, int w, ViewBox box)
    {
        var bot = new int[box.X1 + 1];
        Array.Fill(bot, -1);
        for (var x = box.X0; x <= box.X1; x++)
        {
            for (var y = box.Y1; y >= box.Y0; y--)
            {
                if (!mask[y * w + x]) continue;
                bot[x] = y;
                break;
            }
        }
        FillMissing(bot, box);
        return bot;
    }

    private static void FillMissing(int[] values, ViewBox box)
    {
        var last = box.Y0;
        for (var x = box.X0; x <= box.X1; x++)
        {
            if (values[x] < 0) values[x] = last;
            else last = values[x];
        }
    }

    private static bool LargestClusterBox(bool[] mask, int w, int h, BlueprintFourViewDetector.Quadrant q, out ViewBox box)
    {
        box = new ViewBox();
        var x0 = Math.Clamp(q.X0, 0, w - 1);
        var x1 = Math.Clamp(q.X1, 0, w - 1);
        var y0 = Math.Clamp(q.Y0, 0, h - 1);
        var y1 = Math.Clamp(q.Y1, 0, h - 1);
        var seen = new bool[w * h];
        var bestArea = 0;
        var best = (X0: x1, Y0: y1, X1: x0, Y1: y0);
        var qx = new int[Math.Max(1, (x1 - x0 + 1) * (y1 - y0 + 1))];
        var qy = new int[qx.Length];
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var start = y * w + x;
                if (!mask[start] || seen[start]) continue;
                var head = 0;
                var tail = 0;
                qx[tail] = x;
                qy[tail] = y;
                tail++;
                seen[start] = true;
                var area = 0;
                var minX = x;
                var maxX = x;
                var minY = y;
                var maxY = y;
                while (head < tail)
                {
                    var cx = qx[head];
                    var cy = qy[head];
                    head++;
                    area++;
                    minX = Math.Min(minX, cx);
                    maxX = Math.Max(maxX, cx);
                    minY = Math.Min(minY, cy);
                    maxY = Math.Max(maxY, cy);
                    for (var oy = -1; oy <= 1; oy++)
                    for (var ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oy == 0) continue;
                        var nx = cx + ox;
                        var ny = cy + oy;
                        if (nx < x0 || nx > x1 || ny < y0 || ny > y1) continue;
                        var ni = ny * w + nx;
                        if (!mask[ni] || seen[ni]) continue;
                        seen[ni] = true;
                        qx[tail] = nx;
                        qy[tail] = ny;
                        tail++;
                    }
                }
                if (area <= bestArea) continue;
                bestArea = area;
                best = (minX, minY, maxX, maxY);
            }
        }
        if (bestArea < 40) return false;
        box = new ViewBox { X0 = best.X0, Y0 = best.Y0, X1 = best.X1, Y1 = best.Y1 };
        return box.W >= 18 && box.H >= 12;
    }

    /// <summary>
    /// Side-view wheels hang below the rocker, so the two lowest lobes are the axles.
    /// Nose and tail tips rise, and must not be treated as wheel arches.
    /// </summary>
    private static List<(float Center, float Radius)> DetectWheelLobes(int[] bot, int height)
    {
        var usable = bot.Where(v => v >= 0).Select(v => (float)v).ToArray();
        var lobes = new List<(float Center, float Radius)>();
        if (usable.Length < 8) return lobes;
        var rocker = Median(usable);
        var drop = Math.Max(4f, height * 0.045f);
        var start = -1;
        for (var x = 0; x < bot.Length; x++)
        {
            var wheel = bot[x] >= 0 && bot[x] > rocker + drop;
            if (wheel && start < 0) start = x;
            if (!wheel && start >= 0)
            {
                AddLobe(lobes, bot, start, x - 1, rocker);
                start = -1;
            }
        }
        if (start >= 0) AddLobe(lobes, bot, start, bot.Length - 1, rocker);
        return lobes.OrderByDescending(l => l.Radius).Take(2).OrderBy(l => l.Center).ToList();
    }

    private static void AddLobe(List<(float Center, float Radius)> lobes, int[] bot, int start, int end, float rocker)
    {
        if (end - start < 4) return;
        var deepest = rocker;
        for (var x = start; x <= end; x++)
            if (bot[x] > deepest) deepest = bot[x];
        var radius = Math.Max((end - start + 1) * 0.5f, deepest - rocker);
        lobes.Add(((start + end) * 0.5f, radius));
    }

    private static List<(float Center, float Radius)> DetectArches(int[] bot, int height)
    {
        var usable = bot.Where(v => v >= 0).Select(v => (float)v).ToArray();
        var arches = new List<(float Center, float Radius)>();
        if (usable.Length < 8) return arches;
        var baseY = Median(usable);
        var start = -1;
        for (var x = 0; x < bot.Length; x++)
        {
            var raised = bot[x] >= 0 && bot[x] < baseY - Math.Max(3, height * 0.035f);
            if (raised && start < 0) start = x;
            if (!raised && start >= 0)
            {
                if (x - start > bot.Length * 0.03f)
                    arches.Add(((start + x - 1) * 0.5f, (x - start) * 0.5f));
                start = -1;
            }
        }
        if (start >= 0 && bot.Length - start > bot.Length * 0.03f)
            arches.Add(((start + bot.Length - 1) * 0.5f, (bot.Length - start) * 0.5f));
        return arches.OrderByDescending(a => a.Radius).Take(2).OrderBy(a => a.Center).ToList();
    }

    /// <summary>Body width in pixels, ignoring mirror tips that stick out past the doors.</summary>
    private static float BodyWidthPx(bool[] mask, int w, ViewBox box, bool horizontal)
    {
        var widths = new List<float>();
        if (!horizontal)
        {
            for (var x = box.X0; x <= box.X1; x++)
            {
                var minY = int.MaxValue;
                var maxY = int.MinValue;
                for (var y = box.Y0; y <= box.Y1; y++)
                {
                    if (!mask[y * w + x]) continue;
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
                if (minY != int.MaxValue) widths.Add(maxY - minY + 1);
            }
        }
        else
        {
            for (var y = box.Y0; y <= box.Y1; y++)
            {
                var minX = int.MaxValue;
                var maxX = int.MinValue;
                for (var x = box.X0; x <= box.X1; x++)
                {
                    if (!mask[y * w + x]) continue;
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                }
                if (minX != int.MaxValue) widths.Add(maxX - minX + 1);
            }
        }
        if (widths.Count == 0) return Math.Max(box.W, box.H);
        widths.Sort();
        // Upper quartile ignores the narrow nose and the mirror spikes.
        return widths[Math.Clamp((int)(widths.Count * 0.72f), 0, widths.Count - 1)];
    }

    private static float HalfWidthPx(bool[] mask, int w, ViewBox box)
    {
        var best = 0f;
        var mid = (box.Y0 + box.Y1) * 0.5f;
        for (var x = box.X0; x <= box.X1; x++)
            best = Math.Max(best, HalfAt(mask, w, box, x));
        _ = mid;
        return best;
    }

    private static float HalfAt(bool[] mask, int w, ViewBox box, int x)
    {
        x = Math.Clamp(x, box.X0, box.X1);
        var minY = int.MaxValue;
        var maxY = int.MinValue;
        for (var y = box.Y0; y <= box.Y1; y++)
        {
            if (!mask[y * w + x]) continue;
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }
        if (minY == int.MaxValue) return 0f;
        var mid = (box.Y0 + box.Y1) * 0.5f;
        return Math.Max(Math.Abs(minY - mid), Math.Abs(maxY - mid));
    }

    private static (float Windshield, float RoofStart, float RoofEnd, float Trunk) Landmarks(float[] z)
    {
        var n = z.Length;
        var peak = z.Max();
        var dz = new float[n];
        for (var i = 1; i < n - 1; i++)
            dz[i] = (z[i + 1] - z[i - 1]) * 0.5f;
        var windshield = n / 5;
        for (var i = Math.Max(3, n / 12); i < n / 2; i++)
        {
            if (dz[i] > Math.Max(0.012f * peak, 0.01f) * 2.2f && z[i] < peak * 0.90f)
            {
                windshield = i;
                break;
            }
        }
        var roof = new List<int>();
        for (var i = 0; i < n; i++)
        {
            if (z[i] >= peak * 0.93f && Math.Abs(dz[i]) <= Math.Max(0.025f * peak, 0.02f))
                roof.Add(i);
        }
        if (roof.Count < 2)
        {
            roof.Clear();
            for (var i = 0; i < n; i++)
                if (z[i] >= peak * 0.96f) roof.Add(i);
        }
        var roofStart = roof.Count > 0 ? roof[0] : Math.Max(windshield + 2, n / 3);
        var roofEnd = roof.Count > 0 ? roof[^1] : Math.Min(n - 4, 2 * n / 3);
        if (roofEnd <= roofStart) roofEnd = Math.Min(n - 3, roofStart + Math.Max(3, n / 8));
        var trunk = Math.Min(n - 3, roofEnd + Math.Max(2, n / 14));
        for (var i = roofEnd + 1; i < n - 2; i++)
        {
            if (z[i] <= peak * 0.84f)
            {
                trunk = i;
                break;
            }
        }
        return (windshield / (float)(n - 1), roofStart / (float)(n - 1), roofEnd / (float)(n - 1), trunk / (float)(n - 1));
    }

    private static bool DetectSpoiler(float[] z, float trunk)
    {
        var n = z.Length;
        var start = (int)(n * 0.82f);
        var deck0 = (int)(n * 0.68f);
        var deck1 = (int)(n * 0.82f);
        if (start >= n || deck1 <= deck0) return false;
        var tail = z.Skip(start).Max();
        var deck = z.Skip(deck0).Take(deck1 - deck0).OrderBy(v => v).ElementAt((deck1 - deck0) / 2);
        _ = trunk;
        if (tail <= deck + 0.045f) return false;
        // A wing is a short rise above the trunk deck. A hatch stays high across the whole tail.
        var raised = 0;
        for (var i = start; i < n; i++)
            if (z[i] > deck + 0.04f) raised++;
        return raised <= Math.Max(3, n / 8);
    }

    private static string Classify(float length, float height, (float Windshield, float RoofStart, float RoofEnd, float Trunk) marks, float[] z, bool spoiler, float clearance)
    {
        var ratio = height / Math.Max(0.2f, length);
        var roofLen = marks.RoofEnd - marks.RoofStart;
        var trunkLen = 1f - marks.Trunk;
        var roofZ = Math.Max(0.2f, z.Max());
        var rearRoof = (Sample(z, 0.85f) + Sample(z, 0.88f) + Sample(z, 0.90f)) / (3f * roofZ);
        var tailRoof = Sample(z, 0.93f) / roofZ;
        var trunkDeck = Sample(z, Math.Clamp(marks.Trunk + 0.04f, 0.78f, 0.94f)) / roofZ;
        var steppedTrunk = trunkDeck < 0.90f || rearRoof < 0.72f;
        var raisedWing = false;
        var wingPeak = 0f;
        for (var u = 0.90f; u <= 0.98f; u += 0.02f)
            wingPeak = Math.Max(wingPeak, Sample(z, u) / roofZ);
        raisedWing = steppedTrunk && wingPeak > trunkDeck + 0.06f && wingPeak > rearRoof + 0.04f;
        var rearDrop = Sample(z, 0.92f) < roofZ * 0.72f && trunkLen < 0.16f;
        var highClearance = clearance > 0.16f;
        if (ratio > 0.37f && trunkLen > 0.18f && Sample(z, 0.78f) < roofZ * 0.78f && highClearance) return "Pickup";
        // Tall rear roof with no trunk step-down is an SUV / crossover, even when the sheet is a luxury wagon-like profile.
        if (rearRoof >= 0.72f && tailRoof >= 0.68f && !steppedTrunk) return "SUV";
        if (rearDrop && ratio < 0.37f) return "Hatchback";
        if (ratio < 0.275f) return "SportsCar";
        if ((spoiler || raisedWing) && steppedTrunk) return "SportSedan";
        if (roofLen < 0.30f && ratio < 0.33f) return "Coupe";
        return "Sedan";
    }

    public static (string? BodyClass, string? PreferredId) HintFromFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant();
        if (name.Length == 0) return (null, null);
        if (HasHint(name, "wrx", "sti", "impreza", "subaru", "evo", "sunburst", "wing")) return ("SportSedan", "sunburst2");
        if (HasHint(name, "charger", "challenger", "muscle")) return ("Muscle", "bastion");
        if (HasHint(name, "civic", "golf", "hatch", "focus")) return ("Hatchback", "vivace");
        if (HasHint(name, "porsche", "ferrari", "lambo", "lamborghini", "supercar")) return ("SportsCar", "scintilla");
        if (HasHint(name, "suv", "jeep", "bronco", "roamer", "qx60", "infiniti", "escalade", "tahoe")) return ("SUV", "roamer");
        if (HasHint(name, "truck", "pickup", "f150", "silverado")) return ("Pickup", "pickup");
        if (HasHint(name, "m5", "m3", "bmw", "alpina", "audi", "mercedes", "sedan")) return ("Sedan", "etk800");
        if (HasHint(name, "gt") && !HasHint(name, "suv")) return ("SportSedan", "sunburst2");
        return (null, null);
    }

    private static string PreferredFor(string body, bool spoiler) => body switch
    {
        "SportSedan" => "sunburst2",
        "Muscle" => "bastion",
        "Classic" => "pessima",
        "Hatchback" => "vivace",
        "SportsCar" => "scintilla",
        "SUV" => "roamer",
        "Pickup" => "pickup",
        "Coupe" => "etkc",
        _ => spoiler ? "sunburst2" : "etk800"
    };

    private static bool HasHint(string name, params string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (name.Contains(token, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static float[] ProfileFromColumns(int[] top, int[] bot, ViewBox side)
    {
        const int stations = 64;
        var z = new float[stations];
        for (var i = 0; i < stations; i++)
        {
            var u = i / (float)(stations - 1);
            var sx = side.X0 + (int)Math.Round(u * (side.W - 1));
            sx = Math.Clamp(sx, 0, top.Length - 1);
            var t = sx < top.Length ? top[sx] : -1;
            var b = sx < bot.Length ? bot[sx] : -1;
            z[i] = t >= 0 && b >= t ? b - t : 0f;
        }
        var peak = Math.Max(1f, z.Max());
        for (var i = 0; i < stations; i++) z[i] /= peak;
        return z;
    }

    private static bool[] OpenSideMask(bool[] mask, int w, int h, ViewBox side)
    {
        var eroded = new bool[mask.Length];
        for (var y = side.Y0; y <= side.Y1; y++)
        {
            for (var x = side.X0; x <= side.X1; x++)
            {
                if (!mask[y * w + x]) continue;
                var keep = true;
                for (var oy = -2; oy <= 2 && keep; oy++)
                for (var ox = -2; ox <= 2; ox++)
                {
                    var nx = x + ox;
                    var ny = y + oy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h || !mask[ny * w + nx]) { keep = false; break; }
                }
                eroded[y * w + x] = keep;
            }
        }
        var opened = new bool[mask.Length];
        for (var y = side.Y0; y <= side.Y1; y++)
        {
            for (var x = side.X0; x <= side.X1; x++)
            {
                var on = false;
                for (var oy = -2; oy <= 2 && !on; oy++)
                for (var ox = -2; ox <= 2; ox++)
                {
                    var nx = x + ox;
                    var ny = y + oy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    if (eroded[ny * w + nx]) { on = true; break; }
                }
                opened[y * w + x] = on;
            }
        }
        // Keep the original mask outside the side view so other measurements stay intact.
        for (var i = 0; i < mask.Length; i++)
        {
            var x = i % w;
            var y = i / w;
            if (x < side.X0 || x > side.X1 || y < side.Y0 || y > side.Y1)
                opened[i] = mask[i];
        }
        return opened;
    }

    private static float BodyHeightPx(bool[] mask, int w, ViewBox side, int[] top, int[] bot)
    {
        var heights = new List<int>();
        for (var x = side.X0; x <= side.X1; x++)
        {
            if (x >= top.Length || top[x] < 0 || bot[x] < 0) continue;
            heights.Add(bot[x] - top[x] + 1);
        }
        if (heights.Count < 4) return side.H;
        heights.Sort();
        // Ignore the tallest columns so a leftover wing or header cannot set body height.
        var cut = heights[Math.Clamp((int)(heights.Count * 0.82f), 0, heights.Count - 1)];
        _ = mask;
        _ = w;
        return Math.Max(8, cut);
    }

    private static float GroundClearance(int[] bot, ViewBox side, float bodyHeightPx)
    {
        var lows = new List<int>();
        var mids = new List<int>();
        for (var x = side.X0; x <= side.X1; x++)
        {
            if (x >= bot.Length || bot[x] < 0) continue;
            lows.Add(bot[x]);
            var u = (x - side.X0) / (float)Math.Max(1, side.W - 1);
            if (u > 0.38f && u < 0.62f) mids.Add(bot[x]);
        }
        if (lows.Count < 4 || mids.Count < 2) return 0.08f;
        lows.Sort();
        mids.Sort();
        var wheel = lows[^1];
        var sill = mids[mids.Count / 2];
        return Math.Clamp((wheel - sill) / Math.Max(8f, bodyHeightPx), 0f, 0.6f);
    }

    private static string SamplePaint(Image<Rgba32> image, bool[] mask, int w, int h, ViewBox side, ViewBox top)
    {
        var buckets = new Dictionary<int, (int Count, long R, long G, long B)>();
        var neutral = new Dictionary<int, (int Count, long R, long G, long B)>();
        CollectPaint(image, mask, w, h, side, buckets, neutral, avoidWheels: true);
        CollectPaint(image, mask, w, h, top, buckets, neutral, avoidWheels: false);
        var source = buckets.Count > 0 ? buckets : neutral;
        if (source.Count == 0)
            throw new InvalidOperationException("Could not read a clean body paint color from the blueprint. The sheet needs visible painted car views, not a grey or blank image.");
        var best = source.OrderByDescending(p => p.Value.Count).First().Value;
        return $"#{(int)(best.R / best.Count):X2}{(int)(best.G / best.Count):X2}{(int)(best.B / best.Count):X2}";
    }

    private static void CollectPaint(
        Image<Rgba32> image, bool[] mask, int w, int h, ViewBox view,
        Dictionary<int, (int Count, long R, long G, long B)> buckets,
        Dictionary<int, (int Count, long R, long G, long B)> neutral,
        bool avoidWheels)
    {
        var x0 = view.X0 + (int)(view.W * 0.18f);
        var x1 = view.X1 - (int)(view.W * 0.18f);
        var y0 = view.Y0 + (int)(view.H * 0.16f);
        var y1 = view.Y1 - (int)(view.H * (avoidWheels ? 0.30f : 0.16f));
        if (x1 <= x0 || y1 <= y0) return;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                if (x < 0 || y < 0 || x >= w || y >= h || !mask[y * w + x]) continue;
                // Sheet corners hold the Available-as badges and the blueprints.com logo.
                if (x > w * 0.78f && (y < h * 0.18f || y > h * 0.82f)) continue;
                var p = image[x, y];
                var max = Math.Max(p.R, Math.Max(p.G, p.B));
                var min = Math.Min(p.R, Math.Min(p.G, p.B));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                var light = (0.2126f * p.R + 0.7152f * p.G + 0.0722f * p.B) / 255f;
                if (light > 0.85f || light < 0.12f) continue;
                var key = ((p.R >> 4) << 8) | ((p.G >> 4) << 4) | (p.B >> 4);
                var target = sat < 0.08f ? neutral : buckets;
                if (!target.TryGetValue(key, out var bucket))
                    bucket = (0, 0, 0, 0);
                target[key] = (bucket.Count + 1, bucket.R + p.R, bucket.G + p.G, bucket.B + p.B);
            }
        }
    }

    private static void Smooth(float[] values, int radius)
    {
        var copy = (float[])values.Clone();
        for (var i = 0; i < values.Length; i++)
        {
            var sum = 0f;
            var n = 0;
            for (var k = -radius; k <= radius; k++)
            {
                var j = Math.Clamp(i + k, 0, values.Length - 1);
                sum += copy[j];
                n++;
            }
            values[i] = sum / n;
        }
    }

    private static float Sample(float[] values, float u)
    {
        if (values.Length == 0) return 0f;
        var x = Math.Clamp(u, 0f, 1f) * (values.Length - 1);
        var i = Math.Clamp((int)x, 0, values.Length - 2);
        var t = x - i;
        return values[i] * (1f - t) + values[i + 1] * t;
    }

    private static float Median(float[] values)
    {
        if (values.Length == 0) return 0f;
        Array.Sort(values);
        return values[values.Length / 2];
    }
}
