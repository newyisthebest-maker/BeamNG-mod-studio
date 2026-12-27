// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using System.Text.Json;
using BMS.Blueprint;
using BMS.Core;
using BMS.Geometry;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BMS.App;

/// <summary>Headless showroom rasterizer for blueprint rebuilds. No window or OpenGL context is required.</summary>
public static class BlueprintShowroomRenderer
{
    public const int Width = 1280;
    public const int Height = 720;

    public static void RenderBlueprint(string imagePath, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var (project, detail) = BlueprintRebuild.Build(imagePath);
        var bounds = SceneGraph.VehicleBounds(project);
        var center = bounds.IsEmpty ? new Vector3(0f, 0f, 0.7f) : bounds.Center;
        var radius = bounds.IsEmpty ? 2.6f : Math.Max(bounds.Size.Y, Math.Max(bounds.Size.X * 1.35f, bounds.Size.Z * 1.7f)) * 0.78f;

        Save(project, Path.Combine(outputDir, "front34.png"), center + new Vector3(radius * 0.92f, -radius * 1.28f, radius * 0.38f), center + new Vector3(0f, 0f, 0.05f));
        if (!string.Equals(Environment.GetEnvironmentVariable("BMS_RENDER_FRONT_ONLY"), "1", StringComparison.Ordinal))
        {
            Save(project, Path.Combine(outputDir, "side.png"), center + new Vector3(radius * 1.85f, 0.02f, radius * 0.06f), center);
            Save(project, Path.Combine(outputDir, "rear34.png"), center + new Vector3(radius * 0.92f, radius * 1.28f, radius * 0.36f), center + new Vector3(0f, 0f, 0.05f));
        }

        var metrics = new Dictionary<string, object?>
        {
            ["bodyStyle"] = detail.BodyClass,
            ["threeBox"] = detail.ThreeBox,
            ["wheelbase"] = Math.Abs(detail.RearAxleT - detail.FrontAxleT) * detail.Length,
            ["length"] = detail.Length,
            ["width"] = detail.Width,
            ["height"] = detail.Height,
            ["grilleType"] = detail.GrilleType,
            ["spoilerType"] = detail.SpoilerType,
            ["exhaustCount"] = detail.ExhaustCount,
            ["hoodFeature"] = detail.HoodFeature,
            ["roofRails"] = detail.RoofRails,
            ["paintRgb"] = detail.PaintHex,
            ["triangleCount"] = project.Objects.Sum(o => o.Mesh.TriangleCount),
            ["wheelRadius"] = detail.WheelRadius,
            ["wheels"] = project.WheelHubs.Select(h => new { h.Corner, h.X, h.Y, h.Z }).ToArray()
        };
        File.WriteAllText(Path.Combine(outputDir, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Save(BmsProject project, string path, Vector3 eye, Vector3 target)
    {
        var pixels = Raster(project, eye, target);
        using var image = Image.LoadPixelData<Rgba32>(pixels, Width, Height);
        image.SaveAsPng(path);
    }

    private static Rgba32[] Raster(BmsProject project, Vector3 eye, Vector3 target)
    {
        const int scale = 2;
        var hiW = Width * scale;
        var hiH = Height * scale;
        var hi = RasterSized(project, eye, target, hiW, hiH);
        var pixels = new Rgba32[Width * Height];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                int r = 0, g = 0, b = 0;
                for (var oy = 0; oy < scale; oy++)
                for (var ox = 0; ox < scale; ox++)
                {
                    var p = hi[(y * scale + oy) * hiW + x * scale + ox];
                    r += p.R; g += p.G; b += p.B;
                }
                pixels[y * Width + x] = new Rgba32((byte)(r / 4), (byte)(g / 4), (byte)(b / 4), 255);
            }
        }
        return pixels;
    }

    private static Rgba32[] RasterSized(BmsProject project, Vector3 eye, Vector3 target, int width, int height)
    {
        var color = new Vector3[width * height];
        var depth = new float[width * height];
        Array.Fill(depth, float.PositiveInfinity);
        for (var y = 0; y < height; y++)
        {
            var t = y / (float)(height - 1);
            for (var x = 0; x < width; x++)
            {
                var u = x / (float)(width - 1);
                var radial = MathF.Sqrt((u - 0.5f) * (u - 0.5f) + (t - 0.42f) * (t - 0.42f));
                var sky = Vector3.Lerp(new Vector3(0.20f, 0.22f, 0.25f), new Vector3(0.07f, 0.08f, 0.10f), Math.Clamp(t * 0.72f + radial * 0.55f, 0f, 1f));
                color[y * width + x] = sky;
            }
        }

        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitZ);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(36f * MathF.PI / 180f, width / (float)height, 0.08f, 80f);
        var vp = view * proj;

        var opaque = new List<Tri>();
        var glass = new List<Tri>();
        foreach (var obj in project.Objects)
        {
            if (!obj.Visible || obj.Mesh.Faces.Count == 0) continue;
            var world = SceneGraph.WorldMatrix(project, obj);
            foreach (var face in obj.Mesh.Faces)
            {
                if (face.Indices.Count < 3) continue;
                for (var i = 1; i < face.Indices.Count - 1; i++)
                {
                    var tri = MakeTri(obj, world, face.Indices[0], face.Indices[i], face.Indices[i + 1], vp, width, height);
                    if (tri == null) continue;
                    if (obj.Surface == "Glass" || obj.Opacity < 0.98f) glass.Add(tri);
                else if (obj.Surface == "Emissive") opaque.Add(tri);
                    else opaque.Add(tri);
                }
            }
        }

        DrawCyclorama(color, depth, eye, target, width, height);
        DrawContactShadow(project, color, depth, eye, target, width, height);
        foreach (var tri in opaque)
            DrawTri(color, depth, tri, eye, width, height, blend: false);
        glass.Sort((a, b) => b.Depth.CompareTo(a.Depth));
        foreach (var tri in glass)
            DrawTri(color, depth, tri, eye, width, height, blend: true);

        var pixels = new Rgba32[width * height];
        for (var i = 0; i < pixels.Length; i++)
        {
            var c = Vector3.Clamp(color[i], Vector3.Zero, Vector3.One);
            pixels[i] = new Rgba32((byte)(c.X * 255f), (byte)(c.Y * 255f), (byte)(c.Z * 255f), 255);
        }
        return pixels;
    }

