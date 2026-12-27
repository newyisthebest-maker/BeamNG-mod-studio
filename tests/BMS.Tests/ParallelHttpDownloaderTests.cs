// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Net;
using System.Text;
using BMS.Blueprint;
using BMS.Geometry;

namespace BMS.Tests;

public class ParallelHttpDownloaderTests
{
    [Fact]
    public void SplitRanges_CoversTheFileWithoutGapsOrOverlap()
    {
        var ranges = ParallelHttpDownloader.SplitRanges(10_000_003, 8);
        Assert.Equal(8, ranges.Count);
        Assert.Equal(0, ranges[0].Start);
        Assert.Equal(10_000_002, ranges[^1].End);
        long covered = 0;
        for (var i = 0; i < ranges.Count; i++)
        {
            Assert.True(ranges[i].Length > 0);
            if (i > 0) Assert.Equal(ranges[i - 1].End + 1, ranges[i].Start);
            covered += ranges[i].Length;
        }
        Assert.Equal(10_000_003, covered);
        Assert.Equal(ParallelHttpDownloader.ConnectionCount, 8);
        Assert.Equal(16, ParallelHttpDownloader.MaxConnectionsPerServer);
        Assert.Contains("42%", ParallelHttpDownloader.FormatLine("Downloading Blender 4.5.18", 42, 38.4));
        Assert.Contains("38.4 MB/s", ParallelHttpDownloader.FormatLine("Downloading Blender 4.5.18", 42, 38.4));
        var weightLine = ParallelHttpDownloader.FormatWeightLine("Downloading Hunyuan3D-2mv", 1_800_000_000, 4_700_000_000, 48.2);
        Assert.Contains("1.8 / 4.7 GB", weightLine);
        Assert.Contains("48.2 MB/s", weightLine);
    }

