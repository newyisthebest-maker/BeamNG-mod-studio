// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Threading;

namespace BMS.Geometry;

public sealed class DownloadProgress
{
    public string Line { get; set; } = "";
    public int Percent { get; set; } = -1;
    public double MegabytesPerSecond { get; set; }
    public long ReceivedBytes { get; set; }
    public long TotalBytes { get; set; }
}

public readonly record struct ByteRange(long Start, long End)
{
    public long Length => End - Start + 1;
}

/// <summary>
/// Multi-connection HTTP downloader. Large files use 8 Range streams and resume from .part files.
/// </summary>
public static class ParallelHttpDownloader
{
    public const int ConnectionCount = 8;
    public const int ParallelThresholdBytes = 4 * 1024 * 1024;
    public const int BufferSize = 1024 * 1024;
    public const int MaxConnectionsPerServer = 16;

    private static readonly HttpClient Http = CreateClient();

    public static IReadOnlyList<ByteRange> SplitRanges(long totalBytes, int connections = ConnectionCount)
    {
        if (totalBytes <= 0) return Array.Empty<ByteRange>();
        connections = Math.Clamp(connections, 1, ConnectionCount);
        if (totalBytes < connections) connections = 1;
        var ranges = new List<ByteRange>(connections);
        var baseSize = totalBytes / connections;
        var remainder = totalBytes % connections;
        long start = 0;
        for (var i = 0; i < connections; i++)
        {
            var length = baseSize + (i < remainder ? 1 : 0);
            var end = start + length - 1;
            ranges.Add(new ByteRange(start, end));
            start = end + 1;
        }
        return ranges;
    }

    public static void Reassemble(string dest, IReadOnlyList<string> parts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var temp = dest + ".assembling";
        using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
        {
            foreach (var part in parts)
            {
                using var input = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
                input.CopyTo(output, BufferSize);
            }
        }
        if (File.Exists(dest)) File.Delete(dest);
        File.Move(temp, dest);
    }

    public static bool FileLooksComplete(string path, long minBytes = 1) =>
        File.Exists(path) && new FileInfo(path).Length >= minBytes;

    public static async Task DownloadAsync(
        string url,
        string dest,
        IProgress<DownloadProgress>? progress,
        CancellationToken token,
        string label,
        long minBytes = 1)
    {
        await DownloadAsync([url], dest, progress, token, label, minBytes);
    }

