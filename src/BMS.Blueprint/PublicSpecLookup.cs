// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BMS.Blueprint;

public enum PublicSpecSource
{
    UserEntered,
    Estimated,
    VerifiedPublic
}

public sealed class PublicSpecField
{
    public string Value { get; set; } = "";
    public PublicSpecSource Source { get; set; } = PublicSpecSource.UserEntered;
    public string Note { get; set; } = "";
}

public sealed class PublicPhoto
{
    public string Title { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public byte[] ImageBytes { get; set; } = Array.Empty<byte>();
}

public sealed class PublicLookupResult
{
    public bool Online { get; set; }
    public string Message { get; set; } = "";
    public string PageTitle { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public Dictionary<string, PublicSpecField> Fields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<PublicPhoto> Photos { get; set; } = new();
}

/// <summary>
/// Reads public Wikipedia and Wikimedia Commons pages. No API key is used.
/// A field is marked Verified only when the public page actually contained that fact.
/// </summary>
public static class PublicSpecLookup
{
    private static readonly HttpClient Http = CreateClient();

    public static async Task<PublicLookupResult> LookupAsync(string modelName, CancellationToken cancel = default)
    {
        var result = new PublicLookupResult();
        if (string.IsNullOrWhiteSpace(modelName))
        {
            result.Message = "Enter a car model name before looking up public specs.";
            return result;
        }

        try
        {
            var picked = await ResolveBestPageAsync(modelName.Trim(), cancel).ConfigureAwait(false);
            if (picked == null)
            {
                result.Message = "No public Wikipedia page matched that model name. You can still enter the dimensions yourself.";
                return result;
            }

            result.Online = true;
            result.PageTitle = picked.Value.Title;
            result.PageUrl = "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(picked.Value.Title.Replace(' ', '_'));
            ParseInfobox(picked.Value.Wikitext, result);
            if (!HasDimensions(result))
                await FillRelatedDimensionsAsync(modelName.Trim(), picked.Value.Title, result, cancel).ConfigureAwait(false);
            await FetchInteriorPhotosAsync(picked.Value.Title, result, cancel).ConfigureAwait(false);
            if (result.Photos.Count == 0 && !string.Equals(picked.Value.Title, modelName.Trim(), StringComparison.OrdinalIgnoreCase))
                await FetchInteriorPhotosAsync(modelName.Trim(), result, cancel).ConfigureAwait(false);

            var estimated = result.Fields.Values.Any(f => f.Source == PublicSpecSource.Estimated);
            result.Message = result.Fields.Count == 0
                ? $"Opened the public page \"{result.PageTitle}\", but no dimension or layout fields could be read. Enter the missing values yourself."
                : $"Read {result.Fields.Count} public field(s) from \"{result.PageTitle}\"." + (estimated ? " Some missing dimensions were estimated from a related public page." : " Unlisted values stay blank until you enter them.");
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            result.Online = false;
            result.Message = "Public lookup is offline or unreachable. Enter the specs yourself. " + ex.Message;
            return result;
        }
    }

    private static async Task<(string Title, string Wikitext)?> ResolveBestPageAsync(string query, CancellationToken cancel)
    {
        var titles = new List<string>();
        await AddTitleAsync(titles, await TrySummaryTitleAsync(query, cancel).ConfigureAwait(false));
        foreach (var title in await SearchTitlesAsync(query, cancel).ConfigureAwait(false))
            await AddTitleAsync(titles, title);

        var stripped = Regex.Replace(query, @"^\s*(19|20)\d{2}\s+", "");
        if (!stripped.Equals(query, StringComparison.OrdinalIgnoreCase))
        {
            await AddTitleAsync(titles, await TrySummaryTitleAsync(stripped, cancel).ConfigureAwait(false));
            foreach (var title in await SearchTitlesAsync(stripped, cancel).ConfigureAwait(false))
                await AddTitleAsync(titles, title);
        }

        (string Title, string Wikitext)? best = null;
        var bestScore = -1;
        foreach (var title in titles.Take(8))
        {
            var wikitext = await FetchWikitextAsync(title, cancel).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(wikitext)) continue;
            var probe = new PublicLookupResult();
            ParseInfobox(wikitext, probe);
            var score = probe.Fields.Count + DimensionCount(probe) * 8 + TitleScore(query, title);
            if (score > bestScore)
            {
                bestScore = score;
                best = (title, wikitext);
            }
        }
        return best;
    }

