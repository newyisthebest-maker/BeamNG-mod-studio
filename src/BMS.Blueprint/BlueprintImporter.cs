// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BMS.Blueprint;

/// <summary>
/// Loads a PNG or JPG 4-view blueprint sheet, splits it into Side, Front, Top, and Rear,
/// thresholds watermarks, and calibrates millimeter scale.
/// Default quadrant layout matches common sheets: Side top-left, Front top-right, Top bottom-left, Rear bottom-right.
/// </summary>
public static class BlueprintImporter
{
    public static BlueprintSheet Load(string path, float watermarkThreshold = 0.86f)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Blueprint image not found.", path);

        using var image = Image.Load<Rgba32>(path);
        var sheet = new BlueprintSheet
        {
            SourceFileName = Path.GetFileName(path),
            SourceWidth = image.Width,
            SourceHeight = image.Height,
            WatermarkThreshold = Math.Clamp(watermarkThreshold, 0.05f, 0.99f),
            SourcePng = EncodePng(image)
        };
        DetectQuadrants(image, sheet);
        Reprocess(sheet);
        TightenToInk(sheet);
        return sheet;
    }

    /// <summary>Shrinks each crop to the remaining ink after the watermark threshold.</summary>
    public static void TightenToInk(BlueprintSheet sheet)
    {
        foreach (var view in sheet.Views)
        {
            if (view.ProcessedPng.Length == 0) continue;
            using var crop = Image.Load<Rgba32>(view.ProcessedPng);
            var mask = BlueprintMask.Build(crop);
            var minX = mask.MinX;
            var minY = mask.MinY;
            var maxX = mask.MaxX;
            var maxY = mask.MaxY;
            var found = mask.MaxX > mask.MinX && mask.MaxY > mask.MinY;
            if (!found) continue;
            const int pad = 4;
            minX = Math.Max(0, minX - pad);
            minY = Math.Max(0, minY - pad);
            maxX = Math.Min(crop.Width - 1, maxX + pad);
            maxY = Math.Min(crop.Height - 1, maxY + pad);
            view.X += minX;
            view.Y += minY;
            view.Width = Math.Max(2, maxX - minX + 1);
            view.Height = Math.Max(2, maxY - minY + 1);
        }
        Reprocess(sheet);
    }

    /// <summary>Re-runs quadrant detection on the stored source image and refreshes crops.</summary>
    public static void Redetect(BlueprintSheet sheet)
    {
        using var image = LoadSource(sheet);
        DetectQuadrants(image, sheet);
        Reprocess(sheet);
        TightenToInk(sheet);
        if (sheet.LengthMm > 0 && sheet.WidthMm > 0 && sheet.HeightMm > 0)
            ApplyCalibration(sheet);
    }

    /// <summary>Rebuilds each view's processed PNG from the current crop and threshold.</summary>
    public static void Reprocess(BlueprintSheet sheet)
    {
        using var image = LoadSource(sheet);
        foreach (var view in sheet.Views)
        {
            ClampCrop(view, image.Width, image.Height);
            using var crop = image.Clone(ctx => ctx.Crop(new Rectangle(view.X, view.Y, view.Width, view.Height)));
            ApplyThreshold(crop, sheet.WatermarkThreshold);
            view.ProcessedPng = EncodePng(crop);
        }
    }

    /// <summary>
    /// Converts the entered millimeter dimensions into meters-per-pixel for each view.
    /// Side uses length and height, front and rear use width and height, top uses width and length.
    /// </summary>
    public static void ApplyCalibration(BlueprintSheet sheet)
    {
        if (sheet.LengthMm <= 0 || sheet.WidthMm <= 0 || sheet.HeightMm <= 0)
            throw new InvalidOperationException("Enter Length, Width, and Height in millimeters before calibrating.");

        foreach (var view in sheet.Views)
        {
            if (view.Width < 2 || view.Height < 2)
                throw new InvalidOperationException($"{view.Kind} crop is too small to calibrate.");

            switch (view.Kind)
            {
                case BlueprintViewKind.Side:
                    view.MetersPerPixelU = (sheet.LengthMm / 1000.0) / view.Width;
                    view.MetersPerPixelV = (sheet.HeightMm / 1000.0) / view.Height;
                    break;
                case BlueprintViewKind.Top:
                    view.MetersPerPixelU = (sheet.LengthMm / 1000.0) / view.Width;
                    view.MetersPerPixelV = (sheet.WidthMm / 1000.0) / view.Height;
                    break;
                default:
                    view.MetersPerPixelU = (sheet.WidthMm / 1000.0) / view.Width;
                    view.MetersPerPixelV = (sheet.HeightMm / 1000.0) / view.Height;
                    break;
            }
        }

        var side = sheet.Find(BlueprintViewKind.Side);
        var front = sheet.Find(BlueprintViewKind.Front);
        var note = "Calibrated.";
        if (side != null && front != null && side.MetersPerPixelV > 0 && front.MetersPerPixelV > 0)
        {
            var sideMm = side.MetersPerPixelV * 1000.0;
            var frontMm = front.MetersPerPixelV * 1000.0;
            var diff = Math.Abs(sideMm - frontMm) / Math.Max(sideMm, frontMm) * 100.0;
            note = $"Side height {sideMm:0.00} mm/px, front height {frontMm:0.00} mm/px, difference {diff:0.0}%.";
            if (diff > 8)
                note += " The height scales disagree; check the crop bounds.";
        }
        if (sheet.WheelbaseMm > 0)
            note += $" Wheelbase {sheet.WheelbaseMm:0} mm is stored for the side overlay markers.";
        sheet.CalibrationNote = note;
    }

    public static void ClampCrop(BlueprintView view, int imageWidth, int imageHeight)
    {
        view.Width = Math.Max(2, view.Width);
        view.Height = Math.Max(2, view.Height);
        view.X = Math.Clamp(view.X, 0, Math.Max(0, imageWidth - 2));
        view.Y = Math.Clamp(view.Y, 0, Math.Max(0, imageHeight - 2));
        if (view.X + view.Width > imageWidth) view.Width = imageWidth - view.X;
        if (view.Y + view.Height > imageHeight) view.Height = imageHeight - view.Y;
        view.Width = Math.Max(2, view.Width);
        view.Height = Math.Max(2, view.Height);
    }

    private static void DetectQuadrants(Image<Rgba32> image, BlueprintSheet sheet)
    {
        var inkRows = new int[image.Height];
        var inkCols = new int[image.Width];
        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    if (!IsContent(row[x])) continue;
                    inkRows[y]++;
                    inkCols[x]++;
                }
            }
        });

        var splitY = FindGutter(inkRows, image.Height);
        var splitX = FindGutter(inkCols, image.Width);

        sheet.Views = new List<BlueprintView>
        {
            CropView(image, BlueprintViewKind.Side, 0, 0, splitX, splitY),
            CropView(image, BlueprintViewKind.Front, splitX, 0, image.Width - splitX, splitY),
            CropView(image, BlueprintViewKind.Top, 0, splitY, splitX, image.Height - splitY),
            CropView(image, BlueprintViewKind.Rear, splitX, splitY, image.Width - splitX, image.Height - splitY)
        };
    }

    private static BlueprintView CropView(Image<Rgba32> image, BlueprintViewKind kind, int x, int y, int w, int h)
    {
        var minX = x + w;
        var minY = y + h;
        var maxX = x;
        var maxY = y;
        var found = false;
        var x1 = Math.Min(image.Width, x + w);
        var y1 = Math.Min(image.Height, y + h);
        for (var py = y; py < y1; py++)
        {
            for (var px = x; px < x1; px++)
            {
                if (!IsContent(image[px, py])) continue;
                found = true;
                if (px < minX) minX = px;
                if (py < minY) minY = py;
                if (px > maxX) maxX = px;
                if (py > maxY) maxY = py;
            }
        }

        if (!found)
        {
            minX = x;
            minY = y;
            maxX = x1 - 1;
            maxY = y1 - 1;
        }

        const int pad = 6;
        minX = Math.Max(x, minX - pad);
        minY = Math.Max(y, minY - pad);
        maxX = Math.Min(x1 - 1, maxX + pad);
        maxY = Math.Min(y1 - 1, maxY + pad);

        return new BlueprintView
        {
            Kind = kind,
            X = minX,
            Y = minY,
            Width = Math.Max(2, maxX - minX + 1),
            Height = Math.Max(2, maxY - minY + 1)
        };
    }

    /// <summary>Finds the widest low-ink band in the middle of a projection, or the midpoint if none is clear.</summary>
    private static int FindGutter(int[] hist, int length)
    {
        var start = (int)(length * 0.28);
        var end = (int)(length * 0.72);
        var max = 1;
        for (var i = start; i < end; i++)
            if (hist[i] > max) max = hist[i];
        var threshold = Math.Max(2, (int)(max * 0.08));

        var bestStart = length / 2;
        var bestLen = 0;
        var i0 = start;
        while (i0 < end)
        {
            if (hist[i0] <= threshold)
            {
                var j = i0;
                while (j < end && hist[j] <= threshold) j++;
                if (j - i0 > bestLen)
                {
                    bestLen = j - i0;
                    bestStart = i0;
                }
                i0 = j;
            }
            else i0++;
        }

        if (bestLen < Math.Max(4, length / 80))
            return length / 2;
        return bestStart + bestLen / 2;
    }

    private static bool IsContent(Rgba32 p)
    {
        if (p.A < 16) return false;
        var r = p.R / 255f;
        var g = p.G / 255f;
        var b = p.B / 255f;
        var lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        var max = MathF.Max(r, MathF.Max(g, b));
        var min = MathF.Min(r, MathF.Min(g, b));
        var sat = max < 1e-4f ? 0f : (max - min) / max;
        // White paper and light gray dimension lines are not the vehicle silhouette.
        if (lum > 0.93f && sat < 0.14f) return false;
        return true;
    }

    private static void ApplyThreshold(Image<Rgba32> image, float threshold)
    {
        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var p = row[x];
                    var r = p.R / 255f;
                    var g = p.G / 255f;
                    var b = p.B / 255f;
                    var lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                    var max = MathF.Max(r, MathF.Max(g, b));
                    var min = MathF.Min(r, MathF.Min(g, b));
                    var sat = max < 1e-4f ? 0f : (max - min) / max;
                    if (lum >= threshold && sat < 0.18f)
                        row[x] = new Rgba32(p.R, p.G, p.B, 0);
                }
            }
        });
    }

    private static Image<Rgba32> LoadSource(BlueprintSheet sheet)
    {
        if (sheet.SourcePng.Length == 0)
            throw new InvalidOperationException("This blueprint has no source image.");
        return Image.Load<Rgba32>(sheet.SourcePng);
    }

    private static byte[] EncodePng(Image<Rgba32> image)
    {
        using var ms = new MemoryStream();
        image.SaveAsPng(ms);
        return ms.ToArray();
    }
}
