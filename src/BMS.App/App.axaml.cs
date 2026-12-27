// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BMS.Geometry;

namespace BMS.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        StudioAssets.Read = ReadEmbeddedModel;
        try
        {
            BMS.Blueprint.AppRunLogger.Start();
            BMS.Blueprint.AppRunLogger.Write("startup build v26");
            BMS.Blueprint.AppRunLogger.Write("os " + System.Runtime.InteropServices.RuntimeInformation.OSDescription);
            BMS.Blueprint.AppRunLogger.Write("gpu " + BMS.Blueprint.LocalAiBootstrapper.DetectGpu());
            BMS.Blueprint.LocalAiBootstrapper.ExtractScripts();
        }
        catch (Exception ex)
        {
            try { BMS.Blueprint.AppRunLogger.WriteException("startup", ex); } catch { }
            /* Script refresh is retried when a blueprint upload starts. */
        }
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }

    private static byte[]? ReadEmbeddedModel(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var suffix = fileName.Replace('\\', '/');
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase));
        if (name == null)
        {
            var disk = Path.Combine(AppContext.BaseDirectory, "Assets", "Models", fileName);
            return File.Exists(disk) ? File.ReadAllBytes(disk) : null;
        }
        using var stream = assembly.GetManifestResourceStream(name);
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