    [Fact]
    public void Reassemble_JoinsPartFilesInOrder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bms-dl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var parts = new List<string>();
        var expected = new List<byte>();
        for (var i = 0; i < 8; i++)
        {
            var bytes = Enumerable.Repeat((byte)(i + 1), 32 + i).ToArray();
            var path = Path.Combine(dir, i.ToString("00") + ".part");
            File.WriteAllBytes(path, bytes);
            parts.Add(path);
            expected.AddRange(bytes);
        }
        var dest = Path.Combine(dir, "joined.bin");
        ParallelHttpDownloader.Reassemble(dest, parts);
        Assert.Equal(expected.ToArray(), File.ReadAllBytes(dest));
    }

    [Fact]
    public async Task Download_UsesRangeChunksAndReassemblesFromLocalServer()
    {
        var payload = new byte[5 * 1024 * 1024 + 123];
        for (var i = 0; i < payload.Length; i++) payload[i] = (byte)(i % 251);
        using var server = new RangeServer(payload);
        var dest = Path.Combine(Path.GetTempPath(), "bms-range-" + Guid.NewGuid().ToString("N") + ".bin");
        await ParallelHttpDownloader.DownloadAsync(server.Url, dest, null, CancellationToken.None, "Downloading test file", payload.Length);
        Assert.Equal(payload, File.ReadAllBytes(dest));
        File.Delete(dest);
    }

    [Fact]
    public void SkipIfPresent_LeavesFinishedPythonUvWeightsAndBlenderAlone()
    {
        Assert.Equal(File.Exists(LocalAiBootstrapper.PythonExe()), LocalAiBootstrapper.PythonAlreadyPresent());
        Assert.Equal(File.Exists(LocalAiBootstrapper.UvExe()), LocalAiBootstrapper.UvAlreadyPresent());
        Assert.Equal(Directory.Exists(LocalAiBootstrapper.RepoRoot()) && File.Exists(Path.Combine(LocalAiBootstrapper.RepoRoot(), "hy3dgen", "shapegen", "pipelines.py")), LocalAiBootstrapper.HunyuanRepoAlreadyPresent());
        Assert.Equal(BlenderEngineService.FindInstalledBlender() != null, LocalAiBootstrapper.BlenderAlreadyPresent());

        var missing = Path.Combine(Path.GetTempPath(), "bms-missing-" + Guid.NewGuid().ToString("N") + ".zip");
        Assert.False(ParallelHttpDownloader.FileLooksComplete(missing, 8));
        Assert.False(BlenderEngineService.ZipMatchesSha256(missing));
        Assert.False(LocalAiBootstrapper.WeightsAlreadyPresent() && !Directory.Exists(LocalAiBootstrapper.WeightsRoot()));

        var present = Path.Combine(Path.GetTempPath(), "bms-present-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(present, new byte[64]);
        Assert.True(ParallelHttpDownloader.FileLooksComplete(present, 32));
        File.Delete(present);

        Assert.Contains("mirrors.ocf.berkeley.edu", string.Join(" ", BlenderEngineService.PortableMirrors));
        Assert.Contains("mirror.clarkson.edu", string.Join(" ", BlenderEngineService.PortableMirrors));
        Assert.Contains("download.blender.org", string.Join(" ", BlenderEngineService.PortableMirrors));
        Assert.Contains("hf_transfer", LocalAiBootstrapper.ShapePackages);
        Assert.Contains("hf_xet", LocalAiBootstrapper.ShapePackages);
        Assert.Contains("uv-x86_64-pc-windows-msvc.zip", LocalAiBootstrapper.UvZipUrl);
        Assert.Contains("cu128", LocalAiBootstrapper.UvTorchInstallArgs());
    }

    [Fact]
    public void WeightPlan_NeverRequestsCkptAndFetchesMiniOnlyForSinglePhoto()
    {
        foreach (var mode in new[] { "blueprint", "4-view", "photo", "single-photo" })
        {
            var files = LocalAiBootstrapper.WeightDownloadsForMode(mode);
            Assert.NotEmpty(files);
            Assert.All(files, file =>
            {
                Assert.DoesNotContain(".ckpt", file.Url, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(".ckpt", file.FileName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(".ckpt", file.Dest, StringComparison.OrdinalIgnoreCase);
            });
            Assert.Contains(files, file => file.Url.Contains("hunyuan3d-vae-v2-0-turbo/model.fp16.safetensors", StringComparison.Ordinal));
            Assert.Contains(files, file => file.Dest.Replace('\\', '/').Contains("weights/Hunyuan3D-2/hunyuan3d-vae-v2-0-turbo/", StringComparison.Ordinal));
        }

        var blueprint = LocalAiBootstrapper.WeightDownloadsForMode("blueprint");
        var fourView = LocalAiBootstrapper.WeightDownloadsForMode("4-view");
        Assert.Contains(blueprint, file => file.Url == "https://huggingface.co/tencent/Hunyuan3D-2mv/resolve/main/hunyuan3d-dit-v2-mv-turbo/model.fp16.safetensors");
        Assert.Contains(blueprint, file => file.Url.Contains("hunyuan3d-dit-v2-mv-turbo/config.yaml", StringComparison.Ordinal));
        Assert.DoesNotContain(blueprint, file => file.Url.Contains("Hunyuan3D-2mini", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(fourView, file => file.Url.Contains("Hunyuan3D-2mini", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(blueprint.Select(f => f.Url), fourView.Select(f => f.Url));

        var photo = LocalAiBootstrapper.WeightDownloadsForMode("photo");
        var single = LocalAiBootstrapper.WeightDownloadsForMode("single-photo");
        Assert.Contains(photo, file => file.Url == "https://huggingface.co/tencent/Hunyuan3D-2mini/resolve/main/hunyuan3d-dit-v2-mini-turbo/model.fp16.safetensors");
        Assert.Contains(photo, file => file.Url.Contains("hunyuan3d-dit-v2-mini-turbo/config.yaml", StringComparison.Ordinal));
        Assert.DoesNotContain(photo, file => file.Url.Contains("Hunyuan3D-2mv", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(photo.Select(f => f.Url), single.Select(f => f.Url));
        Assert.True(LocalAiBootstrapper.IsPhotoMode("single-photo"));
        Assert.False(LocalAiBootstrapper.IsPhotoMode("blueprint"));
    }

    [Fact]
    public void SkipIfPresent_KeepsFinishedSafetensorsAndIgnoresCkptOnlyFolders()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bms-weights-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var safetensors = Path.Combine(dir, "model.fp16.safetensors");
        var yaml = Path.Combine(dir, "config.yaml");
        var ckpt = Path.Combine(dir, "model.fp16.ckpt");
        File.WriteAllBytes(safetensors, new byte[64]);
        File.WriteAllText(yaml, "target: hunyuan\n");
        File.WriteAllBytes(ckpt, new byte[128]);

        Assert.True(LocalAiBootstrapper.WeightFileReady(safetensors, 64));
        Assert.True(LocalAiBootstrapper.WeightFileReady(yaml, 8));
        Assert.False(LocalAiBootstrapper.WeightFileReady(Path.Combine(dir, "missing.safetensors"), 8));

        File.WriteAllBytes(safetensors, new byte[16]);
        Assert.False(LocalAiBootstrapper.WeightFileReady(safetensors, 64));
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task Download_FollowsRedirectThenUsesRangeChunks()
    {
        var payload = new byte[5 * 1024 * 1024 + 77];
        for (var i = 0; i < payload.Length; i++) payload[i] = (byte)(i % 199);
        using var server = new RedirectRangeServer(payload);
        var dest = Path.Combine(Path.GetTempPath(), "bms-redir-" + Guid.NewGuid().ToString("N") + ".bin");
        await ParallelHttpDownloader.DownloadAsync(server.Url, dest, null, CancellationToken.None, "Downloading redirected file", payload.Length);
        Assert.Equal(payload, File.ReadAllBytes(dest));
        File.Delete(dest);
    }

    private sealed class RangeServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly byte[] _payload;
        private readonly CancellationTokenSource _cancel = new();
        public string Url { get; }

        public RangeServer(byte[] payload)
        {
            _payload = payload;
            var port = GetFreePort();
            Url = "http://127.0.0.1:" + port + "/file.bin";
            _listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            _listener.Start();
            _ = Task.Run(ListenAsync);
        }

        public void Dispose()
        {
            _cancel.Cancel();
            try { _listener.Stop(); } catch { }
            _listener.Close();
            _cancel.Dispose();
        }

        private async Task ListenAsync()
        {
            while (!_cancel.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(() => Respond(context));
            }
        }

        private void Respond(HttpListenerContext context)
        {
            try
            {
                var response = context.Response;
                response.Headers["Accept-Ranges"] = "bytes";
                var range = context.Request.Headers["Range"];
                if (!string.IsNullOrWhiteSpace(range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    var spec = range["bytes=".Length..];
                    var parts = spec.Split('-');
                    var start = long.Parse(parts[0]);
                    var end = string.IsNullOrWhiteSpace(parts[1]) ? _payload.Length - 1 : long.Parse(parts[1]);
                    end = Math.Min(end, _payload.Length - 1);
                    var length = (int)(end - start + 1);
                    response.StatusCode = 206;
                    response.Headers["Content-Range"] = "bytes " + start + "-" + end + "/" + _payload.Length;
                    response.ContentLength64 = length;
                    response.OutputStream.Write(_payload, (int)start, length);
                }
                else
                {
                    response.StatusCode = 200;
                    response.ContentLength64 = _payload.Length;
                    response.OutputStream.Write(_payload, 0, _payload.Length);
                }
                response.OutputStream.Close();
            }
            catch
            {
                try { context.Response.Abort(); } catch { }
            }
        }

        private static int GetFreePort()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }

    private sealed class RedirectRangeServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly byte[] _payload;
        private readonly CancellationTokenSource _cancel = new();
        public string Url { get; }

        public RedirectRangeServer(byte[] payload)
        {
            _payload = payload;
            var port = GetFreePort();
            Url = "http://127.0.0.1:" + port + "/resolve/model.fp16.safetensors";
            _listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            _listener.Start();
            _ = Task.Run(ListenAsync);
        }

        public void Dispose()
        {
            _cancel.Cancel();
            try { _listener.Stop(); } catch { }
            _listener.Close();
            _cancel.Dispose();
        }

        private async Task ListenAsync()
        {
            while (!_cancel.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(() => Respond(context));
            }
        }

        private void Respond(HttpListenerContext context)
        {
            try
            {
                var path = context.Request.Url?.AbsolutePath ?? "";
                if (path.StartsWith("/resolve/", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = 302;
                    context.Response.RedirectLocation = Url.Replace("/resolve/", "/cdn/");
                    context.Response.Close();
                    return;
                }

                var response = context.Response;
                response.Headers["Accept-Ranges"] = "bytes";
                var range = context.Request.Headers["Range"];
                if (!string.IsNullOrWhiteSpace(range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    var spec = range["bytes=".Length..];
                    var parts = spec.Split('-');
                    var start = long.Parse(parts[0]);
                    var end = string.IsNullOrWhiteSpace(parts[1]) ? _payload.Length - 1 : long.Parse(parts[1]);
                    end = Math.Min(end, _payload.Length - 1);
                    var length = (int)(end - start + 1);
                    response.StatusCode = 206;
                    response.Headers["Content-Range"] = "bytes " + start + "-" + end + "/" + _payload.Length;
                    response.ContentLength64 = length;
                    response.OutputStream.Write(_payload, (int)start, length);
                }
                else
                {
                    response.StatusCode = 200;
                    response.ContentLength64 = _payload.Length;
                    response.OutputStream.Write(_payload, 0, _payload.Length);
                }
                response.OutputStream.Close();
            }
            catch
            {
                try { context.Response.Abort(); } catch { }
            }
        }

        private static int GetFreePort()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
