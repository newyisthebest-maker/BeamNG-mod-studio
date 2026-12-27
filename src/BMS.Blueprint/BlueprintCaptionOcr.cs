// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BMS.Blueprint;

/// <summary>
/// Reads the top and bottom caption banners of a blueprint with Windows offline OCR.
/// No extra OCR package is downloaded.
/// </summary>
public static class BlueprintCaptionOcr
{
    public static async Task<string?> ReadBannerTextAsync(string imagePath, CancellationToken token = default)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(imagePath)) return null;
        var work = Path.Combine(Path.GetTempPath(), "bms-ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var top = Path.Combine(work, "top.png");
            var bottom = Path.Combine(work, "bottom.png");
            CropBanners(imagePath, top, bottom);
            var text = await RunWindowsOcrAsync(top, token).ConfigureAwait(false);
            var lower = await RunWindowsOcrAsync(bottom, token).ConfigureAwait(false);
            var joined = string.Join("\n", new[] { text, lower }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return string.IsNullOrWhiteSpace(joined) ? null : joined;
        }
        catch
        {
            return null;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* Temp OCR crops are disposable. */ }
        }
    }

    public static void CropBanners(string imagePath, string topPath, string bottomPath)
    {
        using var image = Image.Load<Rgba32>(imagePath);
        var band = Math.Max(8, (int)Math.Round(image.Height * 0.15));
        using var top = image.Clone(ctx => ctx.Crop(new Rectangle(0, 0, image.Width, Math.Min(band, image.Height))));
        using var bottom = image.Clone(ctx => ctx.Crop(new Rectangle(0, Math.Max(0, image.Height - band), image.Width, Math.Min(band, image.Height))));
        top.SaveAsPng(topPath);
        bottom.SaveAsPng(bottomPath);
    }

    private static async Task<string?> RunWindowsOcrAsync(string imagePath, CancellationToken token)
    {
        var script = Path.Combine(Path.GetTempPath(), "bms-ocr-" + Guid.NewGuid().ToString("N") + ".ps1");
        await File.WriteAllTextAsync(script, OcrScript, token).ConfigureAwait(false);
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\" -ImagePath \"" + imagePath + "\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(start);
            if (proc == null) return null;
            var outputTask = proc.StandardOutput.ReadToEndAsync(token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            try
            {
                await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* OCR is optional. */ }
                return null;
            }
            var text = (await outputTask.ConfigureAwait(false)).Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        finally
        {
            try { File.Delete(script); } catch { /* Temp OCR script is disposable. */ }
        }
    }

    private const string OcrScript = """
param([string]$ImagePath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics,ContentType=WindowsRuntime]
function Await($WinRtTask, $ResultType) {
  $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
  $netTask = $asTask.MakeGenericMethod($ResultType).Invoke($null, @($WinRtTask))
  $netTask.Wait(-1) | Out-Null
  $netTask.Result
}
$file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($ImagePath)) ([Windows.Storage.StorageFile])
$stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($null -eq $engine) { exit 0 }
$result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
Write-Output $result.Text
""";
}
