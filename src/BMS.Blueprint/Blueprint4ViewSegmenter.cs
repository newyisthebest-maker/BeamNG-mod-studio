// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BMS.Blueprint;

/// <summary>One cleaned orthographic view, nose at the left, ready for SDF sampling.</summary>
public sealed class BlueprintAlignedView
{
    public string Name { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public byte[] Rgb { get; set; } = [];
    public bool[] Mask { get; set; } = [];
    public float[] Sdf { get; set; } = [];
}

/// <summary>Four aligned blueprint views plus the meter scale measured from the sheet.</summary>
public sealed class BlueprintFourView
{
    public BlueprintAlignedView Side { get; set; } = new();
    public BlueprintAlignedView Top { get; set; } = new();
    public BlueprintAlignedView Front { get; set; } = new();
    public BlueprintAlignedView Rear { get; set; } = new();
    public float Length { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float WheelRadius { get; set; }
    public float WheelWidth { get; set; }
    public float FrontAxleU { get; set; }
    public float RearAxleU { get; set; }
    public float WheelCenterV { get; set; }
    public float BodyWidth { get; set; }
    public string PaintHex { get; set; } = "#4A6A88";
    public bool CarbonRoof { get; set; }
}

/// <summary>
/// Crops the four orthographic views from a blueprint sheet, keeps the car body,
/// fills window holes, and aligns every view to one physical frame.
/// </summary>
public static class Blueprint4ViewSegmenter
{
    public static BlueprintFourView Segment(string path)
    {
        using var image = Load(path);
        var w = image.Width;
        var h = image.Height;
        var ink = BuildInk(image);
        var boxes = FindViewBoxes(image, ink, w, h);
        var sideBox = boxes.OrderByDescending(b => b.W / (float)Math.Max(1, b.H)).First();
        var topBox = boxes.Where(b => b != sideBox).OrderByDescending(b => b.W / (float)Math.Max(1, b.H)).First();
        var ends = boxes.Where(b => b != sideBox && b != topBox).OrderBy(b => b.Cy).ToList();
        if (ends.Count < 2)
            throw new InvalidOperationException("The front and rear views of the car blueprint are missing.");

        var side = ExtractView(image, ink, sideBox, "side");
        var top = ExtractView(image, ink, topBox, "top");
        var front = ExtractView(image, ink, ends[0], "front");
        var rear = ExtractView(image, ink, ends[1], "rear");

        if (!NoseIsLeft(side))
            side = FlipX(side);
        if (!TopNoseIsLeft(top))
            top = FlipX(top);
        // Front view is drawn as seen from the nose: image left is the car's right.
        // Flip it so u = 0 is the car's left, matching the rear after the rear is mirrored.
        front = FlipX(front);
        rear = FlipX(rear);

        var wheels = DetectWheels(side);
        InpaintWatermark(side.Rgb, side.Mask, side.Width, side.Height);
        InpaintWatermark(top.Rgb, top.Mask, top.Width, top.Height);
        InpaintWatermark(front.Rgb, front.Mask, front.Width, front.Height);
        InpaintWatermark(rear.Rgb, rear.Mask, rear.Width, rear.Height);

        // Length, height, and width come from this sheet's pixel aspect ratios.
        // The tire circle fitted on the side view is the only meter reference.
        var frontAspect = front.Width / (float)Math.Max(1, front.Height);
        var topAspect = top.Width / (float)Math.Max(1, top.Height);
        var radiusPx = Math.Max(4f, wheels.RadiusPx);
        var radiusMeters = 0.34f;
        var metersPerPx = radiusMeters / radiusPx;
        var length = side.Width * metersPerPx;
        var height = side.Height * metersPerPx;
        var width = height * frontAspect;
        var topWidth = length / Math.Max(0.2f, topAspect);
        if (topWidth > 1.2f && width > 1.2f && Math.Abs(topWidth - width) / width < 0.12f)
            width = 0.5f * width + 0.5f * topWidth;
        var bodyPx = BodyWidthPx(front);
        var bodyWidth = bodyPx * (height / Math.Max(1, front.Height));
        if (bodyWidth < width * 0.72f || bodyWidth > width)
            bodyWidth = width * 0.88f;

        // If the wheel scale lands outside a real car, rescale uniformly so the
        // blueprint aspect ratios stay intact.
        if (length < 3.6f || length > 6.2f)
        {
            var target = Math.Clamp(length, 3.6f, 6.2f);
            var scale = target / Math.Max(0.01f, length);
            length *= scale;
            width *= scale;
            height *= scale;
            bodyWidth *= scale;
            radiusMeters *= scale;
        }

        // Keep the tire the same fraction of body height that the sheet draws.
        radiusMeters = radiusPx * (height / Math.Max(1, side.Height));

        Upsample(ref side, 2);
        Upsample(ref top, 2);
        Upsample(ref front, 2);
        Upsample(ref rear, 2);

        side.Sdf = SignedDistance(side.Mask, side.Width, side.Height);
        top.Sdf = SignedDistance(top.Mask, top.Width, top.Height);
        front.Sdf = SignedDistance(front.Mask, front.Width, front.Height);
        rear.Sdf = SignedDistance(rear.Mask, rear.Width, rear.Height);

        return new BlueprintFourView
        {
            Side = side,
            Top = top,
            Front = front,
            Rear = rear,
            Length = length,
            Width = width,
            Height = height,
            BodyWidth = bodyWidth,
            WheelRadius = radiusMeters,
            WheelWidth = Math.Clamp(radiusMeters * 0.72f, 0.20f, 0.34f),
            FrontAxleU = wheels.FrontU,
            RearAxleU = wheels.RearU,
            WheelCenterV = wheels.CenterV,
            PaintHex = SamplePaint(side, top),
            CarbonRoof = DetectCarbonRoof(top, side)
        };
    }

