// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.Core;

/// <summary>
/// Snapshot undo stack. Each committed edit stores the project JSON from before the change.
/// The limit keeps memory bounded for Phase 1 scenes.
/// </summary>
public sealed class UndoRedoManager
{
    private readonly Stack<Snapshot> _undo = new();
    private readonly Stack<Snapshot> _redo = new();
    private string? _pendingJson;
    private string _pendingDescription = "";

    public int Limit { get; set; } = 40;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoDescription => _undo.Count > 0 ? _undo.Peek().Description : null;
    public string? RedoDescription => _redo.Count > 0 ? _redo.Peek().Description : null;

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _pendingJson = null;
    }

    public void Begin(BmsProject project, string description)
    {
        _pendingJson = ProjectFile.Serialize(project);
        _pendingDescription = description;
    }

    public void Commit()
    {
        if (_pendingJson == null) return;
        _undo.Push(new Snapshot(_pendingDescription, _pendingJson));
        _pendingJson = null;
        _redo.Clear();
        while (_undo.Count > Limit)
        {
            // Drop the oldest entry by rebuilding the stack.
            var kept = _undo.Reverse().Skip(1).ToArray();
            _undo.Clear();
            foreach (var item in kept)
                _undo.Push(item);
        }
    }

    public BmsProject? Cancel()
    {
        if (_pendingJson == null) return null;
        var restored = ProjectFile.Deserialize(_pendingJson);
        _pendingJson = null;
        return restored;
    }

    public BmsProject? Undo(BmsProject current)
    {
        if (_undo.Count == 0) return null;
        var snap = _undo.Pop();
        _redo.Push(new Snapshot(snap.Description, ProjectFile.Serialize(current)));
        return ProjectFile.Deserialize(snap.Json);
    }

    public BmsProject? Redo(BmsProject current)
    {
        if (_redo.Count == 0) return null;
        var snap = _redo.Pop();
        _undo.Push(new Snapshot(snap.Description, ProjectFile.Serialize(current)));
        return ProjectFile.Deserialize(snap.Json);
    }

    private readonly record struct Snapshot(string Description, string Json);
}

/// <summary>Marker interface for undoable edits. The snapshot manager is the Phase 1 implementation.</summary>
public interface ICommand
{
    string Description { get; }
    void Execute();
    void Undo();
}
