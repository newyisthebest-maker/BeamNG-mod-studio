// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BMS.Blueprint;

/// <summary>Dimensions measured from the blueprint photo itself. No typed numbers are required.</summary>
public sealed class AutoCalibration
{
    public double LengthMm { get; set; }
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double WheelbaseMm { get; set; }
    public double TrackWidthMm { get; set; }
    public bool FrontOnLeft { get; set; } = true;
    public string GuessedName { get; set; } = "";
    public string Note { get; set; } = "";
}

/// <summary>
/// Estimates real-world size from wheel circles and silhouette aspect ratios.
/// Passenger cars use a 655 mm tire. Tall SUV and truck silhouettes use 760 mm.
/// </summary>
public static class BlueprintAutoCalibrator
{
    public static AutoCalibration Calibrate(BlueprintSheet sheet)
    {
        var side = sheet.Find(BlueprintViewKind.Side) ?? throw new InvalidOperationException("Side view is missing.");
        var front = sheet.Find(BlueprintViewKind.Front);
        var top = sheet.Find(BlueprintViewKind.Top);
        var wheels = SilhouetteExtractor.DetectWheelPixels(side.ProcessedPng);
        int sideW;
        int sideH;
        int sideMinX;
        int sideMaxX;
        using (var sideImg = Image.Load<Rgba32>(side.ProcessedPng))
        {
            var mask = BlueprintMask.Build(sideImg);
            sideW = Math.Max(1, mask.SpanX);
            sideH = Math.Max(1, mask.SpanY);
            sideMinX = mask.MinX;
            sideMaxX = mask.MaxX;
        }
        var tall = sideH / (float)sideW > 0.36f;
        var tireMm = tall ? 760.0 : 655.0;

        double mmPerPx;
        double wheelbasePx;
        var frontOnLeft = true;
        if (wheels.Count >= 2)
        {
            wheels.Sort((a, b) => a.X.CompareTo(b.X));
            var left = wheels[0];
            var right = wheels[1];
            var diameterPx = Math.Max(8, (left.R + right.R));
            mmPerPx = tireMm / diameterPx;
            wheelbasePx = Math.Abs(right.X - left.X);
            var leftGap = left.X - sideMinX;
            var rightGap = sideMaxX - right.X;
            frontOnLeft = leftGap <= rightGap;
        }
        else
        {
            mmPerPx = (tall ? 1750.0 : 1480.0) / sideH;
            wheelbasePx = sideW * 0.58;
        }

        var length = Clamp(sideW * mmPerPx, 3600, 5500);
        var height = Clamp(sideH * mmPerPx, 1150, 1950);
        var width = 1800.0;
        if (front != null && front.ProcessedPng.Length > 0)
        {
            using var frontImg = Image.Load<Rgba32>(front.ProcessedPng);
            var frontMask = BlueprintMask.Build(frontImg);
            var frontH = Math.Max(1, frontMask.SpanY);
            var frontW = Math.Max(1, frontMask.SpanX);
            width = frontW * (height / frontH);
        }
        else if (top != null && top.ProcessedPng.Length > 0)
        {
            using var topImg = Image.Load<Rgba32>(top.ProcessedPng);
            var topMask = BlueprintMask.Build(topImg);
            var topL = Math.Max(1, topMask.SpanX);
            var topW = Math.Max(1, topMask.SpanY);
            width = topW * (length / topL);
        }

        width = Clamp(width, 1650, 2100);
        var wheelbase = Clamp(wheelbasePx * mmPerPx, length * 0.48, length * 0.72);
        var track = Clamp(width * 0.86, 1400, 1800);

        return new AutoCalibration
        {
            LengthMm = Math.Round(length),
            WidthMm = Math.Round(width),
            HeightMm = Math.Round(height),
            WheelbaseMm = Math.Round(wheelbase),
            TrackWidthMm = Math.Round(track),
            FrontOnLeft = frontOnLeft,
            GuessedName = GuessName(sheet.SourceFileName),
            Note = wheels.Count >= 2
                ? $"Scaled from the detected wheels using a {tireMm:0} mm tire."
                : "Wheel circles were faint, so the silhouette was scaled from a typical car height."
        };
    }

    public static string GuessName(string? fileName)
    {
        var raw = Path.GetFileNameWithoutExtension(fileName ?? "");
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var cleaned = raw.Replace('_', ' ').Replace('-', ' ').Replace('.', ' ');
        var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "blueprint", "blueprints", "sheet", "ortho", "orthographic", "views", "view",
            "4view", "fourview", "side", "front", "top", "rear", "drawing", "plan", "car"
        };
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !drop.Contains(w) && w.Length > 1)
            .ToArray();
        return words.Length == 0 ? "" : string.Join(" ", words);
    }

    private static double Clamp(double value, double min, double max) => Math.Clamp(value, min, max);

    internal static InkBox InkBounds(Image<Rgba32> image)
    {
        var box = new InkBox { MinX = image.Width, MinY = image.Height, MaxX = 0, MaxY = 0 };
        var found = false;
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
        {
            var p = image[x, y];
            if (p.A < 24) continue;
            var lum = (0.2126f * p.R + 0.7152f * p.G + 0.0722f * p.B) / 255f;
            if (lum >= 0.92f) continue;
            found = true;
            if (x < box.MinX) box.MinX = x;
            if (y < box.MinY) box.MinY = y;
            if (x > box.MaxX) box.MaxX = x;
            if (y > box.MaxY) box.MaxY = y;
        }
        if (!found)
            return new InkBox { MinX = 0, MinY = 0, MaxX = image.Width - 1, MaxY = image.Height - 1 };
        return box;
    }

    internal struct InkBox
    {
        public int MinX, MinY, MaxX, MaxY;
    }
}
