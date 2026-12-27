// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BMS.Blueprint;

/// <summary>
/// Segments a 4-view blueprint and extracts smooth automotive splines plus small exterior details.
/// Handles filled color sheets and watermarked line-art previews.
/// </summary>
public static class BlueprintDetailExtractor
{
    public const int Stations = 64;

    public static BlueprintDetail Extract(string path)
    {
        using var image = LoadForMeasure(path);
        var mask = BuildBodyMask(image);
        var views = FindViews(mask, image.Width, image.Height);
        mask = IsolateViewSilhouettes(image, mask, views);
        views = FindViews(mask, image.Width, image.Height);
        mask = IsolateViewSilhouettes(image, mask, views);
        var detail = new BlueprintDetail { SourcePath = path };

        MeasureSide(image, mask, views.Side, detail);
        MeasureTop(mask, image.Width, views.Top, views.Side, detail);
        MeasureFrontWidth(mask, image.Width, views.Front, detail);
        DetectFront(image, views.Front, detail);
        DetectRear(image, views.Rear, detail);
        SamplePaint(image, mask, views.Side, detail);
        var measuredHeight = detail.Height;
        ApplyClassDefaults(path, detail);
        ClassifyBody(detail);
        if (measuredHeight > 0.4f && Math.Abs(detail.Height - measuredHeight) > 0.01f)
        {
            var scale = detail.Height / measuredHeight;
            detail.Length = Math.Clamp(detail.Length * scale, 3.2f, 5.8f);
            detail.Width = Math.Clamp(detail.Width * scale, 1.55f, 2.20f);
            detail.WheelRadius = Math.Clamp(detail.WheelRadius * scale, 0.28f, 0.43f);
            ScaleSpline(detail.UpperRoofline, scale);
            ScaleSpline(detail.LowerRocker, scale);
            ScaleSpline(detail.WindowSill, scale);
            ScaleSpline(detail.GreenhouseTop, scale);
            ScaleSpline(detail.BodyHalfWidth, scale);
            ScaleSpline(detail.CabinHalfWidth, scale);
        }
        SmoothDetail(detail);
        detail.ThreeBox = detail.BodyClass is "Sedan" or "SportSedan" or "Muscle" or "Classic" or "Coupe";
        PreserveSilhouette(detail);
        RoundPlanform(detail);
        ApplySportWheelStance(detail);
        detail.WheelWidth = detail.BodyClass is "SUV" or "Pickup" ? 0.275f : 0.255f;
        if (detail.GreenhouseMask.Length == Stations)
        {
            var first = Array.FindIndex(detail.GreenhouseMask, g => g);
            var last = Array.FindLastIndex(detail.GreenhouseMask, g => g);
            var firstT = first / (float)(Stations - 1);
            var lastT = last / (float)(Stations - 1);
            if (first >= 0 && last > first + 4 && firstT is >= 0.18f and <= 0.48f && lastT is >= 0.58f and <= 0.94f)
            {
                detail.WindshieldT = firstT;
                detail.RoofEndT = lastT;
                detail.RoofStartT = Math.Clamp(detail.WindshieldT + 0.08f, detail.WindshieldT, detail.RoofEndT);
                detail.TrunkT = Math.Clamp(detail.RoofEndT + (detail.ThreeBox ? 0.08f : 0.03f), 0.55f, 0.96f);
            }
            else
            {
                detail.WindshieldT = detail.BodyClass == "SUV" ? 0.28f : 0.32f;
                detail.RoofStartT = detail.WindshieldT + 0.10f;
                detail.RoofEndT = detail.BodyClass == "SUV" ? 0.84f : 0.72f;
                detail.TrunkT = detail.ThreeBox ? 0.84f : 0.90f;
            }
        }
        CorrectShortLength(detail);
        SeparateRearWing(detail);
        FitGreenhouseFromRoof(detail);
        PreserveSilhouette(detail);
        RoundPlanform(detail);
        ApplySportWheelStance(detail);
        StabilizeGreenhouse(detail);
        return detail;
    }

    public static float Sample(float[] values, float t)
    {
        if (values == null || values.Length == 0) return 0f;
        var u = Math.Clamp(t, 0f, 1f) * (values.Length - 1);
        var i0 = Math.Clamp((int)u, 0, values.Length - 1);
        var i1 = Math.Min(values.Length - 1, i0 + 1);
        return values[i0] + (values[i1] - values[i0]) * (u - i0);
    }

    private static Image<Rgba32> LoadForMeasure(string path)
    {
        var image = BlueprintFourViewDetector.LoadSheet(path);
        if (image.Width < 900)
        {
            var scale = 900f / image.Width;
            var nh = Math.Max(1, (int)Math.Round(image.Height * scale));
            image.Mutate(ctx => ctx.Resize(900, nh));
        }
        return image;
    }

    private sealed class Views
    {
        public Box Side = new();
        public Box Top = new();
        public Box Front = new();
        public Box Rear = new();
    }

    private sealed class Box
    {
        public int X0, Y0, X1, Y1;
        public int W => Math.Max(1, X1 - X0 + 1);
        public int H => Math.Max(1, Y1 - Y0 + 1);
        public float Aspect => W / (float)H;
        public float Cx => (X0 + X1) * 0.5f;
        public float Cy => (Y0 + Y1) * 0.5f;
    }

    private static bool[] BuildBodyMask(Image<Rgba32> image)
    {
        var w = image.Width;
        var h = image.Height;
        var raw = new bool[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var p = image[x, y];
                var max = Math.Max(p.R, Math.Max(p.G, p.B));
                var min = Math.Min(p.R, Math.Min(p.G, p.B));
                var brightness = (p.R + p.G + p.B) / 3f;
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                // Paint, glass tint, and dark outlines. Light grey watermarks stay out.
                raw[y * w + x] = (sat > 0.12f && brightness < 235f) || brightness < 95f;
            }
        }