    private sealed class Tri
    {
        public Vector3 A, B, C;
        public Vector3 WA, WB, WC;
        public Vector3 NA, NB, NC;
        public Vector3 Color;
        public Vector3 ColorA, ColorB, ColorC;
        public bool VertexPaint;
        public float Metallic, Roughness, Clearcoat, Opacity;
        public float Depth;
        public bool TwoSided;
        public bool Glass;
    }

    private static Tri? MakeTri(SceneObject obj, Matrix4x4 world, int ia, int ib, int ic, Matrix4x4 vp, int width, int height)
    {
        var mesh = obj.Mesh;
        if ((uint)ia >= (uint)mesh.Vertices.Count || (uint)ib >= (uint)mesh.Vertices.Count || (uint)ic >= (uint)mesh.Vertices.Count)
            return null;
        var va = mesh.Vertices[ia];
        var vb = mesh.Vertices[ib];
        var vc = mesh.Vertices[ic];
        var a = Vector3.Transform(va.Position, world);
        var b = Vector3.Transform(vb.Position, world);
        var c = Vector3.Transform(vc.Position, world);
        var na = Vector3.Normalize(Vector3.TransformNormal(va.Normal, world));
        var nb = Vector3.Normalize(Vector3.TransformNormal(vb.Normal, world));
        var nc = Vector3.Normalize(Vector3.TransformNormal(vc.Normal, world));
        if (!Project(a, vp, width, height, out var pa) || !Project(b, vp, width, height, out var pb) || !Project(c, vp, width, height, out var pc))
            return null;
        return new Tri
        {
            A = pa, B = pb, C = pc,
            WA = a, WB = b, WC = c,
            NA = na, NB = nb, NC = nc,
            Color = ParseHex(obj.BaseColor),
            ColorA = VertexAlbedo(obj, va),
            ColorB = VertexAlbedo(obj, vb),
            ColorC = VertexAlbedo(obj, vc),
            VertexPaint = va.HasVertexColor || vb.HasVertexColor || vc.HasVertexColor,
            Metallic = obj.Surface == "Rubber" ? 0f : obj.Metallic,
            Roughness = obj.Surface == "Rubber" ? 0.88f : obj.Surface == "Glass" ? 0.05f : obj.Roughness,
            Clearcoat = obj.Clearcoat,
            Opacity = obj.Surface == "Glass" ? Math.Clamp(obj.Opacity, 0.55f, 0.88f) : obj.Opacity,
            Depth = (pa.Z + pb.Z + pc.Z) / 3f,
            TwoSided = obj.TwoSided || obj.Surface == "Glass",
            Glass = obj.Surface == "Glass" && obj.Category == BMS.Components.ComponentCategory.Window
        };
    }

