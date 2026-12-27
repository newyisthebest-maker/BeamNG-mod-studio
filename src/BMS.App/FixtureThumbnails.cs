// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using BMS.Core;
using BMS.Geometry;

namespace BMS.App;

/// <summary>Renders shaded isometric fixture previews off the UI thread and caches them by fixture id.</summary>
internal static class FixtureThumbnails
{
    public const int Width = 96;
    public const int Height = 72;
    private static readonly ConcurrentDictionary<string, byte[]> Pixels = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, WriteableBitmap> Bitmaps = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, List<Action<WriteableBitmap>>> Waiters = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, WriteableBitmap> Placeholders = new(StringComparer.OrdinalIgnoreCase);

    public static WriteableBitmap? Cached(string id) =>
        Bitmaps.TryGetValue(id, out var bitmap) ? bitmap : null;

    public static WriteableBitmap PlaceholderBitmap(FixtureDef fixture) =>
        Placeholders.GetOrAdd(fixture.Id, _ => ToBitmap(Placeholder(fixture)));

    public static void Request(FixtureDef fixture, Action<WriteableBitmap> ready)
    {
        if (Bitmaps.TryGetValue(fixture.Id, out var cached))
        {
            Dispatcher.UIThread.Post(() => ready(cached));
            return;
        }

        var waiters = Waiters.GetOrAdd(fixture.Id, _ => new List<Action<WriteableBitmap>>());
        lock (waiters) waiters.Add(ready);
        if (!Pending.TryAdd(fixture.Id, 0))
            return;

        _ = Task.Run(() =>
        {
            byte[] pixels;
            try
            {
                pixels = Pixels.GetOrAdd(fixture.Id, _ => RenderPixels(fixture));
            }
            catch
            {
                pixels = Placeholder(fixture);
                Pixels[fixture.Id] = pixels;
            }

            Dispatcher.UIThread.Post(() =>
            {
                WriteableBitmap bitmap;
                try
                {
                    bitmap = Bitmaps.GetOrAdd(fixture.Id, _ => ToBitmap(pixels));
                }
                catch
                {
                    bitmap = PlaceholderBitmap(fixture);
                    Bitmaps[fixture.Id] = bitmap;
                }

                if (Waiters.TryRemove(fixture.Id, out var done))
                {
                    List<Action<WriteableBitmap>> callbacks;
                    lock (done) callbacks = done.ToList();
                    foreach (var callback in callbacks)
                        callback(bitmap);
                }
                Pending.TryRemove(fixture.Id, out _);
            });
        });
    }

    private static byte[] RenderPixels(FixtureDef fixture)
    {
        var parts = LoadParts(fixture);
        if (parts.Count == 0) return Placeholder(fixture);

        var tris = new List<Tri>(256);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var anyVertex = false;
        foreach (var part in parts)
        {
            foreach (var vertex in part.Mesh.Vertices)
            {
                min = Vector3.Min(min, vertex.Position);
                max = Vector3.Max(max, vertex.Position);
                anyVertex = true;
            }
            var color = ColorFor(part);
            var step = Math.Max(1, part.Mesh.TriangleCount / 3500);
            var index = 0;
            foreach (var (ia, ib, ic) in part.Mesh.Triangulate())
            {
                if (index++ % step != 0) continue;
                tris.Add(new Tri(
                    part.Mesh.Vertices[ia].Position,
                    part.Mesh.Vertices[ib].Position,
                    part.Mesh.Vertices[ic].Position,
                    color,
                    part.Surface));
            }
        }
        if (!anyVertex || tris.Count == 0) return Placeholder(fixture);

        var center = (min + max) * 0.5f;
        var radius = MathF.Max(0.01f, (max - min).Length() * 0.5f);
        var eyeDir = Vector3.Normalize(new Vector3(0.85f, -1.15f, 0.72f));
        var forward = -eyeDir;
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        if (right.LengthSquared() < 1e-6f) right = Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(right, forward));
        var light = Vector3.Normalize(new Vector3(0.35f, -0.55f, 0.85f));
        var fill = Vector3.Normalize(new Vector3(-0.45f, 0.35f, 0.4f));

        var pixels = new byte[Width * Height * 4];
        var depth = new float[Width * Height];
        Array.Fill(depth, float.MaxValue);
        for (var i = 0; i < Width * Height; i++)
        {
            var o = i * 4;
            pixels[o] = 0x22;
            pixels[o + 1] = 0x1D;
            pixels[o + 2] = 0x1A;
            pixels[o + 3] = 0xFF;
        }