    private static async Task FillRelatedDimensionsAsync(string query, string currentTitle, PublicLookupResult result, CancellationToken cancel)
    {
        foreach (var title in await SearchTitlesAsync(query, cancel).ConfigureAwait(false))
        {
            if (title.Equals(currentTitle, StringComparison.OrdinalIgnoreCase)) continue;
            var wikitext = await FetchWikitextAsync(title, cancel).ConfigureAwait(false);
            var probe = new PublicLookupResult();
            ParseInfobox(wikitext, probe);
            if (!HasDimensions(probe)) continue;
            foreach (var key in new[] { "LengthMm", "WidthMm", "HeightMm", "WheelbaseMm", "TrackWidthMm", "CurbWeightKg", "Horsepower" })
            {
                if (result.Fields.ContainsKey(key) || !probe.Fields.TryGetValue(key, out var field)) continue;
                result.Fields[key] = new PublicSpecField
                {
                    Value = field.Value,
                    Source = PublicSpecSource.Estimated,
                    Note = "Estimated from the related public page \"" + title + "\" because \"" + currentTitle + "\" did not list this value."
                };
            }
            if (HasDimensions(result)) return;
        }
    }

    private static bool HasDimensions(PublicLookupResult result) =>
        result.Fields.ContainsKey("LengthMm") && result.Fields.ContainsKey("WidthMm") && result.Fields.ContainsKey("HeightMm");

    private static int DimensionCount(PublicLookupResult result)
    {
        var n = 0;
        foreach (var key in new[] { "LengthMm", "WidthMm", "HeightMm", "WheelbaseMm" })
            if (result.Fields.ContainsKey(key)) n++;
        return n;
    }

    private static int TitleScore(string query, string title)
    {
        var q = query.ToLowerInvariant();
        var t = title.ToLowerInvariant();
        var score = 0;
        foreach (var token in Regex.Split(q, @"[^a-z0-9]+"))
        {
            if (token.Length < 3 || token is "the" or "and") continue;
            if (t.Contains(token)) score += 2;
        }
        if (t.Contains("sti") && q.Contains("sti")) score += 3;
        return score;
    }

    private static Task AddTitleAsync(List<string> titles, string? title)
    {
        if (!string.IsNullOrWhiteSpace(title) && !titles.Contains(title, StringComparer.OrdinalIgnoreCase))
            titles.Add(title);
        return Task.CompletedTask;
    }

    private static async Task<string?> TrySummaryTitleAsync(string query, CancellationToken cancel)
    {
        var summaryUrl = "https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(query.Replace(' ', '_'));
        using var response = await Http.GetAsync(summaryUrl, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("type", out var type) && type.GetString() == "disambiguation")
            return null;
        if (doc.RootElement.TryGetProperty("title", out var title) && title.GetString() is { Length: > 0 } text)
            return text;
        return null;
    }

    private static async Task<List<string>> SearchTitlesAsync(string query, CancellationToken cancel)
    {
        var titles = new List<string>();
        var open = "https://en.wikipedia.org/w/api.php?action=opensearch&limit=5&namespace=0&format=json&search=" + Uri.EscapeDataString(query);
        using (var searchResponse = await Http.GetAsync(open, cancel).ConfigureAwait(false))
        {
            if (searchResponse.IsSuccessStatusCode)
            {
                await using var searchStream = await searchResponse.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                using var searchDoc = await JsonDocument.ParseAsync(searchStream, cancellationToken: cancel).ConfigureAwait(false);
                if (searchDoc.RootElement.ValueKind == JsonValueKind.Array && searchDoc.RootElement.GetArrayLength() > 1)
                {
                    foreach (var item in searchDoc.RootElement[1].EnumerateArray())
                    {
                        var title = item.GetString();
                        if (!string.IsNullOrWhiteSpace(title)) titles.Add(title);
                    }
                }
            }
        }

        var search = "https://en.wikipedia.org/w/api.php?action=query&list=search&srlimit=5&format=json&srsearch=" + Uri.EscapeDataString(query);
        using var response = await Http.GetAsync(search, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return titles;
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("search", out var hits))
            return titles;
        foreach (var hit in hits.EnumerateArray())
        {
            var title = hit.TryGetProperty("title", out var t) ? t.GetString() : null;
            if (!string.IsNullOrWhiteSpace(title) && !titles.Contains(title, StringComparer.OrdinalIgnoreCase))
                titles.Add(title);
        }
        return titles;
    }