    private static Image<Rgba32> Load(string path)
    {
        if (!File.Exists(path))
            throw new InvalidOperationException("Blueprint image not found.");
        var image = Image.Load<Rgba32>(path);
        if (image.Width < 80 || image.Height < 80)
        {
            image.Dispose();
            throw new InvalidOperationException("This image is too small to be a 4-view car blueprint.");
        }
        if (image.Width > 1600)
        {
            var nh = Math.Max(1, image.Height * 1600 / image.Width);
            image.Mutate(ctx => ctx.Resize(1600, nh));
        }
        return image;
    }

    private static bool[] BuildInk(Image<Rgba32> image)
    {
        var w = image.Width;
        var h = image.Height;
        var ink = new bool[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var p = image[x, y];
                var max = Math.Max(p.R, Math.Max(p.G, p.B));
                var min = Math.Min(p.R, Math.Min(p.G, p.B));
                var brightness = (p.R + p.G + p.B) / 3f;
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                if (brightness >= 236 && sat < 0.10f) continue;
                if (brightness >= 214 && sat < 0.07f) continue;
                ink[y * w + x] = true;
            }
        }
        return ink;
    }

    private sealed class Box
    {
        public int X0, Y0, X1, Y1;
        public int W => X1 - X0 + 1;
        public int H => Y1 - Y0 + 1;
        public float Cy => (Y0 + Y1) * 0.5f;
    }

    private static List<Box> FindViewBoxes(Image<Rgba32> image, bool[] ink, int w, int h)
    {
        // Watermark strokes are faint grey. If they stay in the connectivity mask they glue
        // neighboring views together, and a dimension bar can be mistaken for a car view.
        var connect = new bool[ink.Length];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = y * w + x;
            if (!ink[i]) continue;
            var p = image[x, y];
            var max = Math.Max(p.R, Math.Max(p.G, p.B));
            var min = Math.Min(p.R, Math.Min(p.G, p.B));
            var bri = (p.R + p.G + p.B) / 3f;
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            if (sat > 0.14f || bri < 130f) connect[i] = true;
        }
        connect = Dilate(connect, w, h, 2);

