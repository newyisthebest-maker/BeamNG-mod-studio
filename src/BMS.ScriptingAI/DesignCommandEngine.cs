// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Components;
using BMS.Core;
using BMS.Geometry;

namespace BMS.ScriptingAI;

/// <summary>Host surface the command engine edits. The desktop session implements this.</summary>
public interface IDesignContext
{
    BmsProject Project { get; }
    EditMode EditMode { get; }
    SceneObject? Selected { get; }
    void BeginEdit(string description);
    void CommitEdit();
    void CancelEdit();
    void Undo();
    void Redo();
    void Select(SceneObject? obj);
    void Log(string message);
}

public sealed class CommandResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>
/// Executes parsed commands as real undoable edits. This engine is entirely local and deterministic.
/// </summary>
public sealed class DesignCommandEngine
{
    private readonly IDesignContext _ctx;

    public DesignCommandEngine(IDesignContext context) => _ctx = context;

    public CommandResult Execute(string input)
    {
        var parsed = CommandParser.Parse(input);
        try
        {
            return parsed switch
            {
                ParseError e => Fail(e.Message),
                HelpCommand => Ok(CommandParser.HelpText()),
                UndoCommand => DoUndo(),
                RedoCommand => DoRedo(),
                DeleteCommand => Edit("Delete", Delete),
                AutoClassifyCommand => Edit("Auto classify", AutoClassify),
                MirrorXCommand => Edit("Mirror X", Mirror),
                RenameCommand r => Edit("Rename", () => Rename(r.Name)),
                ClassifyCommand c => Edit("Classify", () => Classify(c.Category)),
                MaterialCommand m => Edit("Material", () => Material(m.Material)),
                ExtrudeCommand e => Edit("Extrude", () => Extrude(e.Amount)),
                MoveCommand m => Edit("Move", () => Move(new Vector3(m.X, m.Y, m.Z))),
                RotateCommand r => Edit("Rotate", () => Rotate(new Vector3(r.X, r.Y, r.Z))),
                ScaleCommand s => Edit("Scale", () => Scale(new Vector3(s.X, s.Y, s.Z))),
                ScaleAxisCommand s => Edit("Scale axis", () => ScaleAxis(s.Axis, s.Factor)),
                RooflineCommand r => Edit(r.Raise ? "Raise roofline" : "Lower roofline", () => Roofline(r.Meters, r.Raise)),
                FlareRearCommand f => Edit("Flare rear", () => Region(mesh => MeshModifiers.FlareRear(mesh, f.Meters), $"Flared the rear by {f.Meters:0.###} m")),
                TaperFrontCommand t => Edit("Taper front", () => Region(mesh => MeshModifiers.TaperFront(mesh, t.Meters), $"Tapered the front by {t.Meters:0.###} m")),
                CreateBoxCommand b => Edit("Create box", () => Create("Box", PrimitiveFactory.Box(b.Width, b.Length, b.Height), $"{b.Width:0.###} × {b.Length:0.###} × {b.Height:0.###} m")),
                CreatePlaneCommand p => Edit("Create plane", () => Create("Plane", PrimitiveFactory.Plane(p.Width, p.Length), $"{p.Width:0.###} × {p.Length:0.###} m")),
                CreateCylinderCommand c => Edit("Create cylinder", () => Create("Cylinder", PrimitiveFactory.Cylinder(c.Radius, c.Height, c.Segments), $"radius {c.Radius:0.###} m, height {c.Height:0.###} m")),
                CreateShellCommand s => Edit("Create shell", () => CreateShell(s.Style, s.Length)),
                LoftProfilesCommand => Edit("Loft profiles", LoftProfiles),
                SweepDashCommand => Edit("Sweep dash", SweepDash),
                CutPlaneCommand c => Edit("Cut plane", () => CutPlane(c.Axis, c.Offset)),
                CutBoxCommand c => Edit("Cut box", () => CutBox(c.Width, c.Length, c.Height)),
                CutCylinderCommand c => Edit("Cut cylinder", () => CutCylinder(c.Radius)),
                CutWheelArchCommand c => Edit("Cut wheel arch", () => CutWheelArch(c.Radius)),
                CutWindowCommand c => Edit("Cut window", () => CutWindow(c.Width, c.Height)),
                CabinOffsetCommand c => Edit("Cabin offset", () => CabinOffset(c.Thickness)),
                AlignGroundCommand => Edit("Align ground", AlignGround),
                CenterXCommand => Edit("Center X", CenterX),
                PaintCommand p => Edit("Paint", () => Paint(p.Hex)),
                GlossCommand g => Edit("Gloss", () => SetGloss(g.Value)),
                MetallicCommand m => Edit("Metallic", () => SetMetallic(m.Value)),
                HostCommand h => Ok(h.Text),
                _ => Fail("That command is not implemented.")
            };
        }
        catch (Exception ex)
        {
            _ctx.CancelEdit();
            return Fail(ex.Message);
        }
    }

