// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Text.Json;

namespace BMS.Core;

public sealed class RecoverySlot
{
    public string ProjectPath { get; set; } = "";
    public string? OriginalPath { get; set; }
    public string ProjectName { get; set; } = "Untitled";
    public DateTime SavedUtc { get; set; }
}

/// <summary>
/// Writes autosave snapshots under the application-data folder and lists them on the next launch
/// if the previous session did not shut down cleanly.
/// </summary>
public sealed class RecoveryManager : IDisposable
{
    private readonly string _directory;
    private Timer? _timer;
    private Func<BmsProject?>? _project;
    private Func<string?>? _path;
    private Func<bool>? _dirty;
    private string _sessionId = Guid.NewGuid().ToString("N");

    public RecoveryManager()
    {
        _directory = Path.Combine(AppSettings.SettingsDirectory, "recovery");
        Directory.CreateDirectory(_directory);
    }

    public string DirectoryPath => _directory;

    public void Start(Func<BmsProject?> project, Func<string?> path, Func<bool> dirty, TimeSpan interval)
    {
        _project = project;
        _path = path;
        _dirty = dirty;
        _timer?.Dispose();
        var ms = Math.Max(10_000, (int)interval.TotalMilliseconds);
        _timer = new Timer(_ => SafeAutosave(), null, ms, ms);
    }

    public void AutosaveNow() => SafeAutosave();

    public IReadOnlyList<RecoverySlot> List()
    {
        var slots = new List<RecoverySlot>();
        if (!Directory.Exists(_directory)) return slots;
        foreach (var meta in Directory.GetFiles(_directory, "*.recovery.json"))
        {
            try
            {
                var slot = JsonSerializer.Deserialize<RecoverySlot>(File.ReadAllText(meta), ProjectFile.Options);
                if (slot != null && File.Exists(slot.ProjectPath))
                    slots.Add(slot);
            }
            catch
            {
                // Ignore a damaged sidecar.
            }
        }
        return slots.OrderByDescending(s => s.SavedUtc).ToList();
    }

    public BmsProject Load(RecoverySlot slot) => ProjectFile.Load(slot.ProjectPath);

    public void Discard(RecoverySlot slot)
    {
        TryDelete(slot.ProjectPath);
        TryDelete(slot.ProjectPath + ".recovery.json");
        var sidecar = Path.ChangeExtension(slot.ProjectPath, ".recovery.json");
        TryDelete(sidecar);
    }

    /// <summary>Call on a clean exit so the next launch does not offer this session's autosave.</summary>
    public void MarkCleanShutdown()
    {
        _timer?.Dispose();
        _timer = null;
        foreach (var file in Directory.GetFiles(_directory, _sessionId + "*"))
            TryDelete(file);
    }

    public void Dispose()
    {
        _timer?.Dispose();
    }

    private void SafeAutosave()
    {
        try
        {
            if (_dirty?.Invoke() != true) return;
            var project = _project?.Invoke();
            if (project == null) return;
            var path = Path.Combine(_directory, _sessionId + ".bmsproj");
            ProjectFile.Save(project, path);
            var slot = new RecoverySlot
            {
                ProjectPath = path,
                OriginalPath = _path?.Invoke(),
                ProjectName = project.Name,
                SavedUtc = DateTime.UtcNow
            };
            File.WriteAllText(Path.Combine(_directory, _sessionId + ".recovery.json"), JsonSerializer.Serialize(slot, ProjectFile.Options));
        }
        catch
        {
            // Autosave must never crash the editor.
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* ignore */ }
    }
}