    private static async Task<string> FetchWikitextAsync(string title, CancellationToken cancel)
    {
        var url = "https://en.wikipedia.org/w/api.php?action=query&redirects=1&prop=revisions&rvprop=content&rvslots=main&format=json&titles=" + Uri.EscapeDataString(title);
        using var response = await Http.GetAsync(url, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages))
            return "";
        foreach (var page in pages.EnumerateObject())
        {
            if (!page.Value.TryGetProperty("revisions", out var revisions) || revisions.GetArrayLength() == 0)
                continue;
            var rev = revisions[0];
            if (rev.TryGetProperty("slots", out var slots) && slots.TryGetProperty("main", out var main) && main.TryGetProperty("*", out var star))
                return star.GetString() ?? "";
            if (rev.TryGetProperty("*", out var legacy))
                return legacy.GetString() ?? "";
        }
        return "";
    }

    private static void ParseInfobox(string wikitext, PublicLookupResult result)
    {
        if (string.IsNullOrWhiteSpace(wikitext)) return;
        TryDimension(wikitext, result, "length", "LengthMm");
        TryDimension(wikitext, result, "width", "WidthMm");
        TryDimension(wikitext, result, "height", "HeightMm");
        TryDimension(wikitext, result, "wheelbase", "WheelbaseMm");
        TryDimension(wikitext, result, "track", "TrackWidthMm");
        if (!result.Fields.ContainsKey("TrackWidthMm"))
            TryDimension(wikitext, result, "front_track", "TrackWidthMm");
        if (!result.Fields.ContainsKey("TrackWidthMm"))
            TryDimension(wikitext, result, "rear_track", "TrackWidthMm");

        var layout = InfoboxValue(wikitext, "layout") ?? InfoboxValue(wikitext, "drive");
        if (!string.IsNullOrWhiteSpace(layout))
        {
            var drive = MapDrivetrain(layout);
            if (drive != null)
                Verified(result, "Drivetrain", drive, layout);
            var engine = MapEngine(layout + " " + (InfoboxValue(wikitext, "engine") ?? ""));
            if (engine != null)
                Verified(result, "EngineLayout", engine, layout);
        }
        else
        {
            var engineOnly = InfoboxValue(wikitext, "engine");
            var engine = MapEngine(engineOnly ?? "");
            if (engine != null)
                Verified(result, "EngineLayout", engine, engineOnly!);
        }

        var transmission = InfoboxValue(wikitext, "transmission");
        var mappedTrans = MapTransmission(transmission ?? "");
        if (mappedTrans != null)
            Verified(result, "Transmission", mappedTrans, transmission!);

        var body = InfoboxValue(wikitext, "body_style") ?? InfoboxValue(wikitext, "class");
        if (!string.IsNullOrWhiteSpace(body))
            Verified(result, "BodyStyle", CleanWiki(body), body);

        var seats = InfoboxValue(wikitext, "seating_capacity") ?? InfoboxValue(wikitext, "capacity");
        if (!string.IsNullOrWhiteSpace(seats))
            Verified(result, "Seating", CleanWiki(seats), seats);

        var weight = InfoboxValue(wikitext, "weight") ?? InfoboxValue(wikitext, "curb_weight");
        if (TryMassKg(weight, out var kg))
            Verified(result, "CurbWeightKg", kg.ToString("0", CultureInfo.InvariantCulture), weight!);

        var power = InfoboxValue(wikitext, "power") ?? InfoboxValue(wikitext, "powerout");
        if (TryHorsepower(power, out var hp))
            Verified(result, "Horsepower", hp.ToString("0", CultureInfo.InvariantCulture), power!);
    }