    private CommandResult Edit(string description, Func<string> action)
    {
        _ctx.BeginEdit(description);
        try
        {
            var message = action();
            _ctx.CommitEdit();
            return Ok(message);
        }
        catch
        {
            _ctx.CancelEdit();
            throw;
        }
    }

    private string Create(string baseName, EditableMesh mesh, string detail)
    {
        var obj = new SceneObject
        {
            Name = SceneGraph.UniqueName(_ctx.Project, baseName),
            Mesh = mesh
        };
        _ctx.Project.Objects.Add(obj);
        _ctx.Select(obj);
        return $"Created {obj.Name} ({detail}) with {mesh.Vertices.Count} editable vertices.";
    }

    private string CreateShell(string style, float length)
    {
        var mesh = style switch
        {
            "coupe" => ParametricShells.Coupe(length),
            "truck" => ParametricShells.Truck(length),
            _ => ParametricShells.Sedan(length)
        };
        var title = char.ToUpperInvariant(style[0]) + style[1..] + " Shell";
        var obj = new SceneObject
        {
            Name = SceneGraph.UniqueName(_ctx.Project, title),
            Mesh = mesh,
            Category = ComponentCategory.BodyShell,
            Material = StructuralMaterial.MildSteel,
            Properties = ComponentPropertyFactory.Create(ComponentCategory.BodyShell),
            ClassificationReason = "Created as a parametric body shell."
        };
        _ctx.Project.Objects.Add(obj);
        _ctx.Select(obj);
        return $"Generated {obj.Name}, {length:0.###} m long, from cross-section formulas. {mesh.Vertices.Count} vertices, all editable. This is not a premade mesh.";
    }

    private string Delete()
    {
        var selected = RequireSelection();
        var name = selected.Name;
        SceneGraph.DeleteWithChildren(_ctx.Project, selected.Id);
        _ctx.Select(null);
        return $"Deleted {name}.";
    }

    private string Rename(string name)
    {
        var selected = RequireSelection();
        selected.Name = name.Trim();
        return $"Renamed selection to {selected.Name}.";
    }

    private string Classify(ComponentCategory category)
    {
        var selected = RequireSelection();
        selected.Category = category;
        selected.CategoryManuallySet = true;
        selected.Properties = ComponentPropertyFactory.Replace(category, selected.Properties);
        selected.Material = ComponentPropertyFactory.DefaultMaterial(category);
        selected.ClassificationReason = "Set manually.";
        return $"Classified {selected.Name} as {CategoryNames.Display(category)}. Manual override is locked until you auto-classify this object again.";
    }

    private string Material(StructuralMaterial material)
    {
        var selected = RequireSelection();
        selected.Material = material;
        return $"Set {selected.Name} material to {material}.";
    }

