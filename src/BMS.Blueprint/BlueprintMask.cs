// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BMS.Blueprint;

/// <summary>Car-only mask that drops watermarks, dimension lines, and title ink.</summary>
public sealed class BlueprintMask
{
    public int Width { get; init; }
    public int Height { get; init; }
    public int MinX { get; init; }
    public int MinY { get; init; }
    public int MaxX { get; init; }
    public int MaxY { get; init; }
    public string PaintHex { get; init; } = "";
    public bool[] Bits { get; init; } = Array.Empty<bool>();

    public int SpanX => Math.Max(1, MaxX - MinX);
    public int SpanY => Math.Max(1, MaxY - MinY);

    public bool this[int x, int y] =>
        (uint)x < (uint)Width && (uint)y < (uint)Height && Bits[y * Width + x];

    public static BlueprintMask Build(Image<Rgba32> image)
    {
        var w = image.Width;
        var h = image.Height;
        var chroma = new bool[w * h];
        var dark = new bool[w * h];
        var chromaCount = 0;

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var p = image[x, y];
                if (p.A < 24) continue;
                RgbToHsv(p.R, p.G, p.B, out _, out var sat, out var val);
                var i = y * w + x;
                if (sat > 0.15f && val > 0.12f && val < 0.98f)
                {
                    chroma[i] = true;
                    chromaCount++;
                }
                var lum = (0.2126f * p.R + 0.7152f * p.G + 0.0722f * p.B) / 255f;
                if (lum < 0.42f && sat < 0.35f)
                    dark[i] = true;
            }
        }

        var seed = chromaCount > 40 ? Dilate(chroma, w, h, 8) : null;
        var raw = new bool[w * h];
        for (var i = 0; i < raw.Length; i++)
        {
            if (chroma[i]) raw[i] = true;
            else if (dark[i] && (seed == null || seed[i])) raw[i] = true;
            else if (seed == null && dark[i]) raw[i] = true;
        }

        if (chromaCount <= 40)
        {
            // Grayscale sheets: keep darker ink, then strip thin lines with an opening.
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var p = image[x, y];
                if (p.A < 24) continue;
                var lum = (0.2126f * p.R + 0.7152f * p.G + 0.0722f * p.B) / 255f;
                if (lum < 0.88f) raw[y * w + x] = true;
            }
        }

        var opened = Open(raw, w, h, 2);
        var keep = LargestComponent(opened, w, h);
        // Opening can disconnect tires from the body. Put dark wheel pixels back if they sit on the car.
        var near = Dilate(keep, w, h, 8);
        for (var i = 0; i < keep.Length; i++)
        {
            if (dark[i] && near[i] && raw[i])
                keep[i] = true;
        }
        var minX = w;
        var minY = h;
        var maxX = 0;
        var maxY = 0;
        var found = false;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (!keep[y * w + x]) continue;
                found = true;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }
        }
        if (!found)
        {
            minX = 0; minY = 0; maxX = w - 1; maxY = h - 1;
        }

        var hex = DominantPaint(image, keep);

        return new BlueprintMask
        {
            Width = w,
            Height = h,
            MinX = minX,
            MinY = minY,
            MaxX = maxX,
            MaxY = maxY,
            PaintHex = hex,
            Bits = keep
        };
    }

    private static string DominantPaint(Image<Rgba32> image, bool[] keep)
    {
        var buckets = new Dictionary<int, (long R, long G, long B, int N)>();
        var w = image.Width;
        var h = image.Height;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (!keep[y * w + x]) continue;
                var p = image[x, y];
                RgbToHsv(p.R, p.G, p.B, out _, out var sat, out var val);
                if (sat < 0.18f || val < 0.16f || val > 0.96f) continue;
                var key = ((p.R >> 4) << 8) | ((p.G >> 4) << 4) | (p.B >> 4);
                buckets.TryGetValue(key, out var bucket);
                buckets[key] = (bucket.R + p.R, bucket.G + p.G, bucket.B + p.B, bucket.N + 1);
            }
        }
        var bestN = 0;
        (long R, long G, long B, int N) best = default;
        foreach (var bucket in buckets.Values)
        {
            if (bucket.N <= bestN) continue;
            bestN = bucket.N;
            best = bucket;
        }
        if (bestN < 20) return "";
        return $"#{(int)(best.R / best.N):X2}{(int)(best.G / best.N):X2}{(int)(best.B / best.N):X2}";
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
                    var xx = x + ox;
                    var yy = y + oy;
                    if ((uint)xx >= (uint)w || (uint)yy >= (uint)h || !src[yy * w + xx])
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
                if (!src[y * w + x]) continue;
                for (var oy = -radius; oy <= radius; oy++)
                for (var ox = -radius; ox <= radius; ox++)
                {
                    var xx = x + ox;
                    var yy = y + oy;
                    if ((uint)xx < (uint)w && (uint)yy < (uint)h)
                        dst[yy * w + xx] = true;
                }
            }
        }
        return dst;
    }

    private static bool[] LargestComponent(bool[] src, int w, int h)
    {
        var seen = new bool[src.Length];
        var best = new bool[src.Length];
        var bestCount = 0;
        var stack = new int[src.Length];
        for (var i = 0; i < src.Length; i++)
        {
            if (!src[i] || seen[i]) continue;
            var count = 0;
            var sp = 0;
            stack[sp++] = i;
            seen[i] = true;
            var component = new List<int>();
            while (sp > 0)
            {
                var at = stack[--sp];
                component.Add(at);
                count++;
                var x = at % w;
                var y = at / w;
                TryPush(src, seen, stack, ref sp, w, h, x - 1, y);
                TryPush(src, seen, stack, ref sp, w, h, x + 1, y);
                TryPush(src, seen, stack, ref sp, w, h, x, y - 1);
                TryPush(src, seen, stack, ref sp, w, h, x, y + 1);
            }
            if (count <= bestCount) continue;
            bestCount = count;
            Array.Clear(best);
            foreach (var at in component)
                best[at] = true;
        }
        return bestCount > 0 ? best : src;
    }

    private static void TryPush(bool[] src, bool[] seen, int[] stack, ref int sp, int w, int h, int x, int y)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        var i = y * w + x;
        if (!src[i] || seen[i]) return;
        seen[i] = true;
        stack[sp++] = i;
    }

    private static void RgbToHsv(byte r, byte g, byte b, out float h, out float s, out float v)
    {
        var rf = r / 255f;
        var gf = g / 255f;
        var bf = b / 255f;
        var max = MathF.Max(rf, MathF.Max(gf, bf));
        var min = MathF.Min(rf, MathF.Min(gf, bf));
        v = max;
        var d = max - min;
        s = max <= 1e-5f ? 0f : d / max;
        if (d <= 1e-5f) { h = 0f; return; }
        if (max == rf) h = (gf - bf) / d + (gf < bf ? 6f : 0f);
        else if (max == gf) h = (bf - rf) / d + 2f;
        else h = (rf - gf) / d + 4f;
        h /= 6f;
    }
}