    public static async Task DownloadAsync(
        IReadOnlyList<string> urls,
        string dest,
        IProgress<DownloadProgress>? progress,
        CancellationToken token,
        string label,
        long minBytes = 1)
    {
        if (urls.Count == 0)
            throw new InvalidOperationException(label + " failed: no download URL was provided.");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if (FileLooksComplete(dest, minBytes))
        {
            Report(progress, 100, 0, label + " already downloaded.");
            return;
        }
        if (File.Exists(dest))
            TryDelete(dest);

        Exception? last = null;
        foreach (var url in urls)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await DownloadOneAsync(url, dest, progress, token, label);
                if (!FileLooksComplete(dest, minBytes))
                    throw new InvalidOperationException(label + " finished, but the file is incomplete.");
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                TryDelete(dest);
                Report(progress, -1, 0, label + " mirror failed, trying the next source...");
            }
        }

        throw new InvalidOperationException(label + " failed. " + (last?.Message ?? "No mirror responded."));
    }

    public static async Task<string> PickFastestUrlAsync(IReadOnlyList<string> urls, CancellationToken token)
    {
        var probes = urls.Select(url => ProbeAsync(url, token)).ToArray();
        var results = await Task.WhenAll(probes);
        var best = results.Where(r => r.Ok).OrderBy(r => r.Milliseconds).FirstOrDefault();
        return best.Ok ? best.Url : urls[0];
    }

    private static async Task DownloadOneAsync(
        string url,
        string dest,
        IProgress<DownloadProgress>? progress,
        CancellationToken token,
        string label)
    {
        var probe = await ProbeAsync(url, token);
        if (!probe.Ok)
            throw new InvalidOperationException(label + " failed: HTTP " + probe.Status + " from " + url);

        if (probe.AcceptRanges && probe.Length > ParallelThresholdBytes)
            await DownloadParallelAsync(url, dest, probe.Length, progress, token, label);
        else
            await DownloadSingleAsync(url, dest, probe.Length, progress, token, label);
    }

    private static async Task DownloadParallelAsync(
        string url,
        string dest,
        long total,
        IProgress<DownloadProgress>? progress,
        CancellationToken token,
        string label)
    {
        var partDir = dest + ".parts";
        Directory.CreateDirectory(partDir);
        var ranges = SplitRanges(total, ConnectionCount);
        var partPaths = ranges.Select((_, i) => Path.Combine(partDir, i.ToString("00") + ".part")).ToArray();
        var meter = new SpeedMeter();
        long received = 0;
        for (var i = 0; i < partPaths.Length; i++)
        {
            if (File.Exists(partPaths[i]))
                received += Math.Min(new FileInfo(partPaths[i]).Length, ranges[i].Length);
        }

        using var gate = new SemaphoreSlim(ConnectionCount);
        var tasks = ranges.Select(async (range, index) =>
        {
            await gate.WaitAsync(token);
            try
            {
                await DownloadChunkAsync(url, partPaths[index], range, token, added =>
                {
                    var now = Interlocked.Add(ref received, added);
                    meter.Add(added);
                    ReportProgress(progress, label, now, total, meter.MegabytesPerSecond);
                });
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);

        for (var i = 0; i < ranges.Count; i++)
        {
            var length = File.Exists(partPaths[i]) ? new FileInfo(partPaths[i]).Length : 0;
            if (length != ranges[i].Length)
                throw new InvalidOperationException(label + " chunk " + i + " is incomplete.");
        }

        Reassemble(dest, partPaths);
        TryDeleteDir(partDir);
        Report(progress, 100, meter.MegabytesPerSecond, FormatLine(label, 100, meter.MegabytesPerSecond));
    }

    private static async Task DownloadChunkAsync(
        string url,
        string partPath,
        ByteRange range,
        CancellationToken token,
        Action<long> onBytes)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
                if (existing > range.Length)
                {
                    File.Delete(partPath);
                    existing = 0;
                }
                if (existing == range.Length) return;

                var start = range.Start + existing;
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Range = new RangeHeaderValue(start, range.End);
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                if (response.StatusCode != HttpStatusCode.PartialContent && response.StatusCode != HttpStatusCode.OK)
                    throw new InvalidOperationException("Range request failed with HTTP " + (int)response.StatusCode);
                if (response.StatusCode == HttpStatusCode.OK && start != range.Start)
                    throw new InvalidOperationException("Server ignored the Range request during resume.");

                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = new FileStream(partPath, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize);
                var buffer = new byte[BufferSize];
                int n;
                while ((n = await input.ReadAsync(buffer, token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), token);
                    onBytes(n);
                }

                var written = new FileInfo(partPath).Length;
                if (written != range.Length)
                    throw new InvalidOperationException("Chunk ended early.");
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                await Task.Delay(250 * attempt, token);
            }
        }

        throw new InvalidOperationException("Chunk download failed after retries. " + last?.Message);
    }

    private static async Task DownloadSingleAsync(
        string url,
        string dest,
        long total,
        IProgress<DownloadProgress>? progress,
        CancellationToken token,
        string label)
    {
        var partial = dest + ".part";
        var existing = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        if (total > 0 && existing > total)
        {
            File.Delete(partial);
            existing = 0;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0)
            request.Headers.Range = new RangeHeaderValue(existing, null);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (existing > 0 && response.StatusCode == HttpStatusCode.OK)
        {
            existing = 0;
            TryDelete(partial);
        }
        else if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(label + " failed: HTTP " + (int)response.StatusCode + " from " + url);
        }

        if (total <= 0)
            total = (response.Content.Headers.ContentLength ?? 0) + existing;

        var meter = new SpeedMeter();
        long received = existing;
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(partial, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize);
        var buffer = new byte[BufferSize];
        int n;
        while ((n = await input.ReadAsync(buffer, token)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, n), token);
            received += n;
            meter.Add(n);
            ReportProgress(progress, label, received, total, meter.MegabytesPerSecond);
        }

        await output.FlushAsync(token);
        output.Close();
        if (File.Exists(dest)) File.Delete(dest);
        File.Move(partial, dest);
        Report(progress, 100, meter.MegabytesPerSecond, FormatLine(label, 100, meter.MegabytesPerSecond));
    }

    private static async Task<ProbeResult> ProbeAsync(string url, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var status = (int)response.StatusCode;
            if (status is not (200 or 206))
                return new ProbeResult(url, false, false, 0, status, clock.ElapsedMilliseconds);

            var accept = response.StatusCode == HttpStatusCode.PartialContent
                || string.Equals(response.Headers.AcceptRanges.ToString(), "bytes", StringComparison.OrdinalIgnoreCase)
                || response.Headers.AcceptRanges.Contains("bytes");
            long length = 0;
            if (response.Content.Headers.ContentRange?.Length is long rangeLength)
                length = rangeLength;
            else if (response.Content.Headers.ContentLength is long contentLength)
                length = response.StatusCode == HttpStatusCode.PartialContent ? contentLength : contentLength;

            if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.Length is long full)
                length = full;
            else if (response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentLength is long fullOk)
                length = fullOk;

            return new ProbeResult(url, true, accept && response.StatusCode == HttpStatusCode.PartialContent, length, status, clock.ElapsedMilliseconds);
        }
        catch
        {
            return new ProbeResult(url, false, false, 0, 0, clock.ElapsedMilliseconds);
        }
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            MaxConnectionsPerServer = MaxConnectionsPerServer,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = true
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BeamNGModStudio/1.0 (Windows; parallel-download)");
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        return client;
    }

    private static void ReportProgress(IProgress<DownloadProgress>? progress, string label, long received, long total, double mbps)
    {
        var pct = total > 0 ? (int)Math.Clamp(received * 100 / total, 0, 99) : -1;
        Report(progress, pct, mbps, FormatLine(label, pct, mbps), received, total);
    }

    public static string FormatLine(string label, int percent, double mbps)
    {
        var speed = mbps > 0.05 ? " (" + mbps.ToString("0.0") + " MB/s)" : "";
        if (percent >= 0)
            return label.TrimEnd('.') + "... " + percent + "%" + speed;
        return label + speed;
    }

    public static string FormatWeightLine(string label, long received, long total, double mbps)
    {
        var got = received / 1_000_000_000.0;
        var all = Math.Max(total, received) / 1_000_000_000.0;
        var speed = mbps > 0.05 ? " · " + mbps.ToString("0.0") + " MB/s" : "";
        return label.TrimEnd('.') + " (" + got.ToString("0.0") + " / " + all.ToString("0.0") + " GB" + speed + ")";
    }

    private static void Report(IProgress<DownloadProgress>? progress, int percent, double mbps, string line, long received = 0, long total = 0) =>
        progress?.Report(new DownloadProgress
        {
            Percent = percent,
            MegabytesPerSecond = mbps,
            Line = line,
            ReceivedBytes = received,
            TotalBytes = total
        });

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }

    private readonly record struct ProbeResult(string Url, bool Ok, bool AcceptRanges, long Length, int Status, long Milliseconds);

    private sealed class SpeedMeter
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _windowBytes;
        private long _windowStartMs;
        private double _mbps;

        public double MegabytesPerSecond => _mbps;

        public void Add(long bytes)
        {
            _windowBytes += bytes;
            var now = _clock.ElapsedMilliseconds;
            var elapsed = now - _windowStartMs;
            if (elapsed < 250) return;
            _mbps = _windowBytes / (1024.0 * 1024.0) / (elapsed / 1000.0);
            _windowBytes = 0;
            _windowStartMs = now;
        }
    }
}