    private static async Task FetchInteriorPhotosAsync(string title, PublicLookupResult result, CancellationToken cancel)
    {
        var queries = new[]
        {
            title + " interior",
            title + " cabin",
            title + " dashboard"
        };
        foreach (var query in queries)
        {
            if (result.Photos.Count >= 3) break;
            var url = "https://commons.wikimedia.org/w/api.php?action=query&generator=search&gsrnamespace=6&gsrlimit=4&prop=imageinfo&iiprop=url|mime&iiurlwidth=800&format=json&gsrsearch="
                + Uri.EscapeDataString(query);
            using var response = await Http.GetAsync(url, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) continue;
            await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages))
                continue;
            foreach (var page in pages.EnumerateObject())
            {
                if (result.Photos.Count >= 3) break;
                if (!page.Value.TryGetProperty("imageinfo", out var info) || info.GetArrayLength() == 0) continue;
                var first = info[0];
                var mime = first.TryGetProperty("mime", out var mimeEl) ? mimeEl.GetString() ?? "" : "";
                if (mime is not ("image/jpeg" or "image/png")) continue;
                var imageUrl = first.TryGetProperty("thumburl", out var thumbEl) ? thumbEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(imageUrl))
                    imageUrl = first.TryGetProperty("url", out var urlEl) ? urlEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(imageUrl)) continue;
                if (result.Photos.Any(p => p.SourceUrl == imageUrl)) continue;
                try
                {
                    var bytes = await Http.GetByteArrayAsync(imageUrl, cancel).ConfigureAwait(false);
                    if (bytes.Length < 32 || bytes.Length > 8_000_000) continue;
                    result.Photos.Add(new PublicPhoto
                    {
                        Title = page.Value.TryGetProperty("title", out var t) ? t.GetString() ?? query : query,
                        SourceUrl = imageUrl,
                        ImageBytes = bytes
                    });
                }
                catch (HttpRequestException)
                {
                    // Skip a single photo and keep the rest of the lookup.
                }
            }
        }
    }

    private static void TryDimension(string wikitext, PublicLookupResult result, string key, string field)
    {
        var raw = InfoboxValue(wikitext, key);
        if (TryLengthMm(raw, out var mm))
            Verified(result, field, mm.ToString("0", CultureInfo.InvariantCulture), raw!);
    }

    private static void Verified(PublicLookupResult result, string key, string value, string note)
    {
        result.Fields[key] = new PublicSpecField
        {
            Value = value,
            Source = PublicSpecSource.VerifiedPublic,
            Note = "Verified (Public Source): " + CleanWiki(note)
        };
    }

    private static string? InfoboxValue(string wikitext, string key)
    {
        var match = Regex.Match(wikitext, @"\|\s*" + Regex.Escape(key) + @"\s*=\s*", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var start = match.Index + match.Length;
        var end = wikitext.Length;
        var next = Regex.Match(wikitext[start..], @"\n\s*\|\s*[a-z0-9_]+\s*=", RegexOptions.IgnoreCase);
        if (next.Success) end = start + next.Index;
        var close = wikitext.IndexOf("\n}}", start, StringComparison.Ordinal);
        if (close >= 0 && close < end) end = close;
        var value = wikitext[start..end].Trim();
        return value.Length == 0 ? null : value;
    }

    public static bool TryLengthMm(string? raw, out double mm)
    {
        mm = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (TryTemplateQuantity(raw, out var value, out var unit) || TryPlainQuantity(raw, out value, out unit))
        {
            mm = unit switch
            {
                "cm" => value * 10.0,
                "m" => value * 1000.0,
                "in" or "inch" or "inches" => value * 25.4,
                _ => value >= 20 ? value : value * 1000.0
            };
            return mm is > 500 and < 20000;
        }
        return false;
    }

    private static bool TryPlainQuantity(string raw, out double value, out string unit)
    {
        value = 0;
        unit = "";
        var text = CleanWiki(raw).ToLowerInvariant().Replace(",", "");
        var match = Regex.Match(text, @"(\d+(?:\.\d+)?)\s*(mm|cm|m|in|inch|inches|kg|lb|lbs|hp|ps|kw|bhp)?");
        if (!match.Success) return false;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return false;
        unit = match.Groups[2].Value;
        return true;
    }

    private static bool TryTemplateQuantity(string raw, out double value, out string unit)
    {
        value = 0;
        unit = "";
        var match = Regex.Match(raw, @"\{\{\s*(?:cvt|convert)\s*\|([^{}]+)\}\}", RegexOptions.IgnoreCase);
        if (!match.Success) return false;
        var parts = match.Groups[1].Value.Split('|');
        var numbers = new List<double>();
        foreach (var part in parts)
        {
            var token = part.Trim();
            if (token.Length == 0 || token.Contains('=')) continue;
            if (token is "-" or "–" or "to") continue;
            var range = Regex.Match(token.Replace(",", ""), @"^(\d+(?:\.\d+)?)(?:\s*[-–]\s*(\d+(?:\.\d+)?))?$");
            if (range.Success && unit.Length == 0)
            {
                if (double.TryParse(range.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                    numbers.Add(n);
                continue;
            }
            if (numbers.Count > 0 && unit.Length == 0 && Regex.IsMatch(token, @"^(mm|cm|m|in|inch|inches|kg|lb|lbs|hp|ps|kw|bhp)$", RegexOptions.IgnoreCase))
            {
                unit = token.ToLowerInvariant();
                break;
            }
            if (unit.Length > 0) break;
        }
        if (numbers.Count == 0) return false;
        value = numbers[0];
        return true;
    }

    private static bool TryMassKg(string? raw, out double kg)
    {
        kg = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!TryTemplateQuantity(raw, out var value, out var unit) && !TryPlainQuantity(raw, out value, out unit))
            return false;
        kg = unit is "lb" or "lbs" ? value * 0.453592 : value;
        return kg is > 200 and < 8000;
    }

    private static bool TryHorsepower(string? raw, out double hp)
    {
        hp = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!TryTemplateQuantity(raw, out var value, out var unit) && !TryPlainQuantity(raw, out value, out unit))
            return false;
        hp = unit switch
        {
            "kw" => value * 1.341,
            "ps" => value * 0.9863,
            _ => value
        };
        return hp is > 20 and < 2000;
    }

    private static string? MapDrivetrain(string text)
    {
        var t = text.ToLowerInvariant();
        if (t.Contains("all-wheel") || t.Contains("all wheel") || t.Contains("awd") || t.Contains("4wd") || t.Contains("four-wheel"))
            return "AWD";
        if (t.Contains("front-wheel") || t.Contains("fwd") || t.Contains("front wheel"))
            return "FWD";
        if (t.Contains("rear-wheel") || t.Contains("rwd") || t.Contains("rear wheel"))
            return "RWD";
        return null;
    }

    private static string? MapEngine(string text)
    {
        var t = text.ToLowerInvariant();
        if (t.Contains("electric")) return "Electric";
        if (t.Contains("rotary") || t.Contains("wankel")) return "Rotary";
        if (t.Contains("v10") || t.Contains("v-10")) return "V10";
        if (t.Contains("v8") || t.Contains("v-8")) return "V8";
        if (t.Contains("v6") || t.Contains("v-6")) return "V6";
        if (t.Contains("boxer") || t.Contains("flat-4") || t.Contains("flat 4") || t.Contains("h4")) return "Boxer-4 Turbo";
        if (t.Contains("inline-4") || t.Contains("inline 4") || t.Contains("i4") || t.Contains("straight-4") || t.Contains("four-cylinder"))
            return "Inline-4";
        return null;
    }

    private static string? MapTransmission(string text)
    {
        var t = text.ToLowerInvariant();
        if (t.Contains("dual") || t.Contains("dct") || t.Contains("dsg")) return "DCT";
        if (t.Contains("manual")) return "Manual";
        if (t.Contains("automatic") || t.Contains("auto")) return "Automatic";
        return null;
    }

    private static string CleanWiki(string text)
    {
        var cleaned = Regex.Replace(text, @"\{\{[^{}]*\}\}", " ");
        cleaned = Regex.Replace(cleaned, @"\[\[(?:[^|\]]*\|)?([^\]]+)\]\]", "$1");
        cleaned = Regex.Replace(cleaned, @"<[^>]+>", " ");
        cleaned = cleaned.Replace("'''", "").Replace("''", "");
        return Regex.Replace(cleaned, @"\s+", " ").Trim();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(14) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BeamNGModStudio", "1.0"));
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(local desktop; public read-only lookup)"));
        return client;
    }
}
