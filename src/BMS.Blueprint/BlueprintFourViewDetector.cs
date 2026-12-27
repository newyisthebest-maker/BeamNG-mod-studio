// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BMS.Blueprint;

/// <summary>
/// Detects watermarked the-blueprints.com 4-view sheets. Thin dimension lines, grey diagonal
/// watermarks, and header text are stripped before the quadrant check.
/// </summary>
public static class BlueprintFourViewDetector
{
    public static bool DetectIsFourViewBlueprint(string path)
    {
        try
        {
            using var image = LoadSheet(path);
            return Detect(image);
        }
        catch
        {
            return false;
        }
    }

    public static Image<Rgba32> LoadSheet(string path)
    {
        if (!File.Exists(path))
            throw new InvalidOperationException("Blueprint image not found.");
        var image = Image.Load<Rgba32>(path);
        if (image.Width < 80 || image.Height < 80)
        {
            image.Dispose();
            throw new InvalidOperationException("This image is too small to be a 4-view car blueprint.");
        }
        if (image.Width > 1400)
        {
            var nh = Math.Max(1, image.Height * 1400 / image.Width);
            image.Mutate(ctx => ctx.Resize(1400, nh));
        }
        return image;
    }

    public static bool Detect(Image<Rgba32> image)
    {
        if (!HasLightBackground(image)) return false;
        var mask = BuildCarMask(image);
        var quads = MeasureQuadrants(mask, image.Width, image.Height);
        var occupied = quads.Count(q => q.AreaFrac >= 0.035f && q.W >= 18 && q.H >= 12);
        if (occupied < 3) return false;

        var leftWide = quads.Where(q => q.Left && q.AreaFrac >= 0.03f && q.Aspect >= 1.25f).ToList();
        var rightNarrow = quads.Where(q => !q.Left && q.AreaFrac >= 0.025f && q.Aspect <= 1.85f).ToList();
        if (leftWide.Count >= 1 && rightNarrow.Count >= 1 && occupied >= 3)
            return true;

        var clusters = CountClusters(mask, image.Width, image.Height);
        return clusters >= 4 && occupied >= 3;
    }

    public static bool[] BuildCarMask(Image<Rgba32> image)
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
                if (brightness > 225f && sat < 0.12f) continue;
                raw[y * w + x] = sat > 0.14f || brightness < 145f;
            }
        }

        var opened = Open(raw, w, h, 2);
        // Put dark tire pixels back when they sit on a kept car body.
        var near = Dilate(opened, w, h, 3);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                if (opened[i] || !near[i]) continue;
                var p = image[x, y];
                var brightness = (p.R + p.G + p.B) / 3f;
                if (brightness < 90f) opened[i] = true;
            }
        }
        return opened;
    }

    public static bool HasLightBackground(Image<Rgba32> image)
    {
        var w = image.Width;
        var h = image.Height;
        long light = 0;
        double luma = 0;
        var n = w * h;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var p = image[x, y];
                var v = (p.R + p.G + p.B) / 3.0;
                luma += v;
                if (v >= 200) light++;
            }
        }
        return light >= n * 0.42 && luma / n >= 155;
    }

    public sealed class Quadrant
    {
        public bool Left;
        public bool Top;
        public int X0, Y0, X1, Y1;
        public int W => Math.Max(0, X1 - X0 + 1);
        public int H => Math.Max(0, Y1 - Y0 + 1);
        public float Aspect => W / (float)Math.Max(1, H);
        public float AreaFrac;
        public int Pixels;
    }

    public static Quadrant[] MeasureQuadrants(bool[] mask, int w, int h)
    {
        var mx = Math.Max(2, (int)(w * 0.06f));
        var my = Math.Max(2, (int)(h * 0.06f));
        var midX = w / 2;
        var midY = h / 2;
        return
        [
            Measure(mask, w, h, mx, my, midX - 1, midY - 1, true, true),
            Measure(mask, w, h, midX, my, w - 1 - mx, midY - 1, false, true),
            Measure(mask, w, h, mx, midY, midX - 1, h - 1 - my, true, false),
            Measure(mask, w, h, midX, midY, w - 1 - mx, h - 1 - my, false, false)
        ];
    }

    private static Quadrant Measure(bool[] mask, int w, int h, int x0, int y0, int x1, int y1, bool left, bool top)
    {
        x0 = Math.Clamp(x0, 0, w - 1);
        x1 = Math.Clamp(x1, 0, w - 1);
        y0 = Math.Clamp(y0, 0, h - 1);
        y1 = Math.Clamp(y1, 0, h - 1);
        var q = new Quadrant { Left = left, Top = top, X0 = x1, Y0 = y1, X1 = x0, Y1 = y0 };
        var pixels = 0;
        var minX = x1;
        var minY = y1;
        var maxX = x0;
        var maxY = y0;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                if (!mask[y * w + x]) continue;
                pixels++;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }
        }
        var area = Math.Max(1, (x1 - x0 + 1) * (y1 - y0 + 1));
        q.Pixels = pixels;
        q.AreaFrac = pixels / (float)area;
        if (pixels > 0)
        {
            q.X0 = minX;
            q.Y0 = minY;
            q.X1 = maxX;
            q.Y1 = maxY;
        }
        return q;
    }

    private static int CountClusters(bool[] mask, int w, int h)
    {
        var seen = new bool[mask.Length];
        var qx = new int[mask.Length];
        var qy = new int[mask.Length];
        var clusters = 0;
        var minArea = Math.Max(60, w * h / 500);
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
                var area = 0;
                while (head < tail)
                {
                    var cx = qx[head];
                    var cy = qy[head];
                    head++;
                    area++;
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
                if (area >= minArea) clusters++;
            }
        }
        return clusters;
    }

    private static bool[] Open(bool[] src, int w, int h, int radius) =>
        Dilate(Erode(src, w, h, radius), w, h, radius);

    private static bool[] Erode(bool[] src, int w, int h, int radius)
    {
        var dst = new bool[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var keep = true;
                for (var oy = -radius; oy <= radius && keep; oy++)
                for (var ox = -radius; ox <= radius; ox++)
                {
                    var nx = x + ox;
                    var ny = y + oy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h || !src[ny * w + nx])
                    {
                        keep = false;
                        break;
                    }
                }
                dst[y * w + x] = keep;
            }
        }
        return dst;
    }

    private static bool[] Dilate(bool[] src, int w, int h, int radius)
    {
        var dst = new bool[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var on = false;
                for (var oy = -radius; oy <= radius && !on; oy++)
                for (var ox = -radius; ox <= radius; ox++)
                {
                    var nx = x + ox;
                    var ny = y + oy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    if (src[ny * w + nx]) { on = true; break; }
                }
                dst[y * w + x] = on;
            }
        }
        return dst;
    }
}
