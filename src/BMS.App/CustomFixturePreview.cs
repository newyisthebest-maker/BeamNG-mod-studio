// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Core;
using BMS.Geometry;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BMS.App;

/// <summary>Writes a small shaded PNG preview for every saved custom blueprint fixture.</summary>
internal static class CustomFixturePreview
{
    public static void WriteThumbnails()
    {
        foreach (var def in CustomFixtureCatalogService.List())
        {
            var path = CustomFixtureCatalogService.ThumbPath(def);
            if (string.IsNullOrWhiteSpace(path)) continue;
            try
            {
                var parts = CustomFixtureCatalogService.Load(def.Id);
                if (parts.Count == 0) continue;
                Write(path, parts[0].Mesh, parts[0].BaseColor);
            }
            catch
            {
                // A missing preview must never block the blueprint rebuild.
            }
        }
    }

    private static void Write(string path, EditableMesh mesh, Vector4 color)
    {
        const int w = 160;
        const int h = 120;
        mesh.RecalculateAll();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in mesh.Vertices)
        {
            min = Vector3.Min(min, v.Position);
            max = Vector3.Max(max, v.Position);
        }
        var center = (min + max) * 0.5f;
        var radius = MathF.Max(0.02f, (max - min).Length() * 0.5f);
        var eye = Vector3.Normalize(new Vector3(0.85f, -1.15f, 0.72f));
        var forward = -eye;
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        var up = Vector3.Normalize(Vector3.Cross(right, forward));
        var light = Vector3.Normalize(new Vector3(0.35f, -0.55f, 0.85f));
        var scale = MathF.Min(w, h) / (radius * 2.4f);
        var pixels = new Rgba32[w * h];
        var depth = new float[w * h];
        Array.Fill(depth, float.MaxValue);
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = new Rgba32(0x1A, 0x1D, 0x22, 255);

        foreach (var (ia, ib, ic) in mesh.Triangulate())
        {
            var a = mesh.Vertices[ia].Position;
            var b = mesh.Vertices[ib].Position;
            var c = mesh.Vertices[ic].Position;
            Project(a, center, right, up, forward, scale, w, h, out var ax, out var ay, out var az);
            Project(b, center, right, up, forward, scale, w, h, out var bx, out var by, out var bz);
            Project(c, center, right, up, forward, scale, w, h, out var cx, out var cy, out var cz);
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-12f) continue;
            n = Vector3.Normalize(n);
            if (Vector3.Dot(n, eye) < 0f) n = -n;
            var shade = 0.42f + 0.58f * MathF.Max(0f, Vector3.Dot(n, light));
            var baseRgb = new Vector3(color.X, color.Y, color.Z);
            if (baseRgb.Length() < 0.35f)
                baseRgb = Vector3.Lerp(baseRgb, new Vector3(0.72f, 0.76f, 0.80f), 0.55f);
            var rgb = baseRgb * shade;
            Fill(pixels, depth, w, h, ax, ay, az, bx, by, bz, cx, cy, cz, rgb);
        }

        using var image = Image.LoadPixelData<Rgba32>(pixels, w, h);
        image.SaveAsPng(path);
    }

    private static void Project(Vector3 p, Vector3 center, Vector3 right, Vector3 up, Vector3 forward, float scale, int w, int h, out float x, out float y, out float z)
    {
        var d = p - center;
        x = w * 0.5f + Vector3.Dot(d, right) * scale;
        y = h * 0.5f - Vector3.Dot(d, up) * scale;
        z = Vector3.Dot(d, forward);
    }

    private static void Fill(Rgba32[] pixels, float[] depth, int w, int h, float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, Vector3 rgb)
    {
        var minX = Math.Clamp((int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx))), 0, w - 1);
        var maxX = Math.Clamp((int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))), 0, w - 1);
        var minY = Math.Clamp((int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy))), 0, h - 1);
        var maxY = Math.Clamp((int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))), 0, h - 1);
        var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (MathF.Abs(area) < 1e-4f) return;
        var r = (byte)Math.Clamp((int)(rgb.X * 255f), 0, 255);
        var g = (byte)Math.Clamp((int)(rgb.Y * 255f), 0, 255);
        var b = (byte)Math.Clamp((int)(rgb.Z * 255f), 0, 255);
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var px = x + 0.5f;
                var py = y + 0.5f;
                var w0 = (bx - ax) * (py - ay) - (by - ay) * (px - ax);
                var w1 = (cx - bx) * (py - by) - (cy - by) * (px - bx);
                var w2 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx);
                if (area < 0f)
                {
                    if (w0 > 0f || w1 > 0f || w2 > 0f) continue;
                }
                else if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
                var u = w1 / area;
                var v = w2 / area;
                var ww = 1f - u - v;
                var z = az * ww + bz * u + cz * v;
                var i = y * w + x;
                if (z >= depth[i]) continue;
                depth[i] = z;
                pixels[i] = new Rgba32(r, g, b, 255);
            }
        }
    }
}
