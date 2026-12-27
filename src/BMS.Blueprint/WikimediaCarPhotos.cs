// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Net.Http.Headers;
using System.Text.Json;

namespace BMS.Blueprint;

public sealed class WikimediaPhotoCandidate
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string Mime { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Angle { get; set; } = "";
}

/// <summary>
/// Finds clean exterior photos of one car model on Wikimedia Commons.
/// No API key is used. Callers apply a short timeout and fall back to the blueprint.
/// </summary>
public static class WikimediaCarPhotos
{
    public const int MinimumWidth = 640;
    private static readonly HttpClient Http = CreateClient();
    private static readonly string[] Reject =
    [
        "interior", "dashboard", "cabin", "seat", "badge", "logo", "emblem", "engine", "motor",
        "wheel", "rim", "tire", "tyre", "svg", "pdf", "icon", "diagram", "blueprint", "drawing",
        "sketch", "cutaway", "chassis"
    ];

    public static string BuildSearchUrl(string modelName, string angle)
    {
        var search = modelName.Trim() + " " + angle.Trim() + " car -interior -badge -logo -svg -pdf";
        return "https://commons.wikimedia.org/w/api.php?action=query&generator=search&gsrnamespace=6&gsrlimit=16&gsrsearch="
            + Uri.EscapeDataString(search)
            + "&prop=imageinfo&iiprop=url|mime|size&iiurlwidth=1280&format=json";
    }

    public static IReadOnlyList<WikimediaPhotoCandidate> SelectCandidates(string json, string angle)
    {
        var picked = new List<WikimediaPhotoCandidate>();
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        if (!doc.RootElement.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages))
            return picked;
        foreach (var page in pages.EnumerateObject())
        {
            var title = page.Value.TryGetProperty("title", out var titleEl) ? titleEl.GetString() ?? "" : "";
            if (!page.Value.TryGetProperty("imageinfo", out var infos) || infos.GetArrayLength() == 0) continue;
            var info = infos[0];
            var mime = info.TryGetProperty("mime", out var mimeEl) ? mimeEl.GetString() ?? "" : "";
            var width = info.TryGetProperty("thumbwidth", out var tw) ? tw.GetInt32() : info.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
            var height = info.TryGetProperty("thumbheight", out var th) ? th.GetInt32() : info.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
            var url = info.TryGetProperty("thumburl", out var thumb) ? thumb.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(url))
                url = info.TryGetProperty("url", out var full) ? full.GetString() ?? "" : "";
            var reason = RejectReason(title, mime, width, height, url);
            if (reason != null)
            {
                AppRunLogger.Write("reference candidate reject angle=" + angle + " title=" + title + " url=" + url + " reason=" + reason);
                continue;
            }
            AppRunLogger.Write("reference candidate accept angle=" + angle + " title=" + title + " url=" + url + " size=" + width + "x" + height);
            picked.Add(new WikimediaPhotoCandidate
            {
                Title = title,
                Url = url,
                Mime = mime,
                Width = width,
                Height = height,
                Angle = angle
            });
        }
        return picked
            .OrderByDescending(Score)
            .ThenByDescending(c => c.Width)
            .ToList();
    }

    public static bool Accept(string title, string mime, int width, int height, string url) =>
        RejectReason(title, mime, width, height, url) == null;

    public static string? RejectReason(string title, string mime, int width, int height, string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "empty url";
        if (mime is not ("image/jpeg" or "image/png" or "image/jpg")) return "mime " + mime;
        if (width < MinimumWidth) return "width " + width + " below " + MinimumWidth;
        if (height > 0 && width < height) return "portrait " + width + "x" + height;
        var hay = (title + " " + url).ToLowerInvariant();
        if (hay.EndsWith(".svg") || hay.Contains(".svg?") || hay.EndsWith(".pdf") || hay.Contains(".pdf?")) return "svg or pdf";
        var hit = Reject.FirstOrDefault(word => hay.Contains(word, StringComparison.Ordinal));
        return hit == null ? null : "reject word " + hit;
    }

    public static async Task<int> DownloadBestAnglesAsync(string modelName, string refsFolder, CancellationToken token)
    {
        Directory.CreateDirectory(refsFolder);
        var saved = 0;
        foreach (var angle in new[] { "front", "side", "rear" })
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var searchUrl = BuildSearchUrl(modelName, angle);
                var search = modelName.Trim() + " " + angle.Trim() + " car -interior -badge -logo -svg -pdf";
                AppRunLogger.Write("reference search query=" + search + " url=" + searchUrl);
                using var response = await Http.GetAsync(searchUrl, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    AppRunLogger.Write("reference search failed angle=" + angle + " status=" + (int)response.StatusCode);
                    continue;
                }
                var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                var best = SelectCandidates(json, angle).FirstOrDefault();
                if (best == null)
                {
                    AppRunLogger.Write("reference search angle=" + angle + " kept 0 candidates");
                    continue;
                }
                AppRunLogger.Write("reference download angle=" + angle + " url=" + best.Url);
                var ext = best.Mime.Contains("png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
                var dest = Path.Combine(refsFolder, angle + ext);
                using var image = await Http.GetAsync(best.Url, token).ConfigureAwait(false);
                if (!image.IsSuccessStatusCode)
                {
                    AppRunLogger.Write("reference download failed angle=" + angle + " status=" + (int)image.StatusCode);
                    continue;
                }
                var bytes = await image.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                if (bytes.Length < 8_000)
                {
                    AppRunLogger.Write("reference download too small angle=" + angle + " bytes=" + bytes.Length);
                    continue;
                }
                await File.WriteAllBytesAsync(dest, bytes, token).ConfigureAwait(false);
                AppRunLogger.Write("reference saved angle=" + angle + " path=" + dest + " bytes=" + bytes.Length);
                saved++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppRunLogger.WriteException("reference angle " + angle, ex);
                // One missing angle still leaves the other reference photos usable.
            }
        }
        return saved;
    }

    private static int Score(WikimediaPhotoCandidate candidate)
    {
        var title = candidate.Title.ToLowerInvariant();
        var score = candidate.Width >= 1000 ? 2 : 0;
        if (candidate.Width >= candidate.Height) score += 2;
        if (title.Contains(candidate.Angle, StringComparison.Ordinal)) score += 3;
        if (candidate.Angle == "front" && (title.Contains("front") || title.Contains("nose"))) score += 2;
        if (candidate.Angle == "side" && (title.Contains("side") || title.Contains("profile"))) score += 2;
        if (candidate.Angle == "rear" && (title.Contains("rear") || title.Contains("back"))) score += 2;
        return score;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(9) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BeamNGModStudio", "1.0"));
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(blueprint-reference; +https://commons.wikimedia.org)"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }
}
