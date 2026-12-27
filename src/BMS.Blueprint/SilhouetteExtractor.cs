// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BMS.Blueprint;

/// <summary>
/// Reads cleaned blueprint crops and extracts side, top, front, and rear silhouettes plus wheel circles.
/// All geometry is measured from the user's sheet. No vehicle outline is loaded from disk.
/// </summary>
public static class SilhouetteExtractor
{
    public static BlueprintAnalysis Extract(BlueprintSheet sheet)
    {
        if (!sheet.IsCalibrated)
            throw new InvalidOperationException("Calibrate length, width, and height before extracting silhouettes.");

        var analysis = new BlueprintAnalysis();
        var side = sheet.Find(BlueprintViewKind.Side) ?? throw new InvalidOperationException("Side view is missing.");
        var top = sheet.Find(BlueprintViewKind.Top) ?? throw new InvalidOperationException("Top view is missing.");
        var front = sheet.Find(BlueprintViewKind.Front) ?? throw new InvalidOperationException("Front view is missing.");
        var rear = sheet.Find(BlueprintViewKind.Rear) ?? throw new InvalidOperationException("Rear view is missing.");

        var length = (float)(sheet.LengthMm / 1000.0);
        var width = (float)(sheet.WidthMm / 1000.0);
        var height = (float)(sheet.HeightMm / 1000.0);

        using var sideImg = Image.Load<Rgba32>(side.ProcessedPng);
        using var topImg = Image.Load<Rgba32>(top.ProcessedPng);
        using var frontImg = Image.Load<Rgba32>(front.ProcessedPng);
        using var rearImg = Image.Load<Rgba32>(rear.ProcessedPng);
        var sideMask = BlueprintMask.Build(sideImg);
        analysis.PaintHex = sideMask.PaintHex;
        analysis.SideSpanX = sideMask.SpanX;
        analysis.SideSpanY = sideMask.SpanY;
        CleanToMask(sideImg, sideMask);
        CleanToMask(topImg, BlueprintMask.Build(topImg));
        CleanToMask(frontImg, BlueprintMask.Build(frontImg));
        CleanToMask(rearImg, BlueprintMask.Build(rearImg));

        DetectWheels(sideImg, sheet, length, height, analysis);
        analysis.Side = SampleSide(sideImg, sheet.FrontOnLeft, length, height, analysis);
        analysis.Top = SampleTop(topImg, sheet.FrontOnLeft, length, width);
        analysis.Front = SampleWidthProfile(frontImg, width, height);
        analysis.Rear = SampleWidthProfile(rearImg, width, height);
        analysis.Note = $"Extracted {analysis.Side.Count} side stations, {analysis.Top.Count} top stations. Front wheel r={analysis.FrontWheel.Radius:0.###} m, rear wheel r={analysis.RearWheel.Radius:0.###} m.";
        return analysis;
    }

    /// <summary>Finds up to two wheel circles in a side-view crop, in pixels.</summary>
    public static List<(int X, int Y, int R)> DetectWheelPixels(byte[] png)
    {
        using var image = Image.Load<Rgba32>(png);
        CleanToMask(image, BlueprintMask.Build(image));
        var box = InkBounds(image);
        var spanX = Math.Max(1, box.MaxX - box.MinX);
        var spanY = Math.Max(1, box.MaxY - box.MinY);
        var minR = Math.Max(6, spanY / 14);
        var maxR = Math.Max(minR + 2, spanY / 4);
        var best = new List<(float Score, int X, int Y, int R)>();
        for (var r = minR; r <= maxR; r += Math.Max(1, (maxR - minR) / 8))
        {
            for (var y = box.MinY + spanY / 2; y <= box.MaxY - r / 2; y += 3)
            {
                for (var x = box.MinX + r; x <= box.MaxX - r; x += 3)
                {
                    var score = CircleScore(image, x, y, r);
                    if (score < 0.42f) continue;
                    best.Add((score, x, y, r));
                }
            }
        }

        best.Sort((a, b) => b.Score.CompareTo(a.Score));
        var picked = new List<(int X, int Y, int R)>();
        foreach (var hit in best)
        {
            if (picked.Any(p => Math.Abs(p.X - hit.X) < hit.R)) continue;
            picked.Add((hit.X, hit.Y, hit.R));
            if (picked.Count == 2) break;
        }
        _ = spanX;
        return picked;
    }

    public static void ApplyManualWheels(BlueprintAnalysis analysis, float frontY, float rearY, float diameter, float centerZ)
    {
        var radius = Math.Max(0.12f, diameter * 0.5f);
        analysis.FrontWheel = new DetectedWheel { CenterY = frontY, CenterZ = centerZ > 0 ? centerZ : radius, Radius = radius, Manual = true };
        analysis.RearWheel = new DetectedWheel { CenterY = rearY, CenterZ = centerZ > 0 ? centerZ : radius, Radius = radius, Manual = true };
    }

