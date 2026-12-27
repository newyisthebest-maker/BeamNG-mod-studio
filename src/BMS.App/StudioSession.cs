// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Core;
using BMS.Geometry;
using BMS.ScriptingAI;

namespace BMS.App;

/// <summary>Live editor state shared by the window, the viewport, and the command engine.</summary>
public sealed class StudioSession : IDesignContext
{
    public StudioSession()
    {
        Settings = AppSettings.Load();
        License = DeveloperLicense.LoadOrCreate();
        Project = new BmsProject();
        Commands = new DesignCommandEngine(this);
        Log($"BeamNG Mod Studio. {License.Statement}");
        Log("Empty workspace. Create a shape, draw a profile, or import a model. Type help for commands.");
    }

    public BmsProject Project { get; private set; }
    public AppSettings Settings { get; }
    public DeveloperLicense License { get; }
    public UndoRedoManager History { get; } = new();
    public DesignCommandEngine Commands { get; }
    public RecoveryManager Recovery { get; } = new();
    public EditMode EditMode { get; set; } = EditMode.Object;
    public string? FilePath { get; set; }
    public bool IsDirty { get; private set; }
    public int SceneVersion { get; private set; }
    public List<string> LogLines { get; } = new();
    public event Action? Changed;

    public SceneObject? Selected => Project.SelectedObject;
    public bool CanUndo => History.CanUndo;
    public bool CanRedo => History.CanRedo;

    public void BeginEdit(string description) => History.Begin(Project, description);

    public void CommitEdit()
    {
        History.Commit();
        IsDirty = true;
        Touch();
    }

    public void CancelEdit()
    {
        var restored = History.Cancel();
        if (restored != null)
            Project = restored;
        Touch();
    }

    public void Undo()
    {
        var restored = History.Undo(Project);
        if (restored == null)
        {
            Log("Nothing to undo.");
            return;
        }
        Project = restored;
        IsDirty = true;
        Touch();
    }

    public void Redo()
    {
        var restored = History.Redo(Project);
        if (restored == null)
        {
            Log("Nothing to redo.");
            return;
        }
        Project = restored;
        IsDirty = true;
        Touch();
    }

    public void Select(SceneObject? obj)
    {
        Project.SelectOnly(obj?.Id);
        Touch();
    }

    public void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        LogLines.Add(line);
        if (LogLines.Count > 400)
            LogLines.RemoveAt(0);
        Changed?.Invoke();
    }

    public void Touch()
    {
        SceneVersion++;
        Changed?.Invoke();
    }

    public void MarkSaved(string path)
    {
        FilePath = path;
        IsDirty = false;
        Settings.LastProjectDirectory = Path.GetDirectoryName(path);
        Settings.Save();
        Touch();
    }

    public void LoadProject(BmsProject project, string? path, bool dirty)
    {
        Project = project;
        FilePath = path;
        IsDirty = dirty;
        History.Clear();
        Touch();
    }

    public void NewProject()
    {
        Project = new BmsProject();
        FilePath = null;
        IsDirty = false;
        History.Clear();
        Log("New empty project.");
        Touch();
    }

    /// <summary>Runs an edit with undo, logging failures instead of throwing into the UI.</summary>
    public void Edit(string description, Action action)
    {
        BeginEdit(description);
        try
        {
            action();
            CommitEdit();
        }
        catch (Exception ex)
        {
            CancelEdit();
            Log(ex.Message);
        }
    }

    public SceneObject AddMesh(string name, EditableMesh mesh)
    {
        var obj = new SceneObject
        {
            Name = SceneGraph.UniqueName(Project, name),
            Mesh = mesh
        };
        Project.Objects.Add(obj);
        Project.SelectOnly(obj.Id);
        return obj;
    }
}
