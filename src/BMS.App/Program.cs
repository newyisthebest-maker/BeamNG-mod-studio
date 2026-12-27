// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Win32;
using Avalonia.X11;

namespace BMS.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--render-blueprint")
        {
            BlueprintShowroomRenderer.RenderBlueprint(args[1], args[2]);
            return;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        if (OperatingSystem.IsWindows())
        {
            builder = builder.With(new Win32PlatformOptions
            {
                RenderingMode = new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software },
                CompositionMode = new[] { Win32CompositionMode.WinUIComposition, Win32CompositionMode.DirectComposition, Win32CompositionMode.RedirectionSurface }
            });
        }

        // llvmpipe is blacklisted by default, which leaves the OpenGL viewport uninitialized
        // on software GL. Windows uses its own renderer and ignores these X11 options.
        if (OperatingSystem.IsLinux())
        {
            builder = builder.With(new X11PlatformOptions
            {
                RenderingMode = new[] { X11RenderingMode.Glx, X11RenderingMode.Egl, X11RenderingMode.Software },
                GlxRendererBlacklist = Array.Empty<string>()
            });
        }

        return builder;
    }
}