    private static List<LengthStation> SampleSide(Image<Rgba32> image, bool frontOnLeft, float length, float height, BlueprintAnalysis analysis)
    {
        var box = InkBounds(image);
        var stations = new List<LengthStation>();
        const int count = 32;
        for (var i = 0; i < count; i++)
        {
            var t = i / (float)(count - 1);
            var u = frontOnLeft ? t : 1f - t;
            var x = box.MinX + (int)Math.Round(u * Math.Max(1, box.MaxX - box.MinX));
            x = Math.Clamp(x, 0, image.Width - 1);
            if (!ColumnSpan(image, x, box, out var topPx, out var botPx))
                continue;

            var roof = PixelToZ(topPx, box, height);
            var floor = PixelToZ(botPx, box, height);
            var y = StationToY(t, length);
            floor = LiftFloorAboveWheels(y, floor, analysis);
            stations.Add(new LengthStation
            {
                Station = t,
                RoofZ = Math.Clamp(roof, 0.05f, height),
                FloorZ = Math.Clamp(floor, 0.02f, roof - 0.04f),
                HalfWidth = 0f
            });
        }
        return stations;
    }

    private static List<LengthStation> SampleTop(Image<Rgba32> image, bool frontOnLeft, float length, float width)
    {
        var box = InkBounds(image);
        var stations = new List<LengthStation>();
        const int count = 32;
        for (var i = 0; i < count; i++)
        {
            var t = i / (float)(count - 1);
            var u = frontOnLeft ? t : 1f - t;
            var x = box.MinX + (int)Math.Round(u * Math.Max(1, box.MaxX - box.MinX));
            x = Math.Clamp(x, 0, image.Width - 1);
            if (!ColumnSpan(image, x, box, out var minV, out var maxV))
                continue;
            var spanPx = Math.Max(1, box.MaxY - box.MinY);
            var half = (maxV - minV) * 0.5f / spanPx * width;
            stations.Add(new LengthStation
            {
                Station = t,
                HalfWidth = Math.Clamp(half, width * 0.12f, width * 0.52f)
            });
        }
        return stations;
    }

    private static List<HeightStation> SampleWidthProfile(Image<Rgba32> image, float width, float height)
    {
        var box = InkBounds(image);
        var list = new List<HeightStation>();
        const int count = 16;
        for (var i = 0; i < count; i++)
        {
            var h01 = i / (float)(count - 1);
            var z = h01 * height;
            var py = box.MaxY - (int)Math.Round(h01 * Math.Max(1, box.MaxY - box.MinY));
            py = Math.Clamp(py, 0, image.Height - 1);
            if (!RowSpan(image, py, box, out var minX, out var maxX))
                continue;
            var spanPx = Math.Max(1, box.MaxX - box.MinX);
            var half = (maxX - minX) * 0.5f / spanPx * width;
            list.Add(new HeightStation { Height01 = h01, HalfWidth = Math.Clamp(half, width * 0.08f, width * 0.52f) });
            _ = z;
        }
        return list;
    }

    private static void DetectWheels(Image<Rgba32> image, BlueprintSheet sheet, float length, float height, BlueprintAnalysis analysis)
    {
        var box = InkBounds(image);
        var spanX = Math.Max(1, box.MaxX - box.MinX);
        var spanY = Math.Max(1, box.MaxY - box.MinY);
        var minR = Math.Max(6, spanY / 14);
        var maxR = Math.Max(minR + 2, spanY / 4);
        var best = new List<(float Score, int X, int Y, int R)>();

        for (var r = minR; r <= maxR; r += Math.Max(1, (maxR - minR) / 8))
        {
            for (var y = box.MinY + spanY / 2; y <= box.MaxY - r / 2; y += 3)
            {
                for (var x = box.MinX + r; x <= box.MaxX - r; x += 3)
                {
                    var score = CircleScore(image, x, y, r);
                    if (score < 0.42f) continue;
                    best.Add((score, x, y, r));
                }
            }
        }

        best.Sort((a, b) => b.Score.CompareTo(a.Score));
        var picked = new List<(int X, int Y, int R)>();
        foreach (var hit in best)
        {
            if (picked.Any(p => Math.Abs(p.X - hit.X) < hit.R)) continue;
            picked.Add((hit.X, hit.Y, hit.R));
            if (picked.Count == 2) break;
        }

        if (picked.Count < 2)
        {
            var radius = Math.Clamp(height * 0.22f, 0.22f, 0.42f);
            var wb = sheet.WheelbaseMm > 0 ? (float)(sheet.WheelbaseMm / 1000.0) : length * 0.58f;
            analysis.FrontWheel = new DetectedWheel { CenterY = -wb * 0.5f, CenterZ = radius, Radius = radius };
            analysis.RearWheel = new DetectedWheel { CenterY = wb * 0.5f, CenterZ = radius, Radius = radius };
            return;
        }

        picked.Sort((a, b) => a.X.CompareTo(b.X));
        var left = picked[0];
        var right = picked[1];
        var frontPx = sheet.FrontOnLeft ? left : right;
        var rearPx = sheet.FrontOnLeft ? right : left;
        analysis.FrontWheel = ToWheel(frontPx, box, sheet.FrontOnLeft, length, height);
        analysis.RearWheel = ToWheel(rearPx, box, sheet.FrontOnLeft, length, height);
    }