    private static void DrawCyclorama(Vector3[] color, float[] depth, Vector3 eye, Vector3 target, int width, int height)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitZ);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(36f * MathF.PI / 180f, width / (float)height, 0.08f, 80f);
        var vp = view * proj;
        var floor = new Vector3(0.20f, 0.22f, 0.25f);
        var wall = new Vector3(0.11f, 0.12f, 0.14f);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var idx = y * width + x;
                var dir = CameraRay(eye, target, x, y, width, height);
                if (dir.Z < -1e-4f)
                {
                    var tHit = -eye.Z / dir.Z;
                    if (tHit > 0.05f)
                    {
                        var hit = eye + dir * tHit;
                        var dist = new Vector2(hit.X, hit.Y).Length();
                        // Flat studio floor that eases into a curved cyclorama wall.
                        var curve = Math.Clamp((dist - 4.4f) / 5.8f, 0f, 1f);
                        curve = curve * curve * (3f - 2f * curve);
                        var radial = 0.86f + 0.14f * Math.Clamp(1f - dist / 12f, 0f, 1f);
                        var shade = Vector3.Lerp(floor * radial, wall, curve);
                        color[idx] = shade;
                        if (Project(hit, vp, width, height, out var screen))
                            depth[idx] = screen.Z;
                        continue;
                    }
                }

                // Rays that miss the floor meet the curved backdrop, so the frame has no hard cutoff.
                var backdrop = eye + dir * 18f;
                var rise = Math.Clamp((backdrop.Z + 0.4f) / 3.2f, 0f, 1f);
                color[idx] = Vector3.Lerp(wall, color[idx], rise);
            }
        }
    }

    private static Vector3 CameraRay(Vector3 eye, Vector3 target, int x, int y, int width, int height)
    {
        var forward = Vector3.Normalize(target - eye);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        if (right.LengthSquared() < 1e-8f) right = Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(right, forward));
        var aspect = width / (float)height;
        var tan = MathF.Tan(36f * MathF.PI / 360f);
        var ndcX = (x + 0.5f) / width * 2f - 1f;
        var ndcY = 1f - (y + 0.5f) / height * 2f;
        return Vector3.Normalize(forward + right * (ndcX * tan * aspect) + up * (ndcY * tan));
    }

    private static bool GroundHit(Vector3 eye, Vector3 target, int x, int y, int width, int height, out Vector3 hit)
    {
        hit = default;
        var dir = CameraRay(eye, target, x, y, width, height);
        if (dir.Z >= -1e-4f) return false;
        var tHit = -eye.Z / dir.Z;
        if (tHit <= 0.05f) return false;
        hit = eye + dir * tHit;
        return true;
    }

    private static void DrawContactShadow(BmsProject project, Vector3[] color, float[] depth, Vector3 eye, Vector3 target, int width, int height)
    {
        var bounds = SceneGraph.VehicleBounds(project);
        if (bounds.IsEmpty) return;
        var hx = Math.Max(0.6f, bounds.Size.X * 0.58f);
        var hy = Math.Max(1.1f, bounds.Size.Y * 0.52f);
        var cx = bounds.Center.X;
        var cy = bounds.Center.Y;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (!GroundHit(eye, target, x, y, width, height, out var hit)) continue;
                var nx = (hit.X - cx) / hx;
                var ny = (hit.Y - cy) / hy;
                var r = nx * nx + ny * ny;
                if (r >= 1f) continue;
                var a = (1f - r) * (1f - r) * 0.46f;
                var idx = y * width + x;
                color[idx] = Vector3.Lerp(color[idx], new Vector3(0.05f, 0.055f, 0.06f), a);
            }
        }
    }

    private static void DrawTri(Vector3[] color, float[] depth, Tri tri, Vector3 eye, int width, int height, bool blend)
    {
        var minX = Math.Clamp((int)MathF.Floor(Math.Min(tri.A.X, Math.Min(tri.B.X, tri.C.X))), 0, width - 1);
        var maxX = Math.Clamp((int)MathF.Ceiling(Math.Max(tri.A.X, Math.Max(tri.B.X, tri.C.X))), 0, width - 1);
        var minY = Math.Clamp((int)MathF.Floor(Math.Min(tri.A.Y, Math.Min(tri.B.Y, tri.C.Y))), 0, height - 1);
        var maxY = Math.Clamp((int)MathF.Ceiling(Math.Max(tri.A.Y, Math.Max(tri.B.Y, tri.C.Y))), 0, height - 1);
        var area = Edge(tri.A, tri.B, tri.C);
        if (MathF.Abs(area) < 1e-4f) return;
        if (area < 0f && !tri.TwoSided) return;
        var sign = area < 0f ? -1f : 1f;

        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var p = new Vector3(x + 0.5f, y + 0.5f, 0f);
                var w0 = Edge(tri.B, tri.C, p) * sign;
                var w1 = Edge(tri.C, tri.A, p) * sign;
                var w2 = Edge(tri.A, tri.B, p) * sign;
                if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
                var inv = 1f / (MathF.Abs(area));
                w0 *= inv; w1 *= inv; w2 *= inv;
                var z = tri.A.Z * w0 + tri.B.Z * w1 + tri.C.Z * w2;
                var idx = y * width + x;
                if (!blend && z >= depth[idx]) continue;
                if (blend && z > depth[idx] + 0.002f) continue;

                var n = Vector3.Normalize(tri.NA * w0 + tri.NB * w1 + tri.NC * w2);
                if (sign < 0f) n = -n;
                if (tri.VertexPaint)
                    tri.Color = tri.ColorA * w0 + tri.ColorB * w1 + tri.ColorC * w2;
                var world = tri.WA * w0 + tri.WB * w1 + tri.WC * w2;
                var view = Vector3.Normalize(eye - world);
                var lit = Shade(tri, n, view);
                if (blend)
                {
                    var a = tri.Opacity;
                    var under = color[idx];
                    // A window with no cabin behind it must still read as tinted glass,
                    // not as a hole through to the studio backdrop.
                    if (!float.IsFinite(depth[idx]))
                        under = new Vector3(0.16f, 0.20f, 0.24f);
                    color[idx] = Vector3.Lerp(under, lit, a);
                }
                else
                {
                    color[idx] = lit;
                    depth[idx] = z;
                }
            }
        }
    }

    private static Vector3 Shade(Tri tri, Vector3 n, Vector3 view)
    {
        var albedo = tri.VertexPaint ? tri.Color : tri.Color;
        if (tri.VertexPaint)
            albedo = tri.Color;
        else if (tri.Roughness > 0.8f && tri.Metallic < 0.05f)
            albedo = new Vector3(0.08f, 0.08f, 0.09f);
        var key = Vector3.Normalize(new Vector3(0.35f, -0.55f, 0.78f));
        var fill = Vector3.Normalize(new Vector3(-0.45f, 0.25f, 0.35f));
        var hemi = 0.78f + 0.08f * Math.Clamp(n.Z * 0.5f + 0.5f, 0f, 1f);
        var ndl = MathF.Max(0f, Vector3.Dot(n, key));
        var ndf = MathF.Max(0f, Vector3.Dot(n, fill));
        // Keep the projected blueprint color readable. Highlights sit on top of the paint.
        var diffuse = albedo * (hemi + 0.16f * ndl + 0.06f * ndf);
        var half = Vector3.Normalize(key + view);
        var specPow = MathF.Pow(2f, 8f * (1f - tri.Roughness));
        var spec = MathF.Pow(MathF.Max(0f, Vector3.Dot(n, half)), specPow);
        var f0 = Vector3.Lerp(new Vector3(0.04f), albedo, tri.Metallic);
        var specular = f0 * spec * (0.10f + 0.16f * (1f - tri.Roughness));
        var coat = tri.Clearcoat * MathF.Pow(MathF.Max(0f, Vector3.Dot(n, half)), 80f) * 0.16f;
        var rim = MathF.Pow(1f - MathF.Max(0f, Vector3.Dot(n, view)), 3f) * 0.03f;
        if (tri.Glass)
        {
            var ndv = MathF.Max(0f, Vector3.Dot(n, view));
            var fres = 0.08f + 0.92f * MathF.Pow(1f - ndv, 3f);
            var sky = Vector3.Lerp(new Vector3(0.42f, 0.54f, 0.64f), new Vector3(0.82f, 0.90f, 0.96f), fres);
            var tint = albedo * 0.62f + new Vector3(0.08f, 0.12f, 0.16f);
            var glass = Vector3.Lerp(tint, sky, 0.46f + fres * 0.40f);
            var glint = MathF.Pow(MathF.Max(0f, Vector3.Dot(n, Vector3.Normalize(key + view))), 72f) * 0.48f;
            return Vector3.Clamp(glass + new Vector3(glint), Vector3.Zero, Vector3.One);
        }
        if (tri.Opacity < 0.98f)
        {
            var ndv = MathF.Max(0f, Vector3.Dot(n, view));
            var fres = MathF.Pow(1f - ndv, 2.4f);
            var sky = Vector3.Lerp(new Vector3(0.55f, 0.62f, 0.68f), new Vector3(0.86f, 0.90f, 0.94f), fres);
            var lens = Vector3.Lerp(albedo * 0.45f + new Vector3(0.16f, 0.18f, 0.20f), sky, 0.28f + fres * 0.30f);
            var glint = MathF.Pow(MathF.Max(0f, Vector3.Dot(n, Vector3.Normalize(key + view))), 80f) * 0.55f;
            return Vector3.Clamp(lens + new Vector3(glint), Vector3.Zero, Vector3.One);
        }
        return Vector3.Clamp(diffuse * (1f - tri.Metallic * 0.20f) + specular + new Vector3(coat + rim), Vector3.Zero, Vector3.One);
    }

    private static bool Project(Vector3 world, Matrix4x4 vp, int width, int height, out Vector3 screen)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), vp);
        if (clip.W <= 0.05f)
        {
            screen = default;
            return false;
        }
        var ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        screen = new Vector3((ndc.X * 0.5f + 0.5f) * width, (1f - (ndc.Y * 0.5f + 0.5f)) * height, ndc.Z);
        return ndc.Z is > -1.2f and < 1.2f;
    }

    private static float Edge(Vector3 a, Vector3 b, Vector3 c) => (c.X - a.X) * (b.Y - a.Y) - (c.Y - a.Y) * (b.X - a.X);

    private static Matrix4x4 LookAt(Vector3 eye, Vector3 target, Vector3 up)
    {
        var z = Vector3.Normalize(eye - target);
        var x = Vector3.Normalize(Vector3.Cross(up, z));
        var y = Vector3.Cross(z, x);
        return new Matrix4x4(
            x.X, y.X, z.X, 0f,
            x.Y, y.Y, z.Y, 0f,
            x.Z, y.Z, z.Z, 0f,
            -Vector3.Dot(x, eye), -Vector3.Dot(y, eye), -Vector3.Dot(z, eye), 1f);
    }

    private static Matrix4x4 Perspective(float fov, float aspect, float near, float far)
    {
        var f = 1f / MathF.Tan(fov * 0.5f);
        return new Matrix4x4(
            f / aspect, 0f, 0f, 0f,
            0f, f, 0f, 0f,
            0f, 0f, far / (near - far), -1f,
            0f, 0f, near * far / (near - far), 0f);
    }

    private static Vector3 VertexAlbedo(SceneObject obj, MeshVertex vertex)
    {
        if (!string.IsNullOrWhiteSpace(obj.BaseColor)) return ParseHex(obj.BaseColor);
        if (vertex.HasVertexColor) return vertex.Color;
        return ParseHex(obj.BaseColor);
    }

    private static Vector3 ParseHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex[0] != '#' || hex.Length < 7)
            return new Vector3(0.55f, 0.58f, 0.62f);
        var r = Convert.ToInt32(hex.Substring(1, 2), 16) / 255f;
        var g = Convert.ToInt32(hex.Substring(3, 2), 16) / 255f;
        var b = Convert.ToInt32(hex.Substring(5, 2), 16) / 255f;
        return new Vector3(r, g, b);
    }
}