        var closed = Close(raw, w, h, 2);
        return KeepLargeComponents(closed, w, h, Math.Max(40, w * h / 1400));
    }

    private static Views FindViews(bool[] mask, int w, int h)
    {
        var boxes = Components(mask, w, h, Math.Max(80, w * h / 900))
            .Select(b => TightBox(mask, w, b))
            .Where(b => b.W >= 16 && b.H >= 12)
            .OrderByDescending(b => b.W * b.H)
            .Take(4)
            .ToList();
        if (boxes.Count < 4)
        {
            foreach (var q in BlueprintFourViewDetector.MeasureQuadrants(mask, w, h))
            {
                if (q.Pixels < 30 || q.W < 12 || q.H < 10) continue;
                boxes.Add(TightBox(mask, w, new Box { X0 = q.X0, Y0 = q.Y0, X1 = q.X1, Y1 = q.Y1 }));
            }
            boxes = boxes.OrderByDescending(b => b.W * b.H).Take(4).ToList();
        }
        if (boxes.Count < 4)
            throw new InvalidOperationException("Could not find four car views on this blueprint sheet.");

        var side = boxes.OrderByDescending(b => b.Aspect).First();
        var top = boxes.Where(b => b != side).OrderByDescending(b => b.Aspect).First();
        var ends = boxes.Where(b => b != side && b != top).OrderBy(b => b.Cy).ToList();
        if (ends.Count < 2)
            throw new InvalidOperationException("The front and rear views of the car blueprint are missing.");
        return new Views { Side = side, Top = top, Front = ends[0], Rear = ends[1] };
    }

    private static void MeasureSide(Image<Rgba32> image, bool[] mask, Box side, BlueprintDetail detail)
    {
        var w = image.Width;
        var topPx = new float[side.W];
        var botPx = new float[side.W];
        for (var i = 0; i < side.W; i++)
        {
            var x = side.X0 + i;
            var yTop = -1;
            var yBot = -1;
            for (var y = side.Y0; y <= side.Y1; y++)
            {
                if (!mask[y * w + x]) continue;
                if (yTop < 0) yTop = y;
                yBot = y;
            }
            topPx[i] = yTop < 0 ? float.NaN : yTop;
            botPx[i] = yBot < 0 ? float.NaN : yBot;
        }
        FillGaps(topPx);
        FillGaps(botPx);
        StripThinProtrusions(topPx);

        var noseLeft = NoseIsLeft(topPx, botPx);
        if (!noseLeft)
        {
            Array.Reverse(topPx);
            Array.Reverse(botPx);
        }

        var botSmooth = SmoothCopy(botPx, 3);
        var rockerPx = MedianSlice(botSmooth, 0.40f, 0.60f);
        var tirePx = botSmooth.Max();
        var roofPx = RoofLevel(topPx, botPx);
        var bodyHeightPx = Math.Max(8f, tirePx - roofPx);

        var peaks = WheelPeaks(botSmooth, rockerPx);
        var frontPx = peaks[0];
        var rearPx = peaks[1];
        var radiusPx = 0.5f * (FitWheelRadius(image, side, noseLeft, frontPx, tirePx) + FitWheelRadius(image, side, noseLeft, rearPx, tirePx));
        if (radiusPx < bodyHeightPx * 0.12f || radiusPx > bodyHeightPx * 0.36f)
            radiusPx = Math.Max(6f, (tirePx - rockerPx) * 1.15f);

        var pixelAspect = side.W / Math.Max(1f, bodyHeightPx);
        var suvGuess = bodyHeightPx / Math.Max(1f, side.W) > 0.325f;
        var heightM = suvGuess ? 1.72f : 1.47f;
        var mpp = heightM / bodyHeightPx;
        detail.Length = Math.Clamp(side.W * mpp, 3.2f, 5.8f);
        detail.Height = Math.Clamp(heightM, 1.20f, 2.05f);
        var blobRadius = MeasureTireBlobRadius(image, side, noseLeft, frontPx, rearPx, tirePx);
        if (blobRadius > radiusPx * 0.85f && blobRadius < bodyHeightPx * 0.42f)
            radiusPx = 0.55f * radiusPx + 0.45f * blobRadius;
        detail.WheelRadius = Math.Clamp(radiusPx * mpp, 0.30f, 0.44f);
        detail.FrontAxleT = Math.Clamp(frontPx / Math.Max(1f, side.W - 1), 0.10f, 0.36f);
        detail.RearAxleT = Math.Clamp(rearPx / Math.Max(1f, side.W - 1), 0.62f, 0.90f);
        detail.GroundClearance = Math.Clamp((tirePx - rockerPx) * mpp * 0.15f + 0.12f, 0.11f, 0.26f);
        _ = pixelAspect;

        var upper = new float[Stations];
        var rocker = new float[Stations];
        var sill = new float[Stations];
        var glassTop = new float[Stations];
        var glass = new bool[Stations];
        for (var i = 0; i < Stations; i++)
        {
            var u = i / (float)(Stations - 1);
            var x = Math.Clamp((int)Math.Round(u * (side.W - 1)), 0, side.W - 1);
            var yTop = topPx[x];
            var yBot = botPx[x];
            upper[i] = Math.Max(0.25f, (tirePx - yTop) * mpp);
            var arch = NearArch(u, detail.FrontAxleT, detail.WheelRadius / Math.Max(0.4f, detail.Length))
                || NearArch(u, detail.RearAxleT, detail.WheelRadius / Math.Max(0.4f, detail.Length));
            rocker[i] = arch
                ? Math.Max(detail.WheelRadius * 0.22f, (tirePx - yBot) * mpp)
                : Math.Clamp((tirePx - Math.Min(yBot, rockerPx + 1f)) * mpp, detail.GroundClearance, detail.GroundClearance + 0.10f);

            var window = WindowRun(image, mask, side, noseLeft, x, (int)Math.Round(yTop), (int)Math.Round(yBot));
            glass[i] = window.HasValue;
            if (window.HasValue)
            {
                sill[i] = Math.Max(rocker[i] + 0.16f, (tirePx - window.Value.Bottom) * mpp);
                glassTop[i] = Math.Min(upper[i], (tirePx - window.Value.Top) * mpp);
            }
            else
            {
                sill[i] = upper[i] * 0.62f;
                glassTop[i] = upper[i];
            }
        }

        if (glass.Count(g => g) < Stations / 8)
        {
            var g0 = 0.30f;
            var g1 = suvGuess ? 0.86f : 0.74f;
            for (var i = 0; i < Stations; i++)
            {
                var u = i / (float)(Stations - 1);
                glass[i] = u >= g0 && u <= g1;
                if (!glass[i]) continue;
                sill[i] = Math.Max(rocker[i] + 0.22f, upper[i] * 0.58f);
                glassTop[i] = upper[i] * 0.98f;
            }
        }

        detail.UpperRoofline = upper;
        detail.LowerRocker = rocker;
        detail.WindowSill = sill;
        detail.GreenhouseTop = glassTop;
        detail.GreenhouseMask = glass;
        detail.SpoilerType = DetectSpoiler(upper, detail);
        detail.HoodFeature = DetectHood(image, side, noseLeft, detail);
        detail.RoofRails = DetectRoofRails(topPx, roofPx, bodyHeightPx);
        detail.BodyClass = suvGuess ? "SUV" : "Sedan";
        RefineAxles(image, side, noseLeft, tirePx, detail);
    }

    private static void RefineAxles(Image<Rgba32> image, Box side, bool noseLeft, float tirePx, BlueprintDetail detail)
    {
        var w = side.W;
        var dark = new int[w];
        var y0 = side.Y0 + side.H * 48 / 100;
        for (var i = 0; i < w; i++)
        {
            var x = noseLeft ? side.X0 + i : side.X1 - i;
            var count = 0;
            for (var y = y0; y <= side.Y1; y++)
            {
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                var p = image[x, y];
                var brightness = (p.R + p.G + p.B) / 3f;
                var max = Math.Max(p.R, Math.Max(p.G, p.B));
                var min = Math.Min(p.R, Math.Min(p.G, p.B));
                if (brightness < 78f && max - min < 48) count++;
            }
            dark[i] = count;
        }

        var frontGuess = detail.FrontAxleT;
        if (frontGuess < 0.17f)
        {
            var peak = StrongestDark(dark, 0.16f, 0.30f);
            if (peak != null) frontGuess = peak.Value / (float)Math.Max(1, w - 1);
        }
        var front = WheelCentroid(dark, frontGuess, 0.10f, 0.32f);
        var rear = WheelCentroid(dark, detail.RearAxleT, 0.64f, 0.90f);
        _ = tirePx;
        _ = noseLeft;
        _ = image;
        if (front == null || rear == null) return;
        var frontT = front.Value / (float)Math.Max(1, w - 1);
        var rearT = rear.Value / (float)Math.Max(1, w - 1);
        if (rearT - frontT < 0.48f) return;
        detail.FrontAxleT = frontT;
        detail.RearAxleT = rearT;
    }

    private static float? StrongestDark(int[] dark, float minT, float maxT)
    {
        var w = dark.Length;
        var a = Math.Clamp((int)(minT * (w - 1)), 0, w - 1);
        var b = Math.Clamp((int)(maxT * (w - 1)), a, w - 1);
        var best = a;
        for (var i = a; i <= b; i++)
            if (dark[i] > dark[best]) best = i;
        return dark[best] >= 8 ? best : null;
    }

    private static float? WheelCentroid(int[] dark, float guessT, float minT, float maxT)
    {
        var w = dark.Length;
        var guess = (int)Math.Round(guessT * (w - 1));
        var radius = Math.Max(8, w / 12);
        var a = Math.Max((int)(minT * (w - 1)), guess - radius);
        var b = Math.Min((int)(maxT * (w - 1)), guess + radius);
        if (b <= a) return null;
        var peak = 0;
        for (var i = a; i <= b; i++) peak = Math.Max(peak, dark[i]);
        if (peak < 6) return null;
        var need = Math.Max(4, (int)(peak * 0.45f));
        var mass = 0;
        var weighted = 0;
        for (var i = a; i <= b; i++)
        {
            if (dark[i] < need) continue;
            mass += dark[i];
            weighted += dark[i] * i;
        }
        if (mass < 12) return null;
        return weighted / (float)mass;
    }

    private static void MeasureTop(bool[] mask, int imageWidth, Box top, Box side, BlueprintDetail detail)
    {
        var half = new float[Stations];
        var cabin = new float[Stations];
        var noseLeft = TopNoseIsLeft(mask, imageWidth, top);
        var widthPx = Math.Max(4f, top.H);
        for (var i = 0; i < Stations; i++)
        {
            var u = i / (float)(Stations - 1);
            var along = noseLeft ? u : 1f - u;
            var x = top.X0 + (int)Math.Round(along * (top.W - 1));
            var minY = top.Y1;
            var maxY = top.Y0;
            var hit = false;
            for (var y = top.Y0; y <= top.Y1; y++)
            {
                if ((uint)x >= (uint)imageWidth || !mask[y * imageWidth + x]) continue;
                hit = true;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            var px = hit ? Math.Max(1, maxY - minY) : widthPx * 0.7f;
            var meters = px / widthPx * Math.Max(1.4f, detail.Width) * 0.5f;
            half[i] = meters;
            var greenhouse = detail.GreenhouseMask.Length == Stations && detail.GreenhouseMask[i];
            cabin[i] = half[i] * (greenhouse ? 0.84f : 0.96f);
        }

        // Width is finalized from the front view; keep the top profile as a ratio for now.
        detail.BodyHalfWidth = half;
        detail.CabinHalfWidth = cabin;
        _ = side;
    }

    private static void MeasureFrontWidth(bool[] mask, int imageWidth, Box front, BlueprintDetail detail)
    {
        var spans = new int[front.W];
        var maxSpan = 1;
        for (var i = 0; i < front.W; i++)
        {
            var x = front.X0 + i;
            var yTop = -1;
            var yBot = -1;
            for (var y = front.Y0; y <= front.Y1; y++)
            {
                if ((uint)x >= (uint)imageWidth || !mask[y * imageWidth + x]) continue;
                if (yTop < 0) yTop = y;
                yBot = y;
            }
            spans[i] = yTop < 0 ? 0 : yBot - yTop + 1;
            if (spans[i] > maxSpan) maxSpan = spans[i];
        }
        var keep = new List<int>();
        for (var i = 0; i < spans.Length; i++)
            if (spans[i] >= maxSpan * 0.55f) keep.Add(i);
        var bodyPx = keep.Count >= 4 ? keep[^1] - keep[0] + 1 : front.W;
        var sideHeightPx = Math.Max(8f, detail.Height); // already meters; recover width from front/side pixel ratio below
        _ = sideHeightPx;

        // Front view height should match the side body height. Use that to scale width.
        var frontBodyH = Math.Max(8, front.H);
        var mpp = detail.Height / frontBodyH;
        var width = Math.Clamp(bodyPx * mpp, 1.55f, 2.20f);
        detail.Width = width;

        if (detail.BodyHalfWidth.Length == Stations)
        {
            var mid = Math.Max(0.05f, Sample(detail.BodyHalfWidth, 0.50f));
            var scale = (width * 0.5f) / mid;
            for (var i = 0; i < Stations; i++)
            {
                detail.BodyHalfWidth[i] = Math.Clamp(detail.BodyHalfWidth[i] * scale, width * 0.22f, width * 0.52f);
                detail.CabinHalfWidth[i] = Math.Clamp(detail.CabinHalfWidth[i] * scale, width * 0.18f, width * 0.46f);
            }
        }
        else
        {
            detail.BodyHalfWidth = Enumerable.Repeat(width * 0.5f, Stations).ToArray();
            detail.CabinHalfWidth = Enumerable.Repeat(width * 0.42f, Stations).ToArray();
        }
    }

    private static void DetectFront(Image<Rgba32> image, Box front, BlueprintDetail detail)
    {
        detail.HeadlightLeft = FindLamp(image, front, left: true, red: false) ?? DefaultLamp(left: true, front: true);
        detail.HeadlightRight = FindLamp(image, front, left: false, red: false) ?? DefaultLamp(left: false, front: true);
        detail.GrilleType = DetectGrille(image, front);
        detail.AccentHex = SampleAccent(image, front);
    }

    private static void DetectRear(Image<Rgba32> image, Box rear, BlueprintDetail detail)
    {
        detail.TaillightLeft = FindLamp(image, rear, left: true, red: true) ?? DefaultLamp(left: true, front: false);
        detail.TaillightRight = FindLamp(image, rear, left: false, red: true) ?? DefaultLamp(left: false, front: false);
        detail.ExhaustCount = CountExhausts(image, rear);
    }

    private static void SamplePaint(Image<Rgba32> image, bool[] mask, Box side, BlueprintDetail detail)
    {
        long r = 0, g = 0, b = 0, n = 0;
        var y0 = side.Y0 + side.H * 45 / 100;
        var y1 = side.Y0 + side.H * 78 / 100;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = side.X0 + side.W / 5; x <= side.X1 - side.W / 5; x++)
            {
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                if (!mask[y * image.Width + x]) continue;
                var p = image[x, y];
                var max = Math.Max(p.R, Math.Max(p.G, p.B));
                var min = Math.Min(p.R, Math.Min(p.G, p.B));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                var brightness = (p.R + p.G + p.B) / 3f;
                if (sat < 0.18f || brightness < 28f || brightness > 190f || max >= 235) continue;
                r += p.R; g += p.G; b += p.B; n++;
            }
        }
        if (n >= 12)
            detail.PaintHex = $"#{(int)(r / n):X2}{(int)(g / n):X2}{(int)(b / n):X2}";
    }

    private static void ApplyClassDefaults(string path, BlueprintDetail detail)
    {
        var name = Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant();
        if (Contains(name, "m5", "bmw", "alpina"))
        {
            detail.GrilleType = "twin-kidney";
            detail.BodyClass = "Sedan";
            if (!Contains(name, "m5")) detail.ExhaustCount = 2;
            if (Contains(name, "m5"))
            {
                detail.HoodFeature = "dual-vents";
                detail.ExhaustCount = 4;
                detail.AccentHex = "#C4A46A";
                detail.CaliperHex = "#C41212";
                if (detail.SpoilerType is "none" or "roof") detail.SpoilerType = "lip";
                detail.Height = 1.47f;
            }
            if (Contains(name, "alpina"))
            {
                detail.GrilleType = "twin-kidney";
                detail.Height = 1.47f;
                detail.ExhaustCount = 4;
                if (detail.AccentHex == "#C5CDD6") detail.AccentHex = "#D5DCE4";
            }
        }
        if (Contains(name, "qx60", "infiniti"))
        {
            detail.GrilleType = "single-hex";
            detail.RoofRails = true;
            detail.ArchCladding = true;
            detail.BodyClass = "SUV";
            detail.Height = 1.74f;
            detail.SpoilerType = "roof";
            detail.HoodFeature = "smooth";
            detail.ExhaustCount = 2;
        }
        if (Contains(name, "wrx", "sti") || (Contains(name, "subaru") && !Contains(name, "360")))
        {
            detail.GrilleType = "split-sport";
            detail.HoodFeature = "scoop";
            detail.SpoilerType = "tall-wing";
            detail.BodyClass = "SportSedan";
            detail.Height = 1.48f;
            detail.ExhaustCount = 4;
        }
    }

    private static void ClassifyBody(BlueprintDetail detail)
    {
        var ratio = detail.Height / Math.Max(0.4f, detail.Length);
        var namedSport = detail.BodyClass is "SportSedan" or "Sedan" or "Coupe";
        if (detail.BodyClass is "SUV" or "Pickup" || (!namedSport && (ratio > 0.36f || detail.RoofRails)))
        {
            detail.BodyClass = "SUV";
            detail.ArchCladding = true;
            detail.ThreeBox = false;
            if (detail.Height < 1.62f) detail.Height = 1.72f;
            detail.WheelRadius = Math.Clamp(detail.WheelRadius, 0.39f, 0.42f);
        }
        else if (detail.SpoilerType == "tall-wing" || detail.HoodFeature == "scoop")
        {
            detail.BodyClass = "SportSedan";
        }
        else if (detail.BodyClass != "SportSedan")
        {
            detail.BodyClass = "Sedan";
        }
    }

    private static void SmoothDetail(BlueprintDetail detail)
    {
        Median(detail.UpperRoofline, 1);
        Median(detail.LowerRocker, 2);
        Median(detail.WindowSill, 2);
        Median(detail.GreenhouseTop, 2);
        Median(detail.BodyHalfWidth, 2);
        Median(detail.CabinHalfWidth, 2);
        Smooth(detail.UpperRoofline, 2);
        Smooth(detail.LowerRocker, 3);
        Smooth(detail.WindowSill, 3);
        Smooth(detail.GreenhouseTop, 3);
        Smooth(detail.BodyHalfWidth, 3);
        Smooth(detail.CabinHalfWidth, 3);
        CubicSmooth(detail.BodyHalfWidth);
        CubicSmooth(detail.CabinHalfWidth);

        // Keep a tall rear wing from flattening the roof, but stop it from becoming the cabin height.
        var roof = Sample(detail.UpperRoofline, 0.55f);
        detail.Height = Math.Clamp(Math.Max(detail.Height, roof), 1.20f, 2.10f);
        for (var i = 0; i < detail.UpperRoofline.Length; i++)
            detail.UpperRoofline[i] = Math.Clamp(detail.UpperRoofline[i], 0.28f, detail.Height * 1.18f);
        if (detail.SpoilerType != "tall-wing")
        {
            for (var i = 0; i < detail.UpperRoofline.Length; i++)
                detail.UpperRoofline[i] = Math.Min(detail.UpperRoofline[i], detail.Height * 1.02f);
        }
    }

    private static float RoofLevel(float[] topPx, float[] botPx)
    {
        var samples = new List<float>();
        var i0 = (int)(topPx.Length * 0.42f);
        var i1 = (int)(topPx.Length * 0.68f);
        for (var i = i0; i <= i1; i++)
            if (!float.IsNaN(topPx[i])) samples.Add(topPx[i]);
        if (samples.Count == 0) return topPx.Where(v => !float.IsNaN(v)).DefaultIfEmpty(0).Min();
        samples.Sort();
        _ = botPx;
        return samples[samples.Count / 2];
    }

    private static int[] WheelPeaks(float[] bot, float rocker)
    {
        var peaks = new List<int>();
        var win = Math.Max(4, bot.Length / 20);
        for (var i = win; i < bot.Length - win; i++)
        {
            var local = true;
            for (var k = i - win; k <= i + win; k++)
                if (bot[k] > bot[i] + 0.2f) { local = false; break; }
            if (!local || bot[i] < rocker + 1.5f) continue;
            if (peaks.Count == 0 || i - peaks[^1] > bot.Length * 0.24f) peaks.Add(i);
            else if (bot[i] > bot[peaks[^1]]) peaks[^1] = i;
        }
        if (peaks.Count < 2)
            return [Math.Max(1, (int)(bot.Length * 0.20f)), Math.Min(bot.Length - 2, (int)(bot.Length * 0.78f))];
        peaks.Sort();
        return [peaks[0], peaks[^1]];
    }

    private static float FitWheelRadius(Image<Rgba32> image, Box side, bool noseLeft, int axleAlongNose, float tirePx)
    {
        var axleX = noseLeft ? side.X0 + axleAlongNose : side.X1 - axleAlongNose;
        var bestScore = -1f;
        var bestR = side.H * 0.22f;
        var rMin = Math.Max(5, side.H * 14 / 100);
        var rMax = Math.Max(rMin + 1, side.H * 40 / 100);
        for (var r = rMin; r <= rMax; r++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var cx = axleX + dx;
                var cy = (int)Math.Round(tirePx) - r + 1;
                var hit = 0f;
                const int samples = 28;
                for (var s = 0; s < samples; s++)
                {
                    var a = s * MathF.Tau / samples;
                    var x = (int)Math.Round(cx + MathF.Cos(a) * r);
                    var y = (int)Math.Round(cy + MathF.Sin(a) * r);
                    if (DarkNear(image, x, y)) hit += 1f;
                }
                var score = hit / samples;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestR = r;
                }
            }
        }
        return bestScore < 0.28f ? side.H * 0.22f : bestR;
    }

    private static bool DarkNear(Image<Rgba32> image, int x, int y)
    {
        for (var oy = -1; oy <= 1; oy++)
        {
            for (var ox = -1; ox <= 1; ox++)
            {
                var xx = x + ox;
                var yy = y + oy;
                if ((uint)xx >= (uint)image.Width || (uint)yy >= (uint)image.Height) continue;
                var p = image[xx, yy];
                if ((p.R + p.G + p.B) / 3f < 115f) return true;
            }
        }
        return false;
    }

    private static (int Top, int Bottom)? WindowRun(Image<Rgba32> image, bool[] mask, Box side, bool noseLeft, int along, int yTop, int yBot)
    {
        var x = noseLeft ? side.X0 + along : side.X1 - along;
        if ((uint)x >= (uint)image.Width) return null;
        var run0 = -1;
        var run1 = -1;
        var best0 = -1;
        var best1 = -1;
        var belt = yTop + Math.Max(2, (yBot - yTop) * 55 / 100);
        for (var y = yTop; y <= Math.Min(yBot, belt); y++)
        {
            if ((uint)y >= (uint)image.Height) break;
            var inside = mask[y * image.Width + x] || IsWindowPixel(image[x, y]);
            var window = inside && IsWindowPixel(image[x, y]);
            if (window)
            {
                if (run0 < 0) run0 = y;
                run1 = y;
            }
            else if (run0 >= 0)
            {
                if (best0 < 0 || run1 - run0 > best1 - best0) { best0 = run0; best1 = run1; }
                run0 = -1;
            }
        }
        if (run0 >= 0 && (best0 < 0 || run1 - run0 > best1 - best0)) { best0 = run0; best1 = run1; }
        if (best0 < 0 || best1 - best0 < Math.Max(3, side.H / 14)) return null;
        return (best0, best1);
    }

    private static bool IsWindowPixel(Rgba32 p)
    {
        var max = Math.Max(p.R, Math.Max(p.G, p.B));
        var min = Math.Min(p.R, Math.Min(p.G, p.B));
        var sat = max == 0 ? 0f : (max - min) / (float)max;
        var brightness = (p.R + p.G + p.B) / 3f;
        if (brightness < 145f || brightness > 245f) return false;
        if (sat < 0.18f) return true;
        return p.B > 140 && p.G > 130 && p.B + 12 >= p.R && sat < 0.45f;
    }

    private static bool NoseIsLeft(float[] topPx, float[] botPx)
    {
        float Height(int a, int b)
        {
            var sum = 0f;
            var n = 0;
            for (var i = a; i <= b; i++)
            {
                if (float.IsNaN(topPx[i]) || float.IsNaN(botPx[i])) continue;
                sum += botPx[i] - topPx[i];
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }
        var span = Math.Max(2, topPx.Length / 7);
        var left = Height(0, span);
        var right = Height(topPx.Length - 1 - span, topPx.Length - 1);
        return left <= right + 1.5f;
    }

    private static bool TopNoseIsLeft(bool[] mask, int w, Box box)
    {
        float Width(int x0, int x1)
        {
            var sum = 0f;
            var n = 0;
            for (var x = x0; x <= x1; x++)
            {
                var top = -1;
                var bot = -1;
                for (var y = box.Y0; y <= box.Y1; y++)
                {
                    if ((uint)x >= (uint)w || !mask[y * w + x]) continue;
                    if (top < 0) top = y;
                    bot = y;
                }
                if (top >= 0) { sum += bot - top; n++; }
            }
            return n == 0 ? 0f : sum / n;
        }
        var span = Math.Max(1, box.W / 7);
        return Width(box.X0, box.X0 + span) <= Width(box.X1 - span, box.X1);
    }

    private static string DetectGrille(Image<Rgba32> image, Box front)
    {
        var darkCols = new int[front.W];
        var y0 = front.Y0 + (int)(front.H * 0.38f);
        var y1 = front.Y0 + (int)(front.H * 0.72f);
        for (var x = front.X0; x <= front.X1; x++)
        {
            var dark = 0;
            for (var y = y0; y <= y1; y++)
            {
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                if ((image[x, y].R + image[x, y].G + image[x, y].B) / 3f < 80f) dark++;
            }
            darkCols[x - front.X0] = dark;
        }
        var mid0 = front.W * 28 / 100;
        var mid1 = front.W * 72 / 100;
        var left = 0;
        var right = 0;
        var gap = 0;
        var center = front.W / 2;
        for (var i = mid0; i < center - 1; i++) if (darkCols[i] > 2) left++;
        for (var i = center + 1; i <= mid1; i++) if (darkCols[i] > 2) right++;
        for (var i = center - 1; i <= center + 1; i++) if (i >= 0 && i < darkCols.Length && darkCols[i] <= 2) gap++;
        if (left >= 2 && right >= 2 && gap >= 1) return "twin-kidney";

        var upper = 0;
        var lower = 0;
        var yu = front.Y0 + (int)(front.H * 0.42f);
        var yl = front.Y0 + (int)(front.H * 0.64f);
        for (var x = front.X0 + mid0; x <= front.X0 + mid1; x++)
        {
            if (IsDark(image, x, yu)) upper++;
            if (IsDark(image, x, yl)) lower++;
        }
        if (lower > upper * 1.35f && lower > 3) return "split-sport";
        return "single-hex";
    }

    private static string DetectSpoiler(float[] top, BlueprintDetail detail)
    {
        var roof = Sample(top, 0.55f);
        var trunk = Sample(top, 0.86f);
        var tail = Math.Max(Sample(top, 0.93f), Sample(top, 0.97f));
        if (tail > roof * 0.98f && tail > trunk + detail.Height * 0.05f) return "tall-wing";
        if (detail.BodyClass is "SUV" or "Pickup") return "roof";
        if (trunk < roof * 0.88f && tail > trunk + 0.025f) return "lip";
        return "none";
    }

    private static string DetectHood(Image<Rgba32> image, Box side, bool noseLeft, BlueprintDetail detail)
    {
        var u0 = 0.10f;
        var u1 = Math.Clamp(detail.WindshieldT > 0.05f ? detail.WindshieldT - 0.02f : 0.30f, 0.16f, 0.34f);
        var accent = 0;
        var dark = 0;
        var n = 0;
        var y0 = side.Y0 + side.H * 28 / 100;
        var y1 = side.Y0 + side.H * 62 / 100;
        for (var y = y0; y <= y1; y++)
        {
            for (var s = 0; s <= 12; s++)
            {
                var u = u0 + (u1 - u0) * (s / 12f);
                var along = (int)Math.Round(u * (side.W - 1));
                var x = noseLeft ? side.X0 + along : side.X1 - along;
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                var p = image[x, y];
                n++;
                if (p.R > 150 && p.G > 130 && p.B < 130 && p.R > p.B + 20) accent++;
                if ((p.R + p.G + p.B) / 3f < 60f) dark++;
            }
        }
        if (n > 0 && accent > n * 0.012f) return "scoop";
        if (n > 0 && dark > n * 0.05f) return "dual-vents";
        return "smooth";
    }

    private static bool DetectRoofRails(float[] topPx, float roofPx, float bodyHeightPx)
    {
        var hits = 0;
        var i0 = topPx.Length / 3;
        var i1 = topPx.Length * 2 / 3;
        for (var i = i0; i < i1; i++)
            if (topPx[i] < roofPx - bodyHeightPx * 0.025f) hits++;
        return hits > (i1 - i0) * 0.18f;
    }

    private static void FitGreenhouseFromRoof(BlueprintDetail detail)
    {
        if (detail.UpperRoofline.Length != Stations) return;
        var roof = detail.UpperRoofline;
        var peak = roof.Max();
        var rise0 = -1;
        var rise1 = -1;
        var bestRise = 0f;
        for (var i = (int)(Stations * 0.18f); i < (int)(Stations * 0.52f); i++)
        {
            var slope = roof[Math.Min(Stations - 1, i + 2)] - roof[i];
            if (slope > bestRise)
            {
                bestRise = slope;
                rise0 = i;
            }
        }
        if (rise0 < 0 || bestRise < peak * 0.04f) return;
        while (rise0 > 2 && roof[rise0] - roof[rise0 - 1] > bestRise * 0.18f) rise0--;
        rise1 = rise0;
        while (rise1 < Stations - 3 && roof[rise1 + 1] < peak - 0.025f) rise1++;

        var drop = rise1;
        while (drop < Stations - 3 && roof[drop] >= peak - 0.04f) drop++;
        if (!detail.ThreeBox)
        {
            while (drop < (int)(Stations * 0.90f) && roof[drop] >= peak - 0.10f) drop++;
        }
        else
        {
            while (drop < (int)(Stations * 0.78f) && roof[drop] >= peak - 0.055f) drop++;
        }

        var wind = rise0 / (float)(Stations - 1);
        var roofStart = Math.Clamp(rise1 / (float)(Stations - 1), wind + 0.06f, 0.62f);
        var roofEnd = Math.Clamp(drop / (float)(Stations - 1), roofStart + 0.14f, detail.ThreeBox ? 0.76f : 0.94f);
        if (wind is < 0.20f or > 0.48f) return;
        detail.WindshieldT = wind;
        detail.RoofStartT = roofStart;
        detail.RoofEndT = roofEnd;
        detail.TrunkT = Math.Clamp(roofEnd + (detail.ThreeBox ? 0.08f : 0.03f), roofEnd, 0.96f);
        if (detail.GreenhouseMask.Length == Stations)
        {
            for (var i = 0; i < Stations; i++)
            {
                var t = i / (float)(Stations - 1);
                detail.GreenhouseMask[i] = t >= wind && t <= roofEnd;
            }
        }
    }

    private static BlueprintDetailBox? FindLamp(Image<Rgba32> image, Box view, bool left, bool red)
    {
        var x0 = left ? view.X0 + view.W * 2 / 100 : view.X0 + view.W * 52 / 100;
        var x1 = left ? view.X0 + view.W * 48 / 100 : view.X1 - view.W * 2 / 100;
        var y0 = view.Y0 + (int)(view.H * (red ? 0.28f : 0.40f));
        var y1 = view.Y0 + (int)(view.H * (red ? 0.62f : 0.70f));
        var bw = Math.Max(1, x1 - x0 + 1);
        var bh = Math.Max(1, y1 - y0 + 1);
        var match = new bool[bw * bh];
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                var p = image[x, y];
                var brightness = (p.R + p.G + p.B) / 3f;
                var hit = red
                    ? p.R > 110 && p.R > p.G + 25 && p.R > p.B + 25
                    : LampPixel(p, brightness);
                match[(y - y0) * bw + (x - x0)] = hit;
            }
        }

        var bestScore = 0f;
        BlueprintDetailBox? best = null;
        var seen = new bool[match.Length];
        var stack = new Stack<int>();
        for (var start = 0; start < match.Length; start++)
        {
            if (!match[start] || seen[start]) continue;
            var minX = bw;
            var minY = bh;
            var maxX = 0;
            var maxY = 0;
            var hits = 0;
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                var lx = id % bw;
                var ly = id / bw;
                hits++;
                if (lx < minX) minX = lx;
                if (ly < minY) minY = ly;
                if (lx > maxX) maxX = lx;
                if (ly > maxY) maxY = ly;
                for (var oy = -1; oy <= 1; oy++)
                for (var ox = -1; ox <= 1; ox++)
                {
                    var nx = lx + ox;
                    var ny = ly + oy;
                    if ((uint)nx >= (uint)bw || (uint)ny >= (uint)bh) continue;
                    var nid = ny * bw + nx;
                    if (!match[nid] || seen[nid]) continue;
                    seen[nid] = true;
                    stack.Push(nid);
                }
            }
            var width = (maxX - minX + 1) / (float)view.W;
            var height = (maxY - minY + 1) / (float)view.H;
            if (hits < 8 || width is < 0.05f or > 0.36f || height is < 0.03f or > 0.22f) continue;
            var outer = left ? 1f - (minX + maxX) * 0.5f / view.W : (x0 - view.X0 + (minX + maxX) * 0.5f) / view.W;
            var score = hits * (0.6f + outer);
            if (score <= bestScore) continue;
            bestScore = score;
            best = new BlueprintDetailBox
            {
                U0 = (x0 - view.X0 + minX) / (float)view.W,
                V0 = (y0 - view.Y0 + minY) / (float)view.H,
                U1 = (x0 - view.X0 + maxX) / (float)view.W,
                V1 = (y0 - view.Y0 + maxY) / (float)view.H
            };
        }
        return best;
    }

    private static bool LampPixel(Rgba32 p, float brightness)
    {
        var max = Math.Max(p.R, Math.Max(p.G, p.B));
        var min = Math.Min(p.R, Math.Min(p.G, p.B));
        var sat = max == 0 ? 0f : (max - min) / (float)max;
        // Clear lamp lenses and LED signatures, not the pale windshield or watermark.
        if (brightness > 168f && brightness < 246f && sat < 0.22f) return true;
        if (p.B > 150 && p.G > 140 && p.R > 120 && p.B + 16 >= p.R && sat < 0.35f && brightness > 150f) return true;
        return p.R > 175 && p.G > 145 && p.B < 110 && p.R > p.B + 50;
    }

    private static int CountExhausts(Image<Rgba32> image, Box rear)
    {
        var y0 = rear.Y0 + (int)(rear.H * 0.70f);
        var runs = 0;
        var inside = false;
        for (var x = rear.X0; x <= rear.X1; x++)
        {
            var hit = false;
            for (var y = y0; y <= rear.Y1; y++)
            {
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                var p = image[x, y];
                var v = (p.R + p.G + p.B) / 3f;
                if (v > 145f && Math.Abs(p.R - p.B) < 30 && v < 235f) hit = true;
                if (v < 55f) hit = true;
            }
            if (hit && !inside) runs++;
            inside = hit;
        }
        return runs >= 3 ? 4 : 2;
    }

    private static string SampleAccent(Image<Rgba32> image, Box front)
    {
        long r = 0, g = 0, b = 0, n = 0;
        var y0 = front.Y0 + (int)(front.H * 0.40f);
        var y1 = front.Y0 + (int)(front.H * 0.62f);
        var x0 = front.X0 + (int)(front.W * 0.30f);
        var x1 = front.X0 + (int)(front.W * 0.70f);
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                var p = image[x, y];
                if (p.R > 140 && p.G > 110 && p.B < 120 && p.R > p.B + 30)
                {
                    r += p.R; g += p.G; b += p.B; n++;
                }
            }
        }
        if (n < 8) return "#C5CDD6";
        return $"#{(int)(r / n):X2}{(int)(g / n):X2}{(int)(b / n):X2}";
    }

    private static BlueprintDetailBox DefaultLamp(bool left, bool front) => new()
    {
        U0 = left ? 0.08f : 0.68f,
        U1 = left ? 0.32f : 0.92f,
        V0 = front ? 0.34f : 0.30f,
        V1 = front ? 0.52f : 0.48f
    };

    private static Box TightBox(bool[] mask, int w, Box box)
    {
        var rows = new int[box.H];
        var cols = new int[box.W];
        for (var y = box.Y0; y <= box.Y1; y++)
        {
            for (var x = box.X0; x <= box.X1; x++)
            {
                if (!mask[y * w + x]) continue;
                rows[y - box.Y0]++;
                cols[x - box.X0]++;
            }
        }
        var rowNeed = Math.Max(2, (int)(box.W * 0.08f));
        var colNeed = Math.Max(2, (int)(box.H * 0.10f));
        var y0 = 0;
        var y1 = box.H - 1;
        var x0 = 0;
        var x1 = box.W - 1;
        while (y0 < y1 && rows[y0] < rowNeed) y0++;
        while (y1 > y0 && rows[y1] < rowNeed) y1--;
        while (x0 < x1 && cols[x0] < colNeed) x0++;
        while (x1 > x0 && cols[x1] < colNeed) x1--;
        return new Box { X0 = box.X0 + x0, Y0 = box.Y0 + y0, X1 = box.X0 + x1, Y1 = box.Y0 + y1 };
    }

    private static List<Box> Components(bool[] mask, int w, int h, int minArea)
    {
        var seen = new bool[mask.Length];
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        var boxes = new List<Box>();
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
                var minX = x; var maxX = x; var minY = y; var maxY = y; var area = 0;
                while (head < tail)
                {
                    var cx = qx[head];
                    var cy = qy[head];
                    head++;
                    area++;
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
                        if (!mask[ni] || seen[ni]) continue;
                        seen[ni] = true;
                        qx[tail] = nx;
                        qy[tail] = ny;
                        tail++;
                    }
                }
                if (area >= minArea)
                    boxes.Add(new Box { X0 = minX, Y0 = minY, X1 = maxX, Y1 = maxY });
            }
        }
        return boxes;
    }

    private static bool[] KeepLargeComponents(bool[] mask, int w, int h, int minArea)
    {
        var keep = new bool[mask.Length];
        var seen = new bool[mask.Length];
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        var cells = new int[mask.Length];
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
                while (head < tail)
                {
                    var cx = qx[head];
                    var cy = qy[head];
                    cells[head] = cy * w + cx;
                    head++;
                    for (var oy = -1; oy <= 1; oy++)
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
                if (tail < minArea) continue;
                for (var i = 0; i < tail; i++)
                    keep[cells[i]] = true;
            }
        }
        return keep;
    }

    private static bool[] Close(bool[] src, int w, int h, int radius)
    {
        return Erode(Dilate(src, w, h, radius), w, h, radius);
    }

    private static bool[] Dilate(bool[] src, int w, int h, int radius)
    {
        var dst = new bool[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (!src[y * w + x]) continue;
                for (var oy = -radius; oy <= radius; oy++)
                for (var ox = -radius; ox <= radius; ox++)
                {
                    var nx = x + ox;
                    var ny = y + oy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    dst[ny * w + nx] = true;
                }
            }
        }
        return dst;
    }

    private static bool[] Erode(bool[] src, int w, int h, int radius)
    {
        var dst = new bool[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var keep = true;
                for (var oy = -radius; oy <= radius && keep; oy++)
                for (var ox = -radius; ox <= radius && keep; ox++)
                {
                    var nx = x + ox;
                    var ny = y + oy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h || !src[ny * w + nx]) keep = false;
                }
                dst[y * w + x] = keep;
            }
        }
        return dst;
    }

    private static void FillGaps(float[] values)
    {
        var last = -1;
        for (var i = 0; i < values.Length; i++)
        {
            if (float.IsNaN(values[i])) continue;
            if (last >= 0 && i - last > 1)
            {
                for (var k = last + 1; k < i; k++)
                {
                    var t = (k - last) / (float)(i - last);
                    values[k] = values[last] + (values[i] - values[last]) * t;
                }
            }
            else if (last < 0)
            {
                for (var k = 0; k < i; k++) values[k] = values[i];
            }
            last = i;
        }
        if (last >= 0)
            for (var k = last + 1; k < values.Length; k++) values[k] = values[last];
        else
            Array.Fill(values, 0f);
    }

    private static float[] SmoothCopy(float[] values, int radius)
    {
        var copy = (float[])values.Clone();
        Smooth(copy, radius);
        return copy;
    }

    private static float MedianSlice(float[] values, float a, float b)
    {
        var i0 = Math.Clamp((int)(a * (values.Length - 1)), 0, values.Length - 1);
        var i1 = Math.Clamp((int)(b * (values.Length - 1)), i0, values.Length - 1);
        var slice = values[i0..(i1 + 1)].OrderBy(v => v).ToArray();
        return slice.Length == 0 ? 0f : slice[slice.Length / 2];
    }

    private static bool NearArch(float t, float axle, float radiusT) => Math.Abs(t - axle) < Math.Max(0.055f, radiusT * 1.2f);

    private static bool IsDark(Image<Rgba32> image, int x, int y)
    {
        if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) return false;
        var p = image[x, y];
        return (p.R + p.G + p.B) / 3f < 80f;
    }

    private static void Smooth(float[] values, int radius)
    {
        if (values.Length == 0) return;
        var copy = (float[])values.Clone();
        for (var i = 0; i < values.Length; i++)
        {
            var sum = 0f;
            var wsum = 0f;
            for (var k = -radius; k <= radius; k++)
            {
                var j = i + k;
                if ((uint)j >= (uint)values.Length) continue;
                var w = radius + 1 - Math.Abs(k);
                sum += copy[j] * w;
                wsum += w;
            }
            values[i] = sum / Math.Max(1e-4f, wsum);
        }
    }

    private static void Median(float[] values, int radius)
    {
        if (values.Length == 0) return;
        var copy = (float[])values.Clone();
        var window = new float[radius * 2 + 1];
        for (var i = 0; i < values.Length; i++)
        {
            var n = 0;
            for (var k = -radius; k <= radius; k++)
            {
                var j = Math.Clamp(i + k, 0, values.Length - 1);
                window[n++] = copy[j];
            }
            Array.Sort(window, 0, n);
            values[i] = window[n / 2];
        }
    }

    private static void CubicSmooth(float[] values)
    {
        if (values.Length < 4) return;
        var copy = (float[])values.Clone();
        for (var i = 1; i < values.Length - 1; i++)
            values[i] = (copy[i - 1] + 2f * copy[i] + copy[i + 1]) * 0.25f;
    }

    /// <summary>
    /// Flood-fill each orthographic view from its border and keep the largest car component
    /// so titles, scale bars, and diagonal watermarks cannot stretch the silhouette.
    /// </summary>
    private static bool[] IsolateViewSilhouettes(Image<Rgba32> image, bool[] mask, Views views)
    {
        var w = image.Width;
        var h = image.Height;
        var isolated = new bool[mask.Length];
        foreach (var box in new[] { views.Side, views.Top, views.Front, views.Rear })
            IsolateOneView(image, mask, isolated, w, h, box);
        return isolated;
    }

    private static void IsolateOneView(Image<Rgba32> image, bool[] mask, bool[] dest, int w, int h, Box box)
    {
        var pad = 4;
        var x0 = Math.Max(0, box.X0 - pad);
        var y0 = Math.Max(0, box.Y0 - pad);
        var x1 = Math.Min(w - 1, box.X1 + pad);
        var y1 = Math.Min(h - 1, box.Y1 + pad);
        var bw = x1 - x0 + 1;
        var bh = y1 - y0 + 1;
        var local = new bool[bw * bh];
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var p = image[x, y];
                var brightness = (p.R + p.G + p.B) / 3f;
                var max = Math.Max(p.R, Math.Max(p.G, p.B));
                var min = Math.Min(p.R, Math.Min(p.G, p.B));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                // Keep paint, glass, lamps, and dark outlines. Drop pale watermark strokes.
                var body = mask[y * w + x] || (sat > 0.14f && brightness < 230f) || brightness < 88f;
                if (brightness > 232f && sat < 0.10f) body = false;
                local[(y - y0) * bw + (x - x0)] = body;
            }
        }

        var background = new bool[local.Length];
        var qx = new int[local.Length];
        var qy = new int[local.Length];
        var head = 0;
        var tail = 0;
        void Push(int x, int y)
        {
            if ((uint)x >= (uint)bw || (uint)y >= (uint)bh) return;
            var i = y * bw + x;
            if (background[i] || local[i]) return;
            background[i] = true;
            qx[tail] = x;
            qy[tail] = y;
            tail++;
        }
        for (var x = 0; x < bw; x++) { Push(x, 0); Push(x, bh - 1); }
        for (var y = 0; y < bh; y++) { Push(0, y); Push(bw - 1, y); }
        while (head < tail)
        {
            var cx = qx[head];
            var cy = qy[head];
            head++;
            Push(cx - 1, cy);
            Push(cx + 1, cy);
            Push(cx, cy - 1);
            Push(cx, cy + 1);
        }

        var foreground = new bool[local.Length];
        for (var i = 0; i < local.Length; i++)
            foreground[i] = !background[i];
        foreground = Close(foreground, bw, bh, 1);
        KeepLargest(foreground, bw, bh);

        for (var y = 0; y < bh; y++)
        for (var x = 0; x < bw; x++)
        {
            if (!foreground[y * bw + x]) continue;
            dest[(y0 + y) * w + (x0 + x)] = true;
        }
    }

    private static void KeepLargest(bool[] mask, int w, int h)
    {
        var seen = new bool[mask.Length];
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        var best = new List<int>();
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var start = y * w + x;
                if (!mask[start] || seen[start]) continue;
                var cells = new List<int>();
                var head = 0;
                var tail = 0;
                qx[tail] = x;
                qy[tail] = y;
                tail++;
                seen[start] = true;
                while (head < tail)
                {
                    var cx = qx[head];
                    var cy = qy[head];
                    cells.Add(cy * w + cx);
                    head++;
                    for (var oy = -1; oy <= 1; oy++)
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
                if (cells.Count > best.Count) best = cells;
            }
        }
        Array.Clear(mask);
        foreach (var i in best) mask[i] = true;
    }

    private static void StripThinProtrusions(float[] topPx)
    {
        if (topPx.Length < 8) return;
        var copy = (float[])topPx.Clone();
        var win = Math.Max(3, topPx.Length / 28);
        for (var i = 0; i < topPx.Length; i++)
        {
            var samples = new List<float>();
            for (var k = -win; k <= win; k++)
            {
                var j = Math.Clamp(i + k, 0, topPx.Length - 1);
                samples.Add(copy[j]);
            }
            samples.Sort();
            var median = samples[samples.Count / 2];
            // A wing, antenna, or roof-rail spike sits well above the local body line.
            if (copy[i] < median - Math.Max(3f, topPx.Length * 0.012f))
                topPx[i] = median;
        }
    }

    private static float MeasureTireBlobRadius(Image<Rgba32> image, Box side, bool noseLeft, int frontPx, int rearPx, float tirePx)
    {
        float RadiusAt(int along)
        {
            var cx = noseLeft ? side.X0 + along : side.X1 - along;
            var y0 = Math.Max(side.Y0, (int)tirePx - side.H * 45 / 100);
            var minY = int.MaxValue;
            var maxY = int.MinValue;
            var hits = 0;
            var half = Math.Max(6, side.W / 16);
            for (var y = y0; y <= side.Y1; y++)
            {
                for (var x = cx - half; x <= cx + half; x++)
                {
                    if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) continue;
                    var p = image[x, y];
                    var brightness = (p.R + p.G + p.B) / 3f;
                    var max = Math.Max(p.R, Math.Max(p.G, p.B));
                    var min = Math.Min(p.R, Math.Min(p.G, p.B));
                    if (brightness > 92f || max - min > 55) continue;
                    hits++;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            if (hits < 18 || maxY <= minY) return 0f;
            return (maxY - minY) * 0.50f;
        }
        var a = RadiusAt(frontPx);
        var b = RadiusAt(rearPx);
        if (a < 4f && b < 4f) return 0f;
        if (a < 4f) return b;
        if (b < 4f) return a;
        return 0.5f * (a + b);
    }

    private static void PreserveSilhouette(BlueprintDetail detail)
    {
        if (detail.UpperRoofline.Length != Stations) return;
        var roof = detail.UpperRoofline;
        var peak = 0f;
        for (var i = (int)(Stations * 0.40f); i <= (int)(Stations * 0.64f); i++)
            peak = Math.Max(peak, roof[i]);
        if (peak < 0.8f) peak = detail.Height;

        if (detail.BodyClass is not "SUV" and not "Pickup")
        {
            var hoodSamples = new List<float>();
            for (var i = 0; i < Stations; i++)
            {
                var t = i / (float)(Stations - 1);
                if (t is >= 0.10f and <= 0.24f) hoodSamples.Add(roof[i]);
            }
            hoodSamples.Sort();
            var hood = hoodSamples.Count > 0 ? hoodSamples[hoodSamples.Count / 2] : peak * 0.54f;
            var hoodTarget = Math.Clamp(hood, peak * 0.50f, peak * 0.58f);
            var wind = Math.Clamp(detail.WindshieldT, 0.26f, 0.40f);
            for (var i = 0; i < Stations; i++)
            {
                var t = i / (float)(Stations - 1);
                if (t < 0.04f)
                {
                    roof[i] = Math.Min(roof[i], hoodTarget * 0.92f);
                    continue;
                }
                if (t <= wind - 0.015f)
                {
                    var rise = SmoothStep((t - 0.08f) / Math.Max(0.08f, wind - 0.10f));
                    var flat = hoodTarget + (peak * 0.60f - hoodTarget) * rise * 0.35f;
                    roof[i] = roof[i] * 0.35f + flat * 0.65f;
                    roof[i] = Math.Clamp(roof[i], peak * 0.48f, peak * 0.62f);
                }
            }
        }
        else
        {
            var hoodTarget = peak * 0.56f;
            for (var i = 0; i < Stations; i++)
            {
                var t = i / (float)(Stations - 1);
                if (t is >= 0.06f and <= 0.22f)
                    roof[i] = Math.Clamp(roof[i] * 0.45f + hoodTarget * 0.55f, peak * 0.50f, peak * 0.62f);
            }
        }

        if (detail.ThreeBox)
        {
            var dropT = 0.70f;
            for (var i = (int)(Stations * 0.52f); i < (int)(Stations * 0.84f); i++)
            {
                if (roof[i] < peak * 0.93f)
                {
                    dropT = i / (float)(Stations - 1);
                    break;
                }
            }
            dropT = Math.Clamp(dropT, 0.64f, 0.76f);
            detail.RoofEndT = dropT;
            detail.TrunkT = Math.Clamp(dropT + 0.10f, 0.76f, 0.90f);
            if (detail.WindshieldT is < 0.24f or > 0.40f)
                detail.WindshieldT = 0.32f;
            if (detail.RoofStartT <= detail.WindshieldT + 0.05f || detail.RoofStartT > 0.54f)
                detail.RoofStartT = Math.Clamp(detail.WindshieldT + 0.11f, detail.WindshieldT + 0.08f, 0.52f);

            var trunkSamples = new List<float>();
            for (var i = 0; i < Stations; i++)
            {
                var t = i / (float)(Stations - 1);
                if (t is >= 0.82f and <= 0.93f) trunkSamples.Add(roof[i]);
            }
            trunkSamples.Sort();
            var measuredTrunk = trunkSamples.Count > 0 ? trunkSamples[trunkSamples.Count / 2] : peak * 0.66f;
            var trunk = Math.Clamp(measuredTrunk, peak * 0.62f, peak * 0.70f);
            for (var i = 0; i < Stations; i++)
            {
                var t = i / (float)(Stations - 1);
                if (t <= dropT) continue;
                if (t < detail.TrunkT)
                {
                    var k = SmoothStep((t - dropT) / Math.Max(0.03f, detail.TrunkT - dropT));
                    roof[i] = peak * (1f - k) + trunk * k;
                    roof[i] = Math.Min(roof[i], peak - 0.04f);
                }
                else
                {
                    var tail = t > 0.94f ? trunk - 0.04f * SmoothStep((t - 0.94f) / 0.06f) : trunk;
                    roof[i] = tail;
                }
            }
            if (detail.GreenhouseMask.Length == Stations)
            {
                for (var i = 0; i < Stations; i++)
                {
                    var t = i / (float)(Stations - 1);
                    detail.GreenhouseMask[i] = t >= detail.WindshieldT && t <= detail.RoofEndT;
                }
            }
        }
        else
        {
            detail.RoofEndT = Math.Clamp(Math.Max(detail.RoofEndT, 0.80f), 0.78f, 0.88f);
            for (var i = 0; i < Stations; i++)
            {
                var t = i / (float)(Stations - 1);
                if (t < 0.74f) continue;
                var k = SmoothStep((t - 0.74f) / 0.26f);
                roof[i] = Math.Min(roof[i], peak * (1f - 0.30f * k));
            }
        }

        detail.Height = Math.Clamp(Math.Max(detail.Height, peak), 1.20f, 2.10f);
        Smooth(detail.UpperRoofline, 1);
    }

    private static void RoundPlanform(BlueprintDetail detail)
    {
        if (detail.BodyHalfWidth.Length != Stations) return;
        var mid = Math.Max(0.4f, Sample(detail.BodyHalfWidth, 0.50f));
        for (var i = 0; i < Stations; i++)
        {
            var t = i / (float)(Stations - 1);
            var half = detail.BodyHalfWidth[i];
            if (t < 0.16f)
            {
                var u = t / 0.16f;
                var pinch = MathF.Pow(1f - u, 1.35f);
                half = Math.Min(half, mid * (1f - 0.30f * pinch));
            }
            else if (t > 0.84f)
            {
                var u = (1f - t) / 0.16f;
                var pinch = MathF.Pow(1f - u, 1.25f);
                half = Math.Min(half, mid * (1f - 0.28f * pinch));
            }
            detail.BodyHalfWidth[i] = Math.Max(mid * 0.62f, half);
            if (detail.CabinHalfWidth.Length == Stations)
                detail.CabinHalfWidth[i] = Math.Min(detail.CabinHalfWidth[i], detail.BodyHalfWidth[i] * 0.90f);
        }
        Smooth(detail.BodyHalfWidth, 2);
        Smooth(detail.CabinHalfWidth, 2);
    }

    private static void ApplySportWheelStance(BlueprintDetail detail)
    {
        var suv = detail.BodyClass is "SUV" or "Pickup";
        var floor = suv ? 0.39f : 0.345f;
        var ceil = suv ? 0.415f : 0.362f;
        if (detail.WheelRadius < floor)
            detail.WheelRadius = floor;
        detail.WheelRadius = Math.Clamp(detail.WheelRadius, floor, ceil);
        detail.WheelWidth = suv ? 0.275f : 0.255f;
    }

    private static void CorrectShortLength(BlueprintDetail detail)
    {
        var span = detail.RearAxleT - detail.FrontAxleT;
        if (span < 0.40f) return;
        var wheelbase = span * detail.Length;
        var ratio = wheelbase / Math.Max(0.4f, detail.Length);
        if (wheelbase is < 2.35f or > 3.25f) return;
        if (detail.Length >= 4.35f && ratio <= 0.64f) return;
        var target = detail.BodyClass is "SUV" or "Pickup" ? 0.585f : 0.568f;
        detail.Length = Math.Clamp(wheelbase / target, 3.8f, 5.6f);
    }

    private static void SeparateRearWing(BlueprintDetail detail)
    {
        if (detail.SpoilerType != "tall-wing" || detail.UpperRoofline.Length != Stations) return;
        var roof = Sample(detail.UpperRoofline, 0.55f);
        var deck = Math.Min(Sample(detail.UpperRoofline, 0.80f), roof * 0.80f);
        deck = Math.Clamp(deck, roof * 0.68f, roof * 0.84f);
        for (var i = 0; i < Stations; i++)
        {
            var t = i / (float)(Stations - 1);
            if (t <= 0.84f) continue;
            var drop = SmoothStep((t - 0.84f) / 0.16f);
            var tail = deck - 0.10f * drop;
            detail.UpperRoofline[i] = Math.Min(detail.UpperRoofline[i], tail);
        }
    }

    private static void StabilizeGreenhouse(BlueprintDetail detail)
    {
        if (detail.UpperRoofline.Length != Stations || detail.WindowSill.Length != Stations) return;
        var roofMid = Sample(detail.UpperRoofline, 0.55f);
        var samples = new List<float>();
        for (var i = 0; i < Stations; i++)
        {
            var t = i / (float)(Stations - 1);
            if (t < 0.34f || t > 0.78f) continue;
            if (detail.GreenhouseMask.Length == Stations && !detail.GreenhouseMask[i]) continue;
            var sill = detail.WindowSill[i];
            var roof = detail.UpperRoofline[i];
            if (sill > roof * 0.52f && sill < roof * 0.84f)
                samples.Add(sill);
        }
        samples.Sort();
        var belt = samples.Count >= 3 ? samples[samples.Count / 2] : roofMid * (detail.BodyClass == "SUV" ? 0.70f : 0.68f);
        belt = Math.Clamp(belt, detail.Height * 0.56f, detail.Height * 0.76f);

        var cabin0 = detail.WindshieldT;
        var cabin1 = detail.ThreeBox ? detail.RoofEndT : Math.Max(detail.RoofEndT, 0.86f);
        for (var i = 0; i < Stations; i++)
        {
            var t = i / (float)(Stations - 1);
            var roof = detail.UpperRoofline[i];
            if (t >= cabin0 && t <= cabin1)
            {
                detail.WindowSill[i] = Math.Min(belt, roof - 0.18f);
                detail.GreenhouseTop[i] = Math.Max(detail.WindowSill[i] + 0.16f, roof - 0.015f);
                if (detail.GreenhouseMask.Length == Stations)
                    detail.GreenhouseMask[i] = true;
            }
            else
            {
                detail.WindowSill[i] = roof;
                detail.GreenhouseTop[i] = roof;
                if (detail.GreenhouseMask.Length == Stations)
                    detail.GreenhouseMask[i] = false;
            }
        }
        Smooth(detail.WindowSill, 2);
        Smooth(detail.GreenhouseTop, 2);
    }

    private static float SmoothStep(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static void ScaleSpline(float[] values, float scale)
    {
        if (values == null) return;
        for (var i = 0; i < values.Length; i++)
            values[i] *= scale;
    }

    private static bool Contains(string name, params string[] tokens) =>
        tokens.Any(token => name.Contains(token, StringComparison.OrdinalIgnoreCase));
}