    private static DetectedWheel ToWheel((int X, int Y, int R) px, InkBox box, bool frontOnLeft, float length, float height)
    {
        var u = (px.X - box.MinX) / (float)Math.Max(1, box.MaxX - box.MinX);
        var station = frontOnLeft ? u : 1f - u;
        var radius = px.R / (float)Math.Max(1, box.MaxY - box.MinY) * height;
        return new DetectedWheel
        {
            CenterY = StationToY(station, length),
            CenterZ = PixelToZ(px.Y, box, height),
            Radius = Math.Clamp(radius, 0.16f, 0.55f)
        };
    }

    private static float CircleScore(Image<Rgba32> image, int cx, int cy, int r)
    {
        var hits = 0;
        var total = 0;
        for (var i = 0; i < 24; i++)
        {
            var a = i * MathF.Tau / 24f;
            var x = cx + (int)MathF.Round(MathF.Cos(a) * r);
            var y = cy + (int)MathF.Round(MathF.Sin(a) * r);
            total++;
            if (IsInk(image, x, y) || IsInk(image, x + 1, y) || IsInk(image, x, y + 1))
                hits++;
        }
        return hits / (float)total;
    }

    private static float LiftFloorAboveWheels(float y, float floor, BlueprintAnalysis analysis)
    {
        foreach (var wheel in new[] { analysis.FrontWheel, analysis.RearWheel })
        {
            if (wheel.Radius <= 0) continue;
            var dy = MathF.Abs(y - wheel.CenterY);
            if (dy > wheel.Radius * 1.15f) continue;
            var arch = wheel.CenterZ + MathF.Sqrt(MathF.Max(0f, wheel.Radius * wheel.Radius - dy * dy)) * 0.15f + wheel.Radius * 0.55f;
            floor = MathF.Max(floor, MathF.Min(arch, wheel.CenterZ + wheel.Radius * 0.95f));
        }
        return floor;
    }

    private static float StationToY(float station, float length) => -length * 0.5f + station * length;

    private static float PixelToZ(int py, InkBox box, float height)
    {
        var v = (box.MaxY - py) / (float)Math.Max(1, box.MaxY - box.MinY);
        return Math.Clamp(v, 0f, 1f) * height;
    }

    private static bool ColumnSpan(Image<Rgba32> image, int x, InkBox box, out int minY, out int maxY)
    {
        minY = image.Height;
        maxY = -1;
        var ink = 0;
        for (var y = box.MinY; y <= box.MaxY; y++)
        {
            if (!IsInk(image, x, y)) continue;
            ink++;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        return ink >= 3 && maxY > minY;
    }

    private static bool RowSpan(Image<Rgba32> image, int y, InkBox box, out int minX, out int maxX)
    {
        minX = image.Width;
        maxX = -1;
        var ink = 0;
        for (var x = box.MinX; x <= box.MaxX; x++)
        {
            if (!IsInk(image, x, y)) continue;
            ink++;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
        }
        return ink >= 3 && maxX > minX;
    }

    private static InkBox InkBounds(Image<Rgba32> image)
    {
        var box = new InkBox { MinX = image.Width, MinY = image.Height, MaxX = 0, MaxY = 0 };
        var found = false;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (!IsInk(image, x, y)) continue;
                found = true;
                if (x < box.MinX) box.MinX = x;
                if (y < box.MinY) box.MinY = y;
                if (x > box.MaxX) box.MaxX = x;
                if (y > box.MaxY) box.MaxY = y;
            }
        }
        if (!found)
            return new InkBox { MinX = 0, MinY = 0, MaxX = image.Width - 1, MaxY = image.Height - 1 };
        return box;
    }

    internal static void CleanToMask(Image<Rgba32> image, BlueprintMask mask)
    {
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (mask[x, y]) continue;
                image[x, y] = new Rgba32(255, 255, 255, 255);
            }
        }
    }

    private static bool IsInk(Image<Rgba32> image, int x, int y)
    {
        if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) return false;
        var p = image[x, y];
        if (p.A < 24) return false;
        var lum = (0.2126f * p.R + 0.7152f * p.G + 0.0722f * p.B) / 255f;
        return lum < 0.92f;
    }

    private struct InkBox
    {
        public int MinX, MinY, MaxX, MaxY;
    }
}