        var scale = MathF.Min(Width, Height) / (radius * 2.4f);
        var painted = 0;
        foreach (var tri in tris)
        {
            Project(tri.A, center, right, up, forward, scale, out var ax, out var ay, out var az);
            Project(tri.B, center, right, up, forward, scale, out var bx, out var by, out var bz);
            Project(tri.C, center, right, up, forward, scale, out var cx, out var cy, out var cz);
            var normal = Vector3.Cross(tri.B - tri.A, tri.C - tri.A);
            if (normal.LengthSquared() < 1e-12f) continue;
            normal = Vector3.Normalize(normal);
            if (Vector3.Dot(normal, eyeDir) < 0f) normal = -normal;
            var shade = 0.22f + 0.62f * MathF.Max(0f, Vector3.Dot(normal, light)) + 0.22f * MathF.Max(0f, Vector3.Dot(normal, fill));
            var spec = MathF.Pow(MathF.Max(0f, Vector3.Dot(normal, Vector3.Normalize(light + eyeDir))), tri.Surface is "Chrome" or "Glass" ? 28f : 12f);
            var rgb = tri.Color * shade + new Vector3(spec * (tri.Surface == "Chrome" ? 0.55f : 0.18f));
            if (tri.Surface == "Emissive") rgb = Vector3.Max(rgb, tri.Color * 0.95f);
            painted += FillTriangle(pixels, depth, ax, ay, az, bx, by, bz, cx, cy, cz, rgb);
        }
        return painted == 0 ? Placeholder(fixture) : pixels;
    }

    private static List<AssetPart> LoadParts(FixtureDef fixture)
    {
        try
        {
            if (BeamNGLiveParts.IsLiveFile(fixture.File))
                return BeamNGLiveParts.Load(fixture.File);
            if (CustomFixtureCatalogService.IsCustomFile(fixture.File) || fixture.Id.StartsWith("custom_", StringComparison.OrdinalIgnoreCase))
                return CustomFixtureCatalogService.Load(fixture.Id);
            return StudioAssets.Load(fixture.File);
        }
        catch
        {
            return new List<AssetPart>();
        }
    }

    private static Vector3 ColorFor(AssetPart part)
    {
        var painted = new Vector3(part.BaseColor.X, part.BaseColor.Y, part.BaseColor.Z);
        if (painted.LengthSquared() > 0.02f && painted != Vector3.One)
            return Vector3.Clamp(painted, Vector3.Zero, Vector3.One);
        return part.Surface switch
        {
            "Glass" => new Vector3(0.45f, 0.72f, 0.88f),
            "Chrome" => new Vector3(0.82f, 0.84f, 0.88f),
            "Rubber" => new Vector3(0.12f, 0.12f, 0.13f),
            "Trim" => new Vector3(0.18f, 0.18f, 0.20f),
            "Emissive" => new Vector3(1f, 0.55f, 0.18f),
            "Interior" => new Vector3(0.28f, 0.24f, 0.22f),
            _ => new Vector3(0.92f, 0.42f, 0.12f)
        };
    }

    private static void Project(Vector3 p, Vector3 center, Vector3 right, Vector3 up, Vector3 forward, float scale, out float x, out float y, out float z)
    {
        var d = p - center;
        x = Width * 0.5f + Vector3.Dot(d, right) * scale;
        y = Height * 0.5f - Vector3.Dot(d, up) * scale;
        z = Vector3.Dot(d, forward);
    }

    private static int FillTriangle(byte[] pixels, float[] depth, float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, Vector3 rgb)
    {
        var minX = Math.Clamp((int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx))), 0, Width - 1);
        var maxX = Math.Clamp((int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))), 0, Width - 1);
        var minY = Math.Clamp((int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy))), 0, Height - 1);
        var maxY = Math.Clamp((int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))), 0, Height - 1);
        var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (MathF.Abs(area) < 1e-4f) return 0;
        var r = (byte)Math.Clamp((int)(rgb.X * 255f), 0, 255);
        var g = (byte)Math.Clamp((int)(rgb.Y * 255f), 0, 255);
        var b = (byte)Math.Clamp((int)(rgb.Z * 255f), 0, 255);
        var painted = 0;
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
                var w = 1f - u - v;
                var z = az * w + bz * u + cz * v;
                var i = y * Width + x;
                if (z >= depth[i]) continue;
                depth[i] = z;
                var o = i * 4;
                pixels[o] = b;
                pixels[o + 1] = g;
                pixels[o + 2] = r;
                pixels[o + 3] = 255;
                painted++;
            }
        }
        return painted;
    }

    private static byte[] Placeholder(FixtureDef fixture)
    {
        var pixels = new byte[Width * Height * 4];
        var accent = fixture.Wheel ? new Vector3(0.75f, 0.76f, 0.78f) : new Vector3(1f, 0.42f, 0.10f);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var o = (y * Width + x) * 4;
                var edge = x < 2 || y < 2 || x >= Width - 2 || y >= Height - 2;
                var dx = (x - Width * 0.5f) / 28f;
                var dy = (y - Height * 0.5f) / 18f;
                var blob = dx * dx + dy * dy < 1f;
                var c = edge ? new Vector3(0.18f, 0.19f, 0.22f) : blob ? accent : new Vector3(0.10f, 0.11f, 0.13f);
                pixels[o] = (byte)(c.Z * 255f);
                pixels[o + 1] = (byte)(c.Y * 255f);
                pixels[o + 2] = (byte)(c.X * 255f);
                pixels[o + 3] = 255;
            }
        }
        return pixels;
    }

    private static WriteableBitmap ToBitmap(byte[] pixels)
    {
        var bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var fb = bitmap.Lock();
        Marshal.Copy(pixels, 0, fb.Address, Math.Min(pixels.Length, fb.RowBytes * Height));
        return bitmap;
    }

    private readonly record struct Tri(Vector3 A, Vector3 B, Vector3 C, Vector3 Color, string Surface);
}
