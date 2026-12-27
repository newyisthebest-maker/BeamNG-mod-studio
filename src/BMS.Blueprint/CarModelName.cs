// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Text;
using System.Text.RegularExpressions;

namespace BMS.Blueprint;

/// <summary>
/// Reads the exact car model name from a blueprint filename or a caption banner.
/// Generic camera names are ignored so OCR can take over.
/// </summary>
public static class CarModelName
{
    private static readonly string[] Brands =
    [
        "BMW", "Alpina", "Subaru", "Infiniti", "Mercedes", "Mercedes-Benz", "Audi", "Porsche", "Toyota",
        "Honda", "Nissan", "Mazda", "Lexus", "Ford", "Chevrolet", "Chevy", "Dodge", "Jeep", "Volkswagen",
        "VW", "Hyundai", "Kia", "Volvo", "Jaguar", "Land Rover", "Mini", "Ferrari", "Lamborghini",
        "McLaren", "Bentley", "Rolls-Royce", "Tesla", "Genesis", "Acura", "Cadillac", "Buick", "GMC",
        "Chrysler", "Mitsubishi", "Suzuki", "Peugeot", "Renault", "Fiat", "Alfa Romeo", "Maserati",
        "Aston Martin", "Lotus", "Pagani", "Bugatti", "Koenigsegg", "Rivian", "Lucid", "Polestar"
    ];

    private static readonly HashSet<string> KeepUpper = new(StringComparer.OrdinalIgnoreCase)
    {
        "BMW", "CS", "GT", "GTS", "RS", "STI", "WRX", "AMG", "GTR", "SUV", "EV", "AWD", "QX60", "M3", "M4", "M5", "M8"
    };

    public static bool IsGenericFilename(string? pathOrName)
    {
        var stem = Path.GetFileNameWithoutExtension(pathOrName ?? "");
        if (string.IsNullOrWhiteSpace(stem)) return true;
        var compact = Regex.Replace(stem, @"[\s_\-]+", "", RegexOptions.CultureInvariant).ToLowerInvariant();
        if (compact.Length < 4) return true;
        if (Regex.IsMatch(compact, @"^(img|dsc|pxl|pic|image|photo|picture|download|blueprint|untitled|screenshot|scan|file|upload|whatsapp|capture)\d*$"))
            return true;
        if (Regex.IsMatch(stem, @"^(IMG|DSC|PXL|PIC)[_\-]?\d+", RegexOptions.IgnoreCase))
            return true;
        return false;
    }

    public static string? FromFilename(string? pathOrName)
    {
        if (IsGenericFilename(pathOrName)) return null;
        var stem = Path.GetFileNameWithoutExtension(pathOrName ?? "");
        var cleaned = Regex.Replace(stem, @"[_\-]+", " ");
        cleaned = Regex.Replace(cleaned, @"[()\[\]]", " ");
        cleaned = Regex.Replace(cleaned, @"\b(blueprint|orthographic|sheet|drawing|views?|4\s*view)\b", " ", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        if (cleaned.Length < 4 || !LooksLikeCarName(cleaned)) return null;
        return Pretty(cleaned);
    }

    public static string? FromCaption(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = text.Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? best = null;
        var bestScore = 0;
        foreach (var line in lines)
        {
            var cleaned = Regex.Replace(line, @"[|•·]+", " ");
            cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
            if (cleaned.Length < 5 || cleaned.Length > 80) continue;
            var score = Score(cleaned);
            if (score > bestScore)
            {
                bestScore = score;
                best = cleaned;
            }
        }
        if (best == null || bestScore < 3) return null;
        var pretty = Pretty(Regex.Replace(best, @"[()\[\]]", " "));
        return LooksLikeCarName(pretty) ? pretty : null;
    }

    public static string Pretty(string raw)
    {
        var tokens = Regex.Split(raw.Trim(), @"\s+").Where(t => t.Length > 0).ToArray();
        var built = new StringBuilder();
        foreach (var token in tokens)
        {
            if (built.Length > 0) built.Append(' ');
            built.Append(PrettyToken(token));
        }
        return built.ToString();
    }

    private static string PrettyToken(string token)
    {
        var bare = token.Trim(',', '.', ';', ':');
        if (bare.Equals("Mercedes-Benz", StringComparison.OrdinalIgnoreCase)) return "Mercedes-Benz";
        if (bare.Equals("Rolls-Royce", StringComparison.OrdinalIgnoreCase)) return "Rolls-Royce";
        if (KeepUpper.Contains(bare) || Brands.Any(b => b.Equals(bare, StringComparison.OrdinalIgnoreCase) && b == b.ToUpperInvariant()))
            return bare.ToUpperInvariant();
        var brand = Brands.FirstOrDefault(b => b.Equals(bare, StringComparison.OrdinalIgnoreCase));
        if (brand != null) return brand;
        if (Regex.IsMatch(bare, @"^[A-Za-z]{1,3}\d+[A-Za-z]*$") || Regex.IsMatch(bare, @"^\d{4}$"))
            return bare.ToUpperInvariant();
        if (bare.Length <= 3 && bare.All(char.IsLetter))
            return bare.ToUpperInvariant();
        return char.ToUpperInvariant(bare[0]) + bare[1..].ToLowerInvariant();
    }

    private static bool LooksLikeCarName(string text)
    {
        if (Brands.Any(brand => text.Contains(brand, StringComparison.OrdinalIgnoreCase))) return true;
        return Regex.IsMatch(text, @"\b(19|20)\d{2}\b") && text.Any(char.IsLetter);
    }

    private static int Score(string text)
    {
        var score = 0;
        if (Brands.Any(brand => text.Contains(brand, StringComparison.OrdinalIgnoreCase))) score += 4;
        if (Regex.IsMatch(text, @"\b(19|20)\d{2}\b")) score += 2;
        if (text.Any(char.IsLetter) && text.Any(char.IsDigit)) score += 1;
        if (text.Contains("blueprint", StringComparison.OrdinalIgnoreCase)) score -= 2;
        return score;
    }
}
