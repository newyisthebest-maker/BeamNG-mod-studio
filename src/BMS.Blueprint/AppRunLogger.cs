// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Security.Cryptography;
using System.Text;

namespace BMS.Blueprint;

/// <summary>
/// Background per-run file logger. Writes under LocalAppData and never touches the UI.
/// </summary>
public static class AppRunLogger
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static string? _path;

    public static string LogDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeamNGModStudio", "logs");

    public static string? CurrentPath => _path;

    public static void Start()
    {
        lock (Gate)
        {
            if (_writer != null) return;
            Directory.CreateDirectory(LogDirectory);
            var cutoff = DateTime.UtcNow.AddHours(-24);
            foreach (var file in Directory.GetFiles(LogDirectory, "*.log"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch
                {
                    // A locked leftover log is left for the next launch.
                }
            }

            _path = Path.Combine(LogDirectory, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            _writer = new StreamWriter(new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            {
                AutoFlush = true
            };
        }
        Write("logger started " + _path);
    }

    public static void Write(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (Gate)
        {
            if (_writer == null) return;
            _writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + line.TrimEnd());
        }
    }

    public static void WriteBlock(string title, string? text)
    {
        Write(title);
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            Write("  " + line);
    }

    public static void WriteException(string step, Exception ex)
    {
        Write(step + " ERROR " + ex.GetType().Name + ": " + ex.Message);
        if (!string.IsNullOrWhiteSpace(ex.StackTrace))
            WriteBlock(step + " stack", ex.StackTrace);
    }

    public static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static void LogScriptHashes()
    {
        var root = LocalAiBootstrapper.ScriptRoot();
        foreach (var name in new[] { "preprocess_views.py", "gen_shape.py", "prepare_refs.py", "bng_post.py" })
        {
            var path = Path.Combine(root, name);
            if (!File.Exists(path))
            {
                Write("script missing " + name);
                continue;
            }
            Write("script synced " + name + " sha256=" + Sha256File(path));
        }
    }
}