        var seen = new bool[connect.Length];
        var boxes = new List<(Box Box, int Count)>();
        var qx = new int[connect.Length];
        var qy = new int[connect.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var start = y * w + x;
                if (!connect[start] || seen[start]) continue;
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
                    {
                        for (var ox = -1; ox <= 1; ox++)
                        {
                            if (ox == 0 && oy == 0) continue;
                            var nx = cx + ox;
                            var ny = cy + oy;
                            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                            var ni = ny * w + nx;
                            if (!connect[ni] || seen[ni]) continue;
                            seen[ni] = true;
                            qx[tail] = nx;
                            qy[tail] = ny;
                            tail++;
                        }
                    }
                }
                if (count < Math.Max(80, w * h / 1200)) continue;
                boxes.Add((new Box { X0 = minX, Y0 = minY, X1 = maxX, Y1 = maxY }, count));
            }
        }
        var picked = boxes.OrderByDescending(b => b.Count).Take(4).Select(b => b.Box).ToList();
        if (picked.Count < 4)
            throw new InvalidOperationException("Could not find four car views on this blueprint sheet.");
        return picked;
    }

    private static bool[] Dilate(bool[] src, int w, int h, int radius)
    {
        var dst = new bool[src.Length];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (!src[y * w + x]) continue;
            var y0 = Math.Max(0, y - radius);
            var y1 = Math.Min(h - 1, y + radius);
            var x0 = Math.Max(0, x - radius);
            var x1 = Math.Min(w - 1, x + radius);
            for (var yy = y0; yy <= y1; yy++)
            for (var xx = x0; xx <= x1; xx++)
                dst[yy * w + xx] = true;
        }
        return dst;
    }

    private static BlueprintAlignedView ExtractView(Image<Rgba32> image, bool[] ink, Box box, string name)
    {
        var pad = 2;
        var x0 = Math.Max(0, box.X0 - pad);
        var y0 = Math.Max(0, box.Y0 - pad);
        var x1 = Math.Min(image.Width - 1, box.X1 + pad);
        var y1 = Math.Min(image.Height - 1, box.Y1 + pad);
        var cw = x1 - x0 + 1;
        var ch = y1 - y0 + 1;
        var local = new bool[cw * ch];
        var rgb = new byte[cw * ch * 3];
        for (var y = 0; y < ch; y++)
        {
            for (var x = 0; x < cw; x++)
            {
                var sx = x0 + x;
                var sy = y0 + y;
                var p = image[sx, sy];
                var i = y * cw + x;
                rgb[i * 3] = p.R;
                rgb[i * 3 + 1] = p.G;
                rgb[i * 3 + 2] = p.B;
                local[i] = ink[sy * image.Width + sx];
            }
        }
        KeepLargest(local, cw, ch);
        var solid = FillInterior(local, cw, ch);
        TightCrop(ref rgb, ref solid, ref cw, ref ch);
        if (name is "front" or "rear")
            StripLegendHeader(ref rgb, ref solid, ref cw, ref ch);
        return new BlueprintAlignedView { Name = name, Width = cw, Height = ch, Rgb = rgb, Mask = solid };
    }

    private static void StripLegendHeader(ref byte[] rgb, ref bool[] mask, ref int w, ref int h)
    {
        // Some sheets print a color legend across the top of the front view.
        // The roof crown of a light car is also bright, but it is short. A legend
        // pushes the painted roof farther down the crop and skews the front silhouette.
        var band = Math.Max(2, h / 12);
        var bright = 0;
        var seen = 0;
        for (var y = 0; y < band; y++)
        for (var x = 0; x < w; x++)
        {
            var i = y * w + x;
            if (!mask[i]) continue;
            seen++;
            var r = rgb[i * 3];
            var g = rgb[i * 3 + 1];
            var b = rgb[i * 3 + 2];
            var bri = (r + g + b) / 3f;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            if (bri > 180f && sat < 0.16f) bright++;
        }
        if (seen == 0 || bright < seen * 0.28f) return;

        var paintR = 0f;
        var paintG = 0f;
        var paintB = 0f;
        var paintN = 0;
        for (var i = 0; i < mask.Length; i++)
        {
            if (!mask[i]) continue;
            var r = rgb[i * 3];
            var g = rgb[i * 3 + 1];
            var b = rgb[i * 3 + 2];
            var bri = (r + g + b) / 3f;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max == 0 ? 0f : (max - min) / (float)max;
            if (sat < 0.22f || bri < 40f || bri > 190f) continue;
            paintR += r;
            paintG += g;
            paintB += b;
            paintN++;
        }
        if (paintN < 20) return;
        paintR /= paintN;
        paintG /= paintN;
        paintB /= paintN;

        var chip = -1;
        var limit = Math.Max(4, h / 4);
        for (var y = 0; y < limit; y++)
        {
            var foreign = 0;
            var x0 = w;
            var x1 = 0;
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                if (!mask[i]) continue;
                var r = rgb[i * 3];
                var g = rgb[i * 3 + 1];
                var b = rgb[i * 3 + 2];
                var bri = (r + g + b) / 3f;
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                var dist = MathF.Abs(r - paintR) + MathF.Abs(g - paintG) + MathF.Abs(b - paintB);
                if (sat > 0.35f && dist > 90f && bri > 50f)
                {
                    foreign++;
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                }
            }
            if (foreign > w * 0.12f && x1 - x0 > w * 0.35f) { chip = y; break; }
        }
        if (chip < 4) return;

        var crop = Math.Max(0, chip - 2);
        var nh = h - crop;
        var nextRgb = new byte[w * nh * 3];
        var nextMask = new bool[w * nh];
        for (var y = 0; y < nh; y++)
        {
            Array.Copy(rgb, (y + crop) * w * 3, nextRgb, y * w * 3, w * 3);
            Array.Copy(mask, (y + crop) * w, nextMask, y * w, w);
        }
        rgb = nextRgb;
        mask = nextMask;
        h = nh;
        TightCrop(ref rgb, ref mask, ref w, ref h);
    }

    private static void KeepLargest(bool[] mask, int w, int h)
    {
        var label = new int[mask.Length];
        var sizes = new List<int> { 0 };
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        var next = 1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var start = y * w + x;
                if (!mask[start] || label[start] != 0) continue;
                var head = 0;
                var tail = 0;
                qx[tail] = x;
                qy[tail] = y;
                tail++;
                label[start] = next;
                var count = 0;
                while (head < tail)
                {
                    var cx = qx[head];
                    var cy = qy[head];
                    head++;
                    count++;
                    for (var oy = -1; oy <= 1; oy++)
                    for (var ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oy == 0) continue;
                        var nx = cx + ox;
                        var ny = cy + oy;
                        if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                        var ni = ny * w + nx;
                        if (!mask[ni] || label[ni] != 0) continue;
                        label[ni] = next;
                        qx[tail] = nx;
                        qy[tail] = ny;
                        tail++;
                    }
                }
                sizes.Add(count);
                next++;
            }
        }
        var best = 0;
        var bestSize = 0;
        for (var i = 1; i < sizes.Count; i++)
        {
            if (sizes[i] > bestSize)
            {
                bestSize = sizes[i];
                best = i;
            }
        }
        for (var i = 0; i < mask.Length; i++)
            mask[i] = label[i] == best;
    }

    private static bool[] FillInterior(bool[] body, int w, int h)
    {
        var exterior = new bool[body.Length];
        var qx = new int[body.Length];
        var qy = new int[body.Length];
        var head = 0;
        var tail = 0;
        void Push(int x, int y)
        {
            if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
            var i = y * w + x;
            if (body[i] || exterior[i]) return;
            exterior[i] = true;
            qx[tail] = x;
            qy[tail] = y;
            tail++;
        }
        for (var x = 0; x < w; x++)
        {
            Push(x, 0);
            Push(x, h - 1);
        }
        for (var y = 0; y < h; y++)
        {
            Push(0, y);
            Push(w - 1, y);
        }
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
        var solid = new bool[body.Length];
        for (var i = 0; i < solid.Length; i++)
            solid[i] = !exterior[i];
        return solid;
    }

    private static void TightCrop(ref byte[] rgb, ref bool[] mask, ref int w, ref int h)
    {
        var minX = w;
        var minY = h;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (!mask[y * w + x]) continue;
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }
        if (maxX < minX) return;
        var nw = maxX - minX + 1;
        var nh = maxY - minY + 1;
        var nrgb = new byte[nw * nh * 3];
        var nmask = new bool[nw * nh];
        for (var y = 0; y < nh; y++)
        for (var x = 0; x < nw; x++)
        {
            var si = (y + minY) * w + (x + minX);
            var di = y * nw + x;
            nmask[di] = mask[si];
            nrgb[di * 3] = rgb[si * 3];
            nrgb[di * 3 + 1] = rgb[si * 3 + 1];
            nrgb[di * 3 + 2] = rgb[si * 3 + 2];
        }
        rgb = nrgb;
        mask = nmask;
        w = nw;
        h = nh;
    }

    private static void InpaintWatermark(byte[] rgb, bool[] mask, int w, int h)
    {
        // the-blueprints.com marks are a faint grey diagonal. Paint, dark grilles, and glass
        // each need their own test so headlights, kidney grilles, and window shapes stay intact.
        var trim = ProtectTrim(rgb, mask, w, h);
        for (var pass = 0; pass < 3; pass++)
            InpaintPaintWatermark(rgb, mask, trim, w, h);
        for (var pass = 0; pass < 3; pass++)
            InpaintDarkWatermark(rgb, mask, trim, w, h);
        for (var pass = 0; pass < 3; pass++)
            InpaintGlassWatermark(rgb, mask, w, h);
    }

    private static void InpaintPaintWatermark(byte[] rgb, bool[] mask, bool[] trim, int w, int h)
    {
        var source = (byte[])rgb.Clone();
        var bri = Brightness(source);
        var sat = Saturation(source);
        var neighBri = new float[256];
        var neighSat = new float[256];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = y * w + x;
            if (!mask[i] || trim[i]) continue;
            var n = Collect(mask, bri, sat, w, h, x, y, 7, neighBri, neighSat);
            if (n < 20) continue;
            Array.Sort(neighBri, 0, n);
            Array.Sort(neighSat, 0, n);
            var medBri = neighBri[n / 2];
            var medSat = neighSat[n / 2];
            if (medSat < 0.10f) continue;
            if (sat[i] > medSat - 0.035f) continue;
            if (bri[i] < medBri + 5f) continue;
            var best = ClosestPaintNeighbor(source, mask, sat, w, h, x, y, 7, medSat);
            if (best < 0) continue;
            CopyPixel(source, rgb, best, i);
        }
    }

    private static void InpaintDarkWatermark(byte[] rgb, bool[] mask, bool[] lamps, int w, int h)
    {
        var source = (byte[])rgb.Clone();
        var bri = Brightness(source);
        var sat = Saturation(source);
        var neighBri = new float[128];
        var neighSat = new float[128];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = y * w + x;
            if (!mask[i] || lamps[i]) continue;
            var n = Collect(mask, bri, sat, w, h, x, y, 4, neighBri, neighSat);
            if (n < 10) continue;
            Array.Sort(neighBri, 0, n);
            Array.Sort(neighSat, 0, n);
            var medBri = neighBri[n / 2];
            var medSat = neighSat[n / 2];
            if (medBri > 120f) continue;
            if (medSat > 0.28f && medBri > 70f) continue;
            if (sat[i] > 0.30f) continue;
            if (bri[i] < medBri + 9f) continue;
            var best = -1;
            var bestDelta = float.PositiveInfinity;
            for (var oy = -4; oy <= 4; oy++)
            for (var ox = -4; ox <= 4; ox++)
            {
                var nx = x + ox;
                var ny = y + oy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                var ni = ny * w + nx;
                if (!mask[ni] || lamps[ni]) continue;
                if (bri[ni] > medBri + 6f) continue;
                var delta = MathF.Abs(bri[ni] - medBri);
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = ni;
                }
            }
            if (best < 0) continue;
            CopyPixel(source, rgb, best, i);
        }
    }

    private static void InpaintGlassWatermark(byte[] rgb, bool[] mask, int w, int h)
    {
        var source = (byte[])rgb.Clone();
        var bri = Brightness(source);
        var sat = Saturation(source);
        var neighBri = new float[128];
        var neighSat = new float[128];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = y * w + x;
            if (!mask[i]) continue;
            var n = Collect(mask, bri, sat, w, h, x, y, 5, neighBri, neighSat);
            if (n < 8) continue;
            Array.Sort(neighBri, 0, n);
            Array.Sort(neighSat, 0, n);
            var medBri = neighBri[n / 2];
            var medSat = neighSat[n / 2];
            if (medBri < 175f || medSat > 0.16f) continue;
            if (MathF.Abs(bri[i] - medBri) < 6f) continue;
            var best = -1;
            var bestDelta = float.PositiveInfinity;
            var medR = MedianChannel(source, mask, w, h, x, y, 5, 0);
            var medG = MedianChannel(source, mask, w, h, x, y, 5, 1);
            var medB = MedianChannel(source, mask, w, h, x, y, 5, 2);
            for (var oy = -5; oy <= 5; oy++)
            for (var ox = -5; ox <= 5; ox++)
            {
                var nx = x + ox;
                var ny = y + oy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                var ni = ny * w + nx;
                if (!mask[ni] || bri[ni] < 160f) continue;
                var delta = MathF.Abs(source[ni * 3] - medR) + MathF.Abs(source[ni * 3 + 1] - medG) + MathF.Abs(source[ni * 3 + 2] - medB);
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = ni;
                }
            }
            if (best < 0) continue;
            CopyPixel(source, rgb, best, i);
        }
    }

    private static bool[] ProtectTrim(byte[] rgb, bool[] mask, int w, int h)
    {
        var protect = ProtectLamps(rgb, mask, w, h);
        var bri = Brightness(rgb);
        var sat = Saturation(rgb);
        var bright = new bool[mask.Length];
        for (var i = 0; i < mask.Length; i++)
            bright[i] = mask[i] && sat[i] < 0.24f && bri[i] > 145f;

        // Chrome frames are large bright rims against a dark grille or intake.
        // Watermark strokes are smaller, so they stay eligible for inpainting.
        var seen = new bool[mask.Length];
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        var cells = new int[mask.Length];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var start = y * w + x;
            if (!bright[start] || seen[start]) continue;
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
            var touchesDark = false;
            while (head < tail)
            {
                var cx = qx[head];
                var cy = qy[head];
                head++;
                cells[count++] = cy * w + cx;
                if (cx < minX) minX = cx;
                if (cx > maxX) maxX = cx;
                if (cy < minY) minY = cy;
                if (cy > maxY) maxY = cy;
                for (var oy = -1; oy <= 1; oy++)
                for (var ox = -1; ox <= 1; ox++)
                {
                    var nx = cx + ox;
                    var ny = cy + oy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    var ni = ny * w + nx;
                    if (mask[ni] && bri[ni] < 88f) touchesDark = true;
                    if (ox == 0 && oy == 0) continue;
                    if (!bright[ni] || seen[ni]) continue;
                    seen[ni] = true;
                    qx[tail] = nx;
                    qy[tail] = ny;
                    tail++;
                }
            }
            var bw = maxX - minX + 1;
            var bh = maxY - minY + 1;
            if (!touchesDark || count < 60 || Math.Max(bw, bh) < 18) continue;
            for (var c = 0; c < count; c++)
                protect[cells[c]] = true;
        }
        return protect;
    }

    private static bool[] ProtectLamps(byte[] rgb, bool[] mask, int w, int h)
    {
        var bri = Brightness(rgb);
        var sat = Saturation(rgb);
        var bright = new bool[mask.Length];
        for (var i = 0; i < mask.Length; i++)
            bright[i] = mask[i] && bri[i] > 155f && sat[i] < 0.28f;

        var protect = new bool[mask.Length];
        var seen = new bool[mask.Length];
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        var cells = new int[mask.Length];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var start = y * w + x;
            if (!bright[start] || seen[start]) continue;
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
                cells[count++] = cy * w + cx;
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
                    if (!bright[ni] || seen[ni]) continue;
                    seen[ni] = true;
                    qx[tail] = nx;
                    qy[tail] = ny;
                    tail++;
                }
            }
            var bw = maxX - minX + 1;
            var bh = maxY - minY + 1;
            var fill = count / (float)Math.Max(1, bw * bh);
            if (count < 28 || fill < 0.32f || Math.Min(bw, bh) < 5) continue;
            for (var c = 0; c < count; c++)
                protect[cells[c]] = true;
        }
        return protect;
    }

    private static int Collect(bool[] mask, float[] bri, float[] sat, int w, int h, int x, int y, int radius, float[] neighBri, float[] neighSat)
    {
        var n = 0;
        for (var oy = -radius; oy <= radius; oy++)
        for (var ox = -radius; ox <= radius; ox++)
        {
            var nx = x + ox;
            var ny = y + oy;
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
            var ni = ny * w + nx;
            if (!mask[ni]) continue;
            if (n >= neighBri.Length) return n;
            neighBri[n] = bri[ni];
            neighSat[n] = sat[ni];
            n++;
        }
        return n;
    }

    private static int ClosestPaintNeighbor(byte[] source, bool[] mask, float[] sat, int w, int h, int x, int y, int radius, float medSat)
    {
        var medR = MedianChannel(source, mask, w, h, x, y, radius, 0);
        var medG = MedianChannel(source, mask, w, h, x, y, radius, 1);
        var medB = MedianChannel(source, mask, w, h, x, y, radius, 2);
        var best = -1;
        var bestDelta = float.PositiveInfinity;
        for (var oy = -radius; oy <= radius; oy++)
        for (var ox = -radius; ox <= radius; ox++)
        {
            var nx = x + ox;
            var ny = y + oy;
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
            var ni = ny * w + nx;
            if (!mask[ni] || sat[ni] < medSat - 0.03f) continue;
            var delta = MathF.Abs(source[ni * 3] - medR) + MathF.Abs(source[ni * 3 + 1] - medG) + MathF.Abs(source[ni * 3 + 2] - medB);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = ni;
            }
        }
        return best;
    }

    private static float MedianChannel(byte[] source, bool[] mask, int w, int h, int x, int y, int radius, int channel)
    {
        var vals = new float[256];
        var n = 0;
        for (var oy = -radius; oy <= radius; oy++)
        for (var ox = -radius; ox <= radius; ox++)
        {
            var nx = x + ox;
            var ny = y + oy;
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
            var ni = ny * w + nx;
            if (!mask[ni]) continue;
            if (n >= vals.Length) break;
            vals[n++] = source[ni * 3 + channel];
        }
        if (n == 0) return 0f;
        Array.Sort(vals, 0, n);
        return vals[n / 2];
    }

    private static float[] Brightness(byte[] rgb)
    {
        var bri = new float[rgb.Length / 3];
        for (var i = 0; i < bri.Length; i++)
            bri[i] = (rgb[i * 3] + rgb[i * 3 + 1] + rgb[i * 3 + 2]) / 3f;
        return bri;
    }

    private static float[] Saturation(byte[] rgb)
    {
        var sat = new float[rgb.Length / 3];
        for (var i = 0; i < sat.Length; i++)
        {
            var r = rgb[i * 3];
            var g = rgb[i * 3 + 1];
            var b = rgb[i * 3 + 2];
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            sat[i] = max == 0 ? 0f : (max - min) / (float)max;
        }
        return sat;
    }

    private static void CopyPixel(byte[] source, byte[] dest, int from, int to)
    {
        dest[to * 3] = source[from * 3];
        dest[to * 3 + 1] = source[from * 3 + 1];
        dest[to * 3 + 2] = source[from * 3 + 2];
    }

    private static void Upsample(ref BlueprintAlignedView view, int factor)
    {
        if (factor <= 1) return;
        var w = view.Width;
        var h = view.Height;
        var nw = w * factor;
        var nh = h * factor;
        var rgb = new byte[nw * nh * 3];
        var mask = new bool[nw * nh];
        for (var y = 0; y < nh; y++)
        for (var x = 0; x < nw; x++)
        {
            var sx = (x + 0.5f) / factor - 0.5f;
            var sy = (y + 0.5f) / factor - 0.5f;
            var x0 = Math.Clamp((int)MathF.Floor(sx), 0, w - 1);
            var y0 = Math.Clamp((int)MathF.Floor(sy), 0, h - 1);
            var x1 = Math.Min(w - 1, x0 + 1);
            var y1 = Math.Min(h - 1, y0 + 1);
            var tx = Math.Clamp(sx - x0, 0f, 1f);
            var ty = Math.Clamp(sy - y0, 0f, 1f);
            var di = y * nw + x;
            for (var c = 0; c < 3; c++)
            {
                var a = view.Rgb[(y0 * w + x0) * 3 + c] * (1 - tx) + view.Rgb[(y0 * w + x1) * 3 + c] * tx;
                var b = view.Rgb[(y1 * w + x0) * 3 + c] * (1 - tx) + view.Rgb[(y1 * w + x1) * 3 + c] * tx;
                rgb[di * 3 + c] = (byte)Math.Clamp(a * (1 - ty) + b * ty, 0f, 255f);
            }
            var mx = Math.Clamp((int)MathF.Round(sx), 0, w - 1);
            var my = Math.Clamp((int)MathF.Round(sy), 0, h - 1);
            mask[di] = view.Mask[my * w + mx];
        }
        view.Width = nw;
        view.Height = nh;
        view.Rgb = rgb;
        view.Mask = mask;
    }

    private static bool NoseIsLeft(BlueprintAlignedView side)
    {
        float Height(int x0, int x1)
        {
            var sum = 0f;
            var n = 0;
            for (var x = x0; x <= x1; x++)
            {
                var top = -1;
                var bot = -1;
                for (var y = 0; y < side.Height; y++)
                {
                    if (!side.Mask[y * side.Width + x]) continue;
                    if (top < 0) top = y;
                    bot = y;
                }
                if (top < 0) continue;
                sum += bot - top;
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }
        var span = Math.Max(2, side.Width / 8);
        return Height(0, span) <= Height(side.Width - 1 - span, side.Width - 1) + 1.5f;
    }

    private static bool TopNoseIsLeft(BlueprintAlignedView top)
    {
        float Span(int x0, int x1)
        {
            var sum = 0f;
            var n = 0;
            for (var x = x0; x <= x1; x++)
            {
                var a = -1;
                var b = -1;
                for (var y = 0; y < top.Height; y++)
                {
                    if (!top.Mask[y * top.Width + x]) continue;
                    if (a < 0) a = y;
                    b = y;
                }
                if (a < 0) continue;
                sum += b - a;
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }
        var span = Math.Max(2, top.Width / 8);
        return Span(0, span) <= Span(top.Width - 1 - span, top.Width - 1) + 1.5f;
    }

    private static BlueprintAlignedView FlipX(BlueprintAlignedView view)
    {
        var w = view.Width;
        var h = view.Height;
        var rgb = new byte[view.Rgb.Length];
        var mask = new bool[view.Mask.Length];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var si = y * w + x;
            var di = y * w + (w - 1 - x);
            mask[di] = view.Mask[si];
            rgb[di * 3] = view.Rgb[si * 3];
            rgb[di * 3 + 1] = view.Rgb[si * 3 + 1];
            rgb[di * 3 + 2] = view.Rgb[si * 3 + 2];
        }
        view.Rgb = rgb;
        view.Mask = mask;
        return view;
    }

    private readonly struct Wheels
    {
        public float FrontU { get; init; }
        public float RearU { get; init; }
        public float RadiusPx { get; init; }
        public float CenterV { get; init; }
    }

    private static Wheels DetectWheels(BlueprintAlignedView side)
    {
        var w = side.Width;
        var h = side.Height;
        var bottom = new int[w];
        for (var x = 0; x < w; x++)
        {
            bottom[x] = -1;
            for (var y = h - 1; y >= 0; y--)
            {
                if (!side.Mask[y * w + x]) continue;
                bottom[x] = y;
                break;
            }
        }
        var ground = 0;
        for (var x = 0; x < w; x++)
            if (bottom[x] > ground) ground = bottom[x];

        // Tire contact patches are the lowest runs of the side silhouette.
        var contact = new bool[w];
        for (var x = 0; x < w; x++)
            contact[x] = bottom[x] >= ground - Math.Max(2, h / 28);

        var runs = new List<(int X0, int X1)>();
        var run0 = -1;
        for (var x = 0; x <= w; x++)
        {
            var on = x < w && contact[x];
            if (on && run0 < 0) run0 = x;
            if (!on && run0 >= 0)
            {
                if (x - run0 >= Math.Max(3, w / 40))
                    runs.Add((run0, x - 1));
                run0 = -1;
            }
        }

        int frontX;
        int rearX;
        if (runs.Count >= 2)
        {
            var ordered = runs.OrderByDescending(r => r.X1 - r.X0).Take(2).OrderBy(r => r.X0).ToList();
            frontX = (ordered[0].X0 + ordered[0].X1) / 2;
            rearX = (ordered[1].X0 + ordered[1].X1) / 2;
        }
        else
        {
            frontX = (int)(w * 0.20f);
            rearX = (int)(w * 0.76f);
        }

        var frontFit = FitWheel(side, frontX, ground, 0f);
        var rearFit = FitWheel(side, rearX, ground, 0f);
        // Both tires on one sheet are the same size. Refit a wheel that locked onto a spoke.
        if (frontFit.Radius < rearFit.Radius * 0.88f)
            frontFit = FitWheel(side, frontX, ground, rearFit.Radius);
        else if (rearFit.Radius < frontFit.Radius * 0.88f)
            rearFit = FitWheel(side, rearX, ground, frontFit.Radius);
        var radius = 0.5f * (frontFit.Radius + rearFit.Radius);
        radius = Math.Clamp(radius, h * 0.16f, h * 0.34f);
        var centerY = ground - radius;
        return new Wheels
        {
            FrontU = frontFit.CenterX / (float)Math.Max(1, w - 1),
            RearU = rearFit.CenterX / (float)Math.Max(1, w - 1),
            RadiusPx = radius,
            CenterV = centerY / (float)Math.Max(1, h - 1)
        };
    }

    private static (float CenterX, float Radius) FitWheel(BlueprintAlignedView side, int guessX, int ground, float expectR)
    {
        var w = side.Width;
        var h = side.Height;
        var bestScore = float.NegativeInfinity;
        var bestX = (float)guessX;
        var bestR = h * 0.22f;
        var r0 = expectR > 1f ? expectR * 0.90f : h * 0.18f;
        var r1 = expectR > 1f ? expectR * 1.10f : h * 0.32f;
        for (var cx = guessX - 1; cx <= guessX + 1; cx++)
        {
            if ((uint)cx >= (uint)w) continue;
            for (var r = r0; r <= r1; r += 0.5f)
            {
                var cy = ground - r;
                var score = 0f;
                var n = 0;
                for (var k = 0; k < 40; k++)
                {
                    var a = k * (MathF.PI * 2f / 40f);
                    var x = (int)MathF.Round(cx + MathF.Cos(a) * r);
                    var y = (int)MathF.Round(cy + MathF.Sin(a) * r);
                    if ((uint)x <= 0 || x >= w - 1 || (uint)y <= 0 || y >= h - 1) continue;
                    score += Gradient(side, x, y);
                    n++;
                }
                if (n < 16) continue;
                score /= n;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestX = cx;
                    bestR = r;
                }
            }
        }
        return (bestX, bestR);
    }

    private static float Gradient(BlueprintAlignedView side, int x, int y)
    {
        float Bright(int px, int py)
        {
            var i = (py * side.Width + px) * 3;
            return (side.Rgb[i] + side.Rgb[i + 1] + side.Rgb[i + 2]) / 3f;
        }
        var gx = Bright(x + 1, y) - Bright(x - 1, y);
        var gy = Bright(x, y + 1) - Bright(x, y - 1);
        return MathF.Sqrt(gx * gx + gy * gy);
    }

    private static float BodyWidthPx(BlueprintAlignedView view, bool vertical = false)
    {
        // Mirrors stick out past the doors. Measure the body span through the middle band.
        var spans = new List<int>();
        if (!vertical)
        {
            var y0 = (int)(view.Height * 0.42f);
            var y1 = (int)(view.Height * 0.72f);
            for (var y = y0; y <= y1; y++)
            {
                var a = -1;
                var b = -1;
                for (var x = 0; x < view.Width; x++)
                {
                    if (!view.Mask[y * view.Width + x]) continue;
                    if (a < 0) a = x;
                    b = x;
                }
                if (a >= 0) spans.Add(b - a + 1);
            }
        }
        else
        {
            var x0 = (int)(view.Width * 0.35f);
            var x1 = (int)(view.Width * 0.65f);
            for (var x = x0; x <= x1; x++)
            {
                var a = -1;
                var b = -1;
                for (var y = 0; y < view.Height; y++)
                {
                    if (!view.Mask[y * view.Width + x]) continue;
                    if (a < 0) a = y;
                    b = y;
                }
                if (a >= 0) spans.Add(b - a + 1);
            }
        }
        if (spans.Count == 0) return vertical ? view.Height : view.Width;
        spans.Sort();
        return spans[spans.Count / 2];
    }

    private static string SamplePaint(BlueprintAlignedView side, BlueprintAlignedView top)
    {
        // Dominant body paint: skip glass, wheels, dark trim, and leftover watermark grey.
        var buckets = new Dictionary<int, (long R, long G, long B, int N)>();
        void Consider(BlueprintAlignedView view, int x0, int x1, int y0, int y1)
        {
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                if ((uint)x >= (uint)view.Width || (uint)y >= (uint)view.Height) continue;
                var i = y * view.Width + x;
                if (!view.Mask[i]) continue;
                var pr = view.Rgb[i * 3];
                var pg = view.Rgb[i * 3 + 1];
                var pb = view.Rgb[i * 3 + 2];
                var max = Math.Max(pr, Math.Max(pg, pb));
                var min = Math.Min(pr, Math.Min(pg, pb));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                var bri = (pr + pg + pb) / 3f;
                if (bri < 36f || bri > 205f) continue;
                if (sat < 0.08f) continue;
                if (bri > 168f && sat < 0.22f) continue;
                var key = ((pr >> 4) << 8) | ((pg >> 4) << 4) | (pb >> 4);
                buckets.TryGetValue(key, out var bucket);
                buckets[key] = (bucket.R + pr, bucket.G + pg, bucket.B + pb, bucket.N + 1);
            }
        }

        Consider(side, side.Width / 5, side.Width * 4 / 5, side.Height * 38 / 100, side.Height * 72 / 100);
        Consider(top, top.Width / 5, top.Width * 4 / 5, top.Height * 28 / 100, top.Height * 72 / 100);
        if (buckets.Count == 0) return "#4A6A88";
        var best = buckets.Values.OrderByDescending(b => b.N).First();
        if (best.N < 8) return "#4A6A88";
        return $"#{(int)(best.R / best.N):X2}{(int)(best.G / best.N):X2}{(int)(best.B / best.N):X2}";
    }

    private static bool DetectCarbonRoof(BlueprintAlignedView top, BlueprintAlignedView side)
    {
        var paint = SamplePaint(side, top);
        var pr = Convert.ToInt32(paint.Substring(1, 2), 16);
        var pg = Convert.ToInt32(paint.Substring(3, 2), 16);
        var pb = Convert.ToInt32(paint.Substring(5, 2), 16);
        var paintBri = (pr + pg + pb) / 3f;
        var samples = new List<float>();
        var x0 = top.Width * 38 / 100;
        var x1 = top.Width * 64 / 100;
        var y0 = top.Height * 34 / 100;
        var y1 = top.Height * 66 / 100;
        for (var y = y0; y < y1; y++)
        for (var x = x0; x < x1; x++)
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
            if (bri > 150f && sat < 0.22f) continue;
            samples.Add(bri);
        }
        if (samples.Count < 24) return false;
        samples.Sort();
        var median = samples[samples.Count / 2];
        if (median < paintBri * 0.68f && median < 92f) return true;

        // Carbon roofs are often the same brightness as the body but grey, not body-colored.
        var satSamples = new List<float>();
        var paintSat = 0f;
        var paintMax = Math.Max(pr, Math.Max(pg, pb));
        var paintMin = Math.Min(pr, Math.Min(pg, pb));
        paintSat = paintMax == 0 ? 0f : (paintMax - paintMin) / (float)paintMax;
        for (var y = y0; y < y1; y++)
        for (var x = x0; x < x1; x++)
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
            if (bri > 150f && sat < 0.22f) continue;
            satSamples.Add(sat);
        }
        if (satSamples.Count < 24 || paintSat < 0.12f) return false;
        satSamples.Sort();
        var medianSat = satSamples[satSamples.Count / 2];
        return medianSat < 0.10f && median < paintBri + 12f;
    }

    /// <summary>Exact 2D Euclidean signed distance. Negative inside the silhouette.</summary>
    public static float[] SignedDistance(bool[] mask, int w, int h)
    {
        var outside = DistanceTransform(mask, w, h, inside: false);
        var inside = DistanceTransform(mask, w, h, inside: true);
        var sdf = new float[mask.Length];
        for (var i = 0; i < sdf.Length; i++)
            sdf[i] = mask[i] ? -inside[i] : outside[i];
        return sdf;
    }

    private static float[] DistanceTransform(bool[] mask, int w, int h, bool inside)
    {
        const float inf = 1e8f;
        var f = new float[mask.Length];
        for (var i = 0; i < f.Length; i++)
        {
            var feature = inside ? mask[i] : !mask[i];
            // Distance to the opposite set: seed zeros on the boundary feature we measure toward.
            f[i] = feature ? inf : 0f;
        }
        // Felzenszwalb squared Euclidean distance transform.
        var d = new float[Math.Max(w, h)];
        var v = new int[Math.Max(w, h)];
        var z = new float[Math.Max(w, h) + 1];
        for (var x = 0; x < w; x++)
        {
            for (var y = 0; y < h; y++) d[y] = f[y * w + x];
            Distance1D(d, h, v, z);
            for (var y = 0; y < h; y++) f[y * w + x] = d[y];
        }
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++) d[x] = f[y * w + x];
            Distance1D(d, w, v, z);
            for (var x = 0; x < w; x++) f[y * w + x] = MathF.Sqrt(d[x]);
        }
        return f;
    }

    private static void Distance1D(float[] f, int n, int[] v, float[] z)
    {
        var k = 0;
        v[0] = 0;
        z[0] = float.NegativeInfinity;
        z[1] = float.PositiveInfinity;
        for (var q = 1; q < n; q++)
        {
            var s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2f * q - 2f * v[k]);
            while (s <= z[k])
            {
                k--;
                s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2f * q - 2f * v[k]);
            }
            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = float.PositiveInfinity;
        }
        k = 0;
        var src = (float[])f.Clone();
        for (var q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            var dx = q - v[k];
            f[q] = dx * dx + src[v[k]];
        }
    }
}