    private string AutoClassify()
    {
        var vehicleBox = SceneGraph.VehicleBounds(_ctx.Project);
        var vehicle = ToBounds(vehicleBox);
        var items = _ctx.Project.Objects.Select(o => new ClassifyItem
        {
            Name = o.Name,
            Bounds = ToBounds(SceneGraph.WorldBounds(_ctx.Project, o)),
            Locked = o.CategoryManuallySet
        }).ToList();
        var results = AutoClassifier.ClassifyAll(items, vehicle, respectLocks: true);
        var changed = 0;
        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].Score < 0) continue;
            var obj = _ctx.Project.Objects[i];
            obj.Category = results[i].Category;
            obj.Properties = ComponentPropertyFactory.Replace(results[i].Category, obj.Properties);
            obj.Properties.Side = results[i].Side;
            obj.Properties.SymmetryPairId = results[i].PairId;
            obj.Material = ComponentPropertyFactory.DefaultMaterial(results[i].Category);
            obj.ClassificationReason = results[i].Reason;
            obj.CategoryManuallySet = false;
            changed++;
        }
        return $"Auto-classified {changed} object(s). Manually classified objects were left unchanged.";
    }

    private string Extrude(float amount)
    {
        var selected = RequireSelection();
        var before = selected.Mesh.SelectedFaceIndices().Count;
        var count = MeshModifiers.ExtrudeFaces(selected.Mesh, amount);
        if (count == 0) return "Nothing to extrude. Select faces, or use a mesh with upward faces.";
        var how = before == 0 ? "No faces were selected, so the upward faces were extruded" : $"Extruded {count} face(s)";
        return $"{how} by {amount:0.###} m on {selected.Name}.";
    }

    private string Move(Vector3 delta)
    {
        var selected = RequireSelection();
        if (_ctx.EditMode == EditMode.Vertex)
        {
            EnsureVertexSelection(selected);
            var moved = selected.Mesh.SelectedVertexIndices().ToList();
            var before = moved.Select(i => selected.Mesh.Vertices[i].Position).ToList();
            MeshModifiers.MoveVertices(selected.Mesh, delta, selectedOnly: true);
            if (_ctx.Project.SymmetryX)
                MeshModifiers.MirrorVertexDeltas(selected.Mesh, moved, before);
            return $"Moved {moved.Count} vertex(es) by ({delta.X:0.###}, {delta.Y:0.###}, {delta.Z:0.###}).";
        }

        selected.Transform.Translation += delta;
        if (_ctx.Project.SnapToGrid)
            selected.Transform.Translation = Snap(selected.Transform.Translation, _ctx.Project.GridSnapMeters);
        return $"Moved {selected.Name} by ({delta.X:0.###}, {delta.Y:0.###}, {delta.Z:0.###}) m.";
    }

    private string Rotate(Vector3 degrees)
    {
        var selected = RequireSelection();
        if (_ctx.EditMode == EditMode.Vertex)
        {
            EnsureVertexSelection(selected);
            MeshModifiers.RotateVertices(selected.Mesh, degrees, selectedOnly: true);
            return $"Rotated selected vertices of {selected.Name} by ({degrees.X:0.#}, {degrees.Y:0.#}, {degrees.Z:0.#}) degrees.";
        }
        selected.Transform.RotationDegrees += degrees;
        return $"Rotated {selected.Name} by ({degrees.X:0.#}, {degrees.Y:0.#}, {degrees.Z:0.#}) degrees.";
    }

    private string Scale(Vector3 factors)
    {
        var selected = RequireSelection();
        if (_ctx.EditMode == EditMode.Vertex)
        {
            EnsureVertexSelection(selected);
            MeshModifiers.ScaleVertices(selected.Mesh, factors, selectedOnly: true);
            return $"Scaled selected vertices of {selected.Name}.";
        }
        selected.Transform.Scale = new Vector3(
            selected.Transform.Scale.X * factors.X,
            selected.Transform.Scale.Y * factors.Y,
            selected.Transform.Scale.Z * factors.Z);
        return $"Scaled {selected.Name} by ({factors.X:0.###}, {factors.Y:0.###}, {factors.Z:0.###}).";
    }

    private string ScaleAxis(int axis, float factor)
    {
        var factors = Vector3.One;
        if (axis == 0) factors.X = factor;
        else if (axis == 1) factors.Y = factor;
        else factors.Z = factor;
        var label = axis == 0 ? "width" : axis == 1 ? "length" : "height";
        var message = Scale(factors);
        return message + $" ({label} × {factor:0.###})";
    }

    private string Roofline(float meters, bool raise)
    {
        return Region(mesh =>
        {
            if (raise) MeshModifiers.RaiseRoofline(mesh, meters);
            else MeshModifiers.LowerRoofline(mesh, meters);
        }, $"{(raise ? "Raised" : "Lowered")} the roofline by {MathF.Abs(meters):0.###} m");
    }

    private string Region(Action<EditableMesh> edit, string message)
    {
        var target = _ctx.Selected ?? LargestMesh();
        if (target == null) throw new InvalidOperationException("Create or select a mesh first.");
        edit(target.Mesh);
        _ctx.Select(target);
        return $"{message} on {target.Name}.";
    }

    private string Mirror()
    {
        var selected = RequireSelection();
        MeshModifiers.MirrorX(selected.Mesh);
        return $"Mirrored {selected.Name} across X = 0. The +X half was kept and mirrored. {selected.Mesh.Vertices.Count} vertices.";
    }

    private CommandResult DoUndo()
    {
        _ctx.Undo();
        return Ok("Undo.");
    }

    private CommandResult DoRedo()
    {
        _ctx.Redo();
        return Ok("Redo.");
    }

    private SceneObject RequireSelection() =>
        _ctx.Selected ?? throw new InvalidOperationException("Select an object first.");

    private void EnsureVertexSelection(SceneObject obj)
    {
        if (obj.Mesh.Vertices.Any(v => v.Selected)) return;
        throw new InvalidOperationException("Vertex mode is on, but no vertices are selected. Click vertices in the viewport or use Select all vertices.");
    }

    private SceneObject? LargestMesh()
    {
        return _ctx.Project.Objects
            .Where(o => o.Mesh.Vertices.Count > 0)
            .OrderByDescending(o => SceneGraph.WorldBounds(_ctx.Project, o).Diagonal)
            .FirstOrDefault();
    }

    private static BoundsInfo ToBounds(Aabb box)
    {
        if (box.IsEmpty) return default;
        return new BoundsInfo(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);
    }

    private string LoftProfiles()
    {
        var mesh = SurfaceLoft.Loft(_ctx.Project.Profiles);
        var obj = AddObject("Lofted Surface", mesh);
        return $"Lofted {_ctx.Project.Profiles.Count} profiles into {obj.Name} with {mesh.Vertices.Count} editable vertices.";
    }

    private string SweepDash()
    {
        var section = _ctx.Project.Profiles.LastOrDefault(p => p.Closed && p.Points.Count >= 3)
            ?? throw new InvalidOperationException("Save a closed section profile first.");
        var path = _ctx.Project.Profiles.LastOrDefault(p => !p.Closed && p.Points.Count >= 2)
            ?? throw new InvalidOperationException("Save an open path profile first. Sweep Dash uses the latest closed profile as the section and the latest open profile as the path.");
        var mesh = SurfaceLoft.Sweep(section, path);
        var obj = AddObject("Swept Dash", mesh);
        obj.Category = ComponentCategory.Dashboard;
        obj.Properties = ComponentPropertyFactory.Create(ComponentCategory.Dashboard);
        return $"Swept {section.Name} along {path.Name} into {obj.Name}.";
    }

    private string CutPlane(string axis, float offset)
    {
        var selected = RequireSelection();
        var normal = axis.Trim().ToLowerInvariant() switch
        {
            "y" => Vector3.UnitY,
            "z" => Vector3.UnitZ,
            _ => Vector3.UnitX
        };
        selected.Mesh = MeshCutter.CutPlane(WorldMesh(selected), normal, offset, keepPositive: true);
        selected.Transform = new ObjectTransform();
        return $"Cut {selected.Name} with a {axis.ToUpperInvariant()} plane at {offset:0.###} m. {selected.Mesh.Faces.Count} faces remain.";
    }

    private string CutBox(float width, float length, float height)
    {
        var selected = RequireSelection();
        var bounds = SceneGraph.WorldBounds(_ctx.Project, selected);
        selected.Mesh = MeshCutter.CutBox(WorldMesh(selected), bounds.Center, new Vector3(width, length, height));
        selected.Transform = new ObjectTransform();
        return $"Cut a {width:0.###} × {length:0.###} × {height:0.###} m opening in {selected.Name}.";
    }

    private string CutCylinder(float radius)
    {
        var selected = RequireSelection();
        var bounds = SceneGraph.WorldBounds(_ctx.Project, selected);
        selected.Mesh = MeshCutter.CutCylinder(WorldMesh(selected), bounds.Center, Vector3.UnitX, radius, MathF.Max(bounds.Size.X, 0.4f) + 0.2f);
        selected.Transform = new ObjectTransform();
        return $"Cut a cylinder of radius {radius:0.###} m through {selected.Name}.";
    }

    private string CutWheelArch(float radius)
    {
        var selected = RequireSelection();
        var bounds = SceneGraph.WorldBounds(_ctx.Project, selected);
        var y = bounds.Min.Y + bounds.Size.Y * 0.22f;
        selected.Mesh = MeshCutter.CutWheelArch(WorldMesh(selected), y, radius, radius, MathF.Max(bounds.Size.X, 0.6f) + 0.2f);
        selected.Transform = new ObjectTransform();
        return $"Cut a wheel-arch opening of radius {radius:0.###} m in {selected.Name}.";
    }

    private string CutWindow(float width, float height)
    {
        var selected = RequireSelection();
        var bounds = SceneGraph.WorldBounds(_ctx.Project, selected);
        var center = new Vector3(bounds.Center.X, bounds.Center.Y, bounds.Min.Z + bounds.Size.Z * 0.62f);
        selected.Mesh = MeshCutter.CutWindow(WorldMesh(selected), center, width, height, MathF.Max(bounds.Size.X, 0.4f) + 0.2f);
        selected.Transform = new ObjectTransform();
        return $"Cut a {width:0.###} × {height:0.###} m window opening in {selected.Name}.";
    }

    private string CabinOffset(float thickness)
    {
        var selected = RequireSelection();
        var mesh = InteriorTools.OffsetInward(WorldMesh(selected), thickness);
        var obj = AddObject("Cabin Shell", mesh);
        return $"Created {obj.Name} by offsetting {selected.Name} inward by {thickness * 1000f:0} mm.";
    }

    private string AlignGround()
    {
        var selected = RequireSelection();
        var bounds = SceneGraph.WorldBounds(_ctx.Project, selected);
        if (bounds.IsEmpty) throw new InvalidOperationException("The selected object has no bounds.");
        selected.Transform.Translation += new Vector3(0f, 0f, -bounds.Min.Z);
        return $"Aligned {selected.Name} so its lowest point sits on Z = 0.";
    }

    private string CenterX()
    {
        var selected = RequireSelection();
        var bounds = SceneGraph.WorldBounds(_ctx.Project, selected);
        if (bounds.IsEmpty) throw new InvalidOperationException("The selected object has no bounds.");
        selected.Transform.Translation += new Vector3(-bounds.Center.X, 0f, 0f);
        return $"Centered {selected.Name} on X = 0.";
    }

    private string Paint(string hex)
    {
        var selected = RequireSelection();
        selected.BaseColor = NormalizeHex(hex);
        return $"Painted {selected.Name} {selected.BaseColor}.";
    }

    private string SetGloss(float value)
    {
        var selected = RequireSelection();
        selected.Gloss = Math.Clamp(value, 0f, 1f);
        return $"Set gloss on {selected.Name} to {selected.Gloss:0.00}.";
    }

    private string SetMetallic(float value)
    {
        var selected = RequireSelection();
        selected.Metallic = Math.Clamp(value, 0f, 1f);
        return $"Set metallic on {selected.Name} to {selected.Metallic:0.00}.";
    }

    private SceneObject AddObject(string name, EditableMesh mesh)
    {
        var obj = new SceneObject
        {
            Name = SceneGraph.UniqueName(_ctx.Project, name),
            Mesh = mesh
        };
        _ctx.Project.Objects.Add(obj);
        _ctx.Select(obj);
        return obj;
    }

    private EditableMesh WorldMesh(SceneObject obj)
    {
        var mesh = obj.Mesh.Clone();
        mesh.TransformPositions(SceneGraph.WorldMatrix(_ctx.Project, obj));
        return mesh;
    }

    private static Vector3 Snap(Vector3 value, float step)
    {
        step = MathF.Max(0.001f, step);
        return new Vector3(
            MathF.Round(value.X / step) * step,
            MathF.Round(value.Y / step) * step,
            MathF.Round(value.Z / step) * step);
    }

    private static string NormalizeHex(string hex)
    {
        var text = (hex ?? "").Trim();
        if (!text.StartsWith('#')) text = "#" + text;
        if (text.Length != 7 || !text.Skip(1).All(Uri.IsHexDigit))
            throw new InvalidOperationException("Paint color must look like #3d6ea8.");
        return text.ToLowerInvariant();
    }

    private static CommandResult Ok(string message) => new() { Success = true, Message = message };
    private static CommandResult Fail(string message) => new() { Success = false, Message = message };
}
