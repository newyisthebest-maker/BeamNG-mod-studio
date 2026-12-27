// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using BMS.Blueprint;
using BMS.Core;
using BMS.Geometry;
using BMS.JBeam;
using BMS.Map;
using Silk.NET.Core.Contexts;
using Silk.NET.OpenGL;
using Gl = Silk.NET.OpenGL.GL;
using AvPoint = Avalonia.Point;

namespace BMS.Viewport;

/// <summary>
/// Hardware viewport using OpenGlControlBase and Silk.NET.
/// If OpenGL cannot start, the same camera draws a software projection so the app stays usable.
/// </summary>
public sealed partial class StudioViewport : OpenGlControlBase, ICustomHitTest
{
    private readonly CameraRig _camera = new();
    private Gl? _gl;
    private uint _program;
    private uint _lineProgram;
    private uint _texProgram;
    private uint _floorProgram;
    private uint _shadowProgram;
    private uint _backdropProgram;
    private uint _vao;
    private uint _vbo;
    private uint _ebo;
    private bool _glReady;
    private bool _useSoftware;
    private bool _gles;
    private string _renderer = "Starting viewport…";
    private bool _dragging;
    private bool _orbitDrag;
    private bool _panDrag;
    private AvPoint _press;
    private AvPoint _last;
    private int _sceneVersion = -1;
    private readonly Dictionary<string, uint> _textures = new();
    private readonly SoftwareLayer _software;
    private readonly InputLayer _input;

    public StudioViewport()
    {
        Focusable = true;
        ClipToBounds = true;
        IsHitTestVisible = true;
        _software = new SoftwareLayer(this)
        {
            IsHitTestVisible = false,
            IsVisible = false
        };
        _input = new InputLayer(this)
        {
            IsHitTestVisible = true,
            Focusable = true
        };
        VisualChildren.Add(_software);
        VisualChildren.Add(_input);
        DragDrop.SetAllowDrop(this, true);
        DragDrop.SetAllowDrop(_input, true);
        _input.AddHandler(DragDrop.DragOverEvent, (_, e) => FixtureDragOver?.Invoke(this, e));
        _input.AddHandler(DragDrop.DropEvent, (_, e) => FixtureDrop?.Invoke(this, e));
        _fallbackTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        _fallbackTimer.Tick += (_, _) =>
        {
            _fallbackTimer.Stop();
            if (!_glReady)
                EnterSoftware("CPU Software");
        };
        _redrawTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _redrawTimer.Tick += (_, _) =>
        {
            _redrawTimer.Stop();
            if (_useSoftware)
            {
                _redrawQueued = false;
                _software.InvalidateVisual();
                return;
            }
            if (!_glReady)
            {
                _redrawQueued = false;
                return;
            }
            RequestNextFrameRendering();
        };
    }

    private readonly Avalonia.Threading.DispatcherTimer _fallbackTimer;
    private readonly Avalonia.Threading.DispatcherTimer _redrawTimer;
    private readonly Stopwatch _frameClock = Stopwatch.StartNew();
    private bool _redrawQueued;
    private long _lastFrameMs;

    public BmsProject? Project { get; set; }
    public CameraRig Camera => _camera;
    public ShadingMode Shading { get; set; } = ShadingMode.Solid;
    public bool ShowGrid { get; set; } = true;
    public bool ShowAxes { get; set; } = true;
    public bool ShowLattice { get; set; }
    public Vector3[]? LatticePoints { get; set; }
    public event Action<int, Vector3>? LatticePointMoved;
    private int _latticeDrag = -1;
    public EditMode EditMode { get; set; } = EditMode.Object;
    public int SceneVersion { get; set; }
    public string RendererName => _renderer;
    public int FramesPerSecond => _fps;
    private int _fps;
    private int _framesInWindow;
    private long _fpsWindowMs;
    public event Action<string>? RendererChanged;
    public event Action<Guid?>? ObjectPicked;
    public event Action<Guid, int, bool>? VertexPicked;
    public event Action<string>? MeasurementChanged;
    public event Action? SculptStrokeStarted;
    public event Action? SculptStrokeFinished;
    public event Action? SculptCanceled;
    public event Action<string>? JBeamNodePicked;
    public event Action<string, string>? JBeamBeamPicked;
    public event Action<Vector3>? TerrainClicked;
    public event Action? TerrainStrokeStarted;
    public event Action? TerrainStrokeFinished;
    public bool MeasureMode { get; set; }
    public bool TerrainSculptMode { get; set; }
    public bool RoadClickMode { get; set; }
    public bool PropClickMode { get; set; }
    public TerrainBrush TerrainBrush { get; set; } = TerrainBrush.Raise;
    public float TerrainRadius { get; set; } = 8f;
    public float TerrainStrength { get; set; } = 1.2f;
    private bool _terrainStroke;
    private float _flattenHeight = 4f;
    public SculptBrush Brush { get; set; } = SculptBrush.Grab;
    public float BrushRadius { get; set; } = 0.35f;
    public float BrushStrength { get; set; } = 0.55f;
    public bool PushIn { get; set; }
    private bool _sculpting;
    private bool _sculptMoved;
    private Guid _sculptId;
    private Vector3 _brushCenter;
    private Vector3 _brushNormal = Vector3.UnitZ;
    private bool _brushVisible;
    private AvPoint _sculptLast;
    public IReadOnlyCollection<(Guid Id, int Index)> PokeVertices => _poke;
    private readonly HashSet<(Guid Id, int Index)> _poke = new();
    private Vector3? _measureA;
    private Vector3? _measureB;

    public void SetPokeVertices(IEnumerable<(Guid Id, int Index)> vertices)
    {
        _poke.Clear();
        foreach (var item in vertices) _poke.Add(item);
        RequestRedraw();
    }

    public void ClearMeasurement()
    {
        _measureA = null;
        _measureB = null;
        RequestRedraw();
    }

    public void FrameAll()
    {
        if (Project == null) return;
        if (Project.ShowTerrain)
        {
            FrameMap();
            return;
        }
        var bounds = SceneGraph.VehicleBounds(Project);
        if (bounds.IsEmpty)
            _camera.Frame(new Vector3(0, 0, 0.5f), 3f);
        else
            _camera.Frame(bounds.Center, MathF.Max(bounds.Diagonal * 0.5f, 0.6f));
        RequestRedraw();
    }

    public void FrameMap()
    {
        if (Project == null) return;
        Project.Map.EnsureGrid();
        var half = Project.Map.GridSize * Project.Map.SquareSize * 0.5f;
        _camera.Frame(new Vector3(0, 0, Project.Map.Sample(0, 0)), MathF.Max(half * 0.85f, 8f));
        RequestRedraw();
    }

    public void FrameSelection()
    {
        if (Project?.SelectedObject is { } selected)
        {
            var bounds = SceneGraph.WorldBounds(Project, selected);
            if (!bounds.IsEmpty)
            {
                _camera.Frame(bounds.Center, MathF.Max(bounds.Diagonal * 0.5f, 0.4f));
                RequestRedraw();
                return;
            }
        }
        FrameAll();
    }

    private void NoteFrame()
    {
        _framesInWindow++;
        var now = _frameClock.ElapsedMilliseconds;
        if (_fpsWindowMs == 0) _fpsWindowMs = now;
        if (now - _fpsWindowMs < 500) return;
        _fps = (int)Math.Round(_framesInWindow * 1000.0 / Math.Max(1, now - _fpsWindowMs));
        _framesInWindow = 0;
        _fpsWindowMs = now;
    }

    public void RequestRedraw()
    {
        if (_useSoftware)
        {
            _software.InvalidateVisual();
            return;
        }
        if (_glReady)
            RequestNextFrameRendering();
    }

    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    protected override Size MeasureOverride(Size availableSize)
    {
        _software.Measure(availableSize);
        _input.Measure(availableSize);
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _software.Arrange(new Rect(finalSize));
        _input.Arrange(new Rect(finalSize));
        return base.ArrangeOverride(finalSize);
    }

    private void EnterSoftware(string renderer)
    {
        _glReady = false;
        _useSoftware = true;
        _renderer = renderer;
        _software.IsVisible = true;
        _software.IsHitTestVisible = false;
        RendererChanged?.Invoke(_renderer);
        _software.InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _fallbackTimer.Start();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            _gl = Gl.GetApi(new AvaloniaNativeContext(gl));
            var version = _gl.GetStringS(StringName.Version) ?? "";
            _gles = version.Contains("OpenGL ES", StringComparison.OrdinalIgnoreCase);
            _program = CompileProgram(MeshVertexShader, MeshFragmentShader);
            _lineProgram = CompileProgram(LineVertexShader, LineFragmentShader);
            _texProgram = CompileProgram(TexVertexShader, TexFragmentShader);
            _floorProgram = CompileProgram(FloorVertexShader, FloorFragmentShader);
            _shadowProgram = CompileProgram(FloorVertexShader, ShadowFragmentShader);
            _backdropProgram = CompileProgram(BackdropVertexShader, BackdropFragmentShader);
            _vao = _gl.GenVertexArray();
            _vbo = _gl.GenBuffer();
            _ebo = _gl.GenBuffer();
            if (!_gles)
                _gl.Enable(EnableCap.Multisample);
            _glReady = true;
            _useSoftware = false;
            _software.IsVisible = false;
            _software.IsHitTestVisible = false;
            _input.IsHitTestVisible = true;
            var renderer = _gl.GetStringS(StringName.Renderer);
            _renderer = string.IsNullOrWhiteSpace(renderer) ? (gl.Renderer ?? "") : renderer;
            if (string.IsNullOrWhiteSpace(_renderer))
                _renderer = _gles ? "OpenGL ES" : "OpenGL";
            RendererChanged?.Invoke(_renderer);
            _fallbackTimer.Stop();
            RequestNextFrameRendering();
        }
        catch (Exception ex)
        {
            EnterSoftware("CPU Software (" + ex.Message + ")");
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (_gl == null) return;
        foreach (var tex in _textures.Values)
            _gl.DeleteTexture(tex);
        _textures.Clear();
        ReleaseGpuCache();
        if (_program != 0) _gl.DeleteProgram(_program);
        if (_lineProgram != 0) _gl.DeleteProgram(_lineProgram);
        if (_texProgram != 0) _gl.DeleteProgram(_texProgram);
        if (_floorProgram != 0) _gl.DeleteProgram(_floorProgram);
        if (_shadowProgram != 0) _gl.DeleteProgram(_shadowProgram);
        if (_backdropProgram != 0) _gl.DeleteProgram(_backdropProgram);
        if (_vbo != 0) _gl.DeleteBuffer(_vbo);
        if (_ebo != 0) _gl.DeleteBuffer(_ebo);
        if (_vao != 0) _gl.DeleteVertexArray(_vao);
        _gl.Dispose();
        _gl = null;
        _glReady = false;
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (!_glReady || _gl == null || _useSoftware) return;
        _redrawQueued = false;
        _lastFrameMs = _frameClock.ElapsedMilliseconds;
        NoteFrame();
        try
        {
            DrawGl(fb);
        }
        catch (Exception ex)
        {
            // A single GLES/desktop frame error must not drop the viewport onto the CPU rasterizer.
            _renderer = (string.IsNullOrWhiteSpace(_renderer) ? "OpenGL" : _renderer) + " · " + ex.Message;
            RendererChanged?.Invoke(_renderer);
        }
        if (_glReady && !_useSoftware)
            RequestNextFrameRendering();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        BeginPointer(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        DragPointer(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        EndPointer(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ClearBrushHover();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ZoomPointer(e);
    }

    private void BeginPointer(PointerPressedEventArgs e)
    {
        Focus();
        var p = e.GetCurrentPoint(this);
        _press = p.Position;
        _last = p.Position;
        _dragging = true;
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _orbitDrag = p.Properties.IsRightButtonPressed && !shift;
        _panDrag = p.Properties.IsMiddleButtonPressed || (p.Properties.IsRightButtonPressed && shift);
        e.Pointer.Capture(this);
        if ((FixturePlaceMode || FixtureDragMode) && p.Properties.IsRightButtonPressed)
        {
            FixturePlaceCanceled?.Invoke();
            e.Pointer.Capture(null);
            _dragging = false;
            return;
        }
        if (ShowLattice && p.Properties.IsLeftButtonPressed && !_orbitDrag && !_panDrag && TryPickLattice(p.Position, out var latticeIndex))
        {
            _latticeDrag = latticeIndex;
        }
        else if (FixturePlaceMode || FixtureDragMode)
        {
            // Fixture placement uses click and drag-on-body, not mold sculpt.
        }
        else if (EditMode == EditMode.Mold && p.Properties.IsLeftButtonPressed && !_orbitDrag && !_panDrag && !MeasureMode)
            BeginSculpt(p.Position, shift);
        else if (TerrainSculptMode && p.Properties.IsLeftButtonPressed && !_orbitDrag && !_panDrag && !RoadClickMode && !PropClickMode)
            BeginTerrainStroke(p.Position);
    }

    private void DragPointer(PointerEventArgs e)
    {
        var hover = e.GetCurrentPoint(this);
        if (_latticeDrag >= 0 && _dragging && LatticePoints != null && _latticeDrag < LatticePoints.Length)
        {
            if (ScreenPointToRay(hover.Position, out var origin, out var direction))
            {
                var current = LatticePoints[_latticeDrag];
                var forward = _camera.GetFrame().Forward;
                var denom = Vector3.Dot(direction, forward);
                if (MathF.Abs(denom) > 1e-4f)
                {
                    var t = Vector3.Dot(current - origin, forward) / denom;
                    if (t > 0f)
                    {
                        var hit = origin + direction * t;
                        LatticePoints[_latticeDrag] = hit;
                        LatticePointMoved?.Invoke(_latticeDrag, hit);
                        RequestRedraw();
                    }
                }
            }
            return;
        }
        var cameraDrag = _dragging && (_orbitDrag || _panDrag);
        if (!cameraDrag && EditMode == EditMode.Mold)
            UpdateBrushHover(hover.Position);
        if (!cameraDrag && (FixturePlaceMode || FixtureDragMode))
        {
            if (TryPlacePoint(hover.Position, out var hoverPoint, out var hoverNormal, out _))
            {
                if (FixtureDragMode && _dragging && hover.Properties.IsLeftButtonPressed && !_orbitDrag && !_panDrag)
                {
                    FixtureDragged?.Invoke(hoverPoint, hoverNormal);
                    return;
                }
                FixtureHovered?.Invoke(hoverPoint, hoverNormal);
                if (PreviewMoved())
                    RequestRedraw();
            }
            else
                FixtureHoverMissed?.Invoke();
        }

        if (!_dragging) return;
        var p = hover;
        var dx = (float)(p.Position.X - _last.X);
        var dy = (float)(p.Position.Y - _last.Y);
        _last = p.Position;
        var moved = Math.Abs(p.Position.X - _press.X) + Math.Abs(p.Position.Y - _press.Y);

        if (_sculpting)
        {
            ContinueSculpt(p.Position, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }
        if (_terrainStroke)
        {
            ContinueTerrainStroke(p.Position);
            return;
        }

        if (moved < 3) return;

        if (_panDrag || (_camera.IsOrthographic && _orbitDrag))
            _camera.Pan(dx, dy, (float)Bounds.Height);
        else if (_orbitDrag)
            _camera.Orbit(dx, dy);
        else
            return;
        RequestRedraw();
    }

    private void EndPointer(PointerReleasedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        var moved = Math.Abs(p.Position.X - _press.X) + Math.Abs(p.Position.Y - _press.Y);
        _dragging = false;
        _latticeDrag = -1;
        e.Pointer.Capture(null);
        if (_sculpting)
        {
            EndSculpt();
            return;
        }
        if (_terrainStroke)
        {
            _terrainStroke = false;
            TerrainStrokeFinished?.Invoke();
            return;
        }
        if (moved < 4 && e.InitialPressMouseButton == MouseButton.Left)
        {
            if ((RoadClickMode || PropClickMode) && TryTerrainHit(p.Position, out var roadHit))
            {
                TerrainClicked?.Invoke(roadHit);
                return;
            }
            if (Project?.ShowJBeam == true && TryPickJBeam(p.Position))
                return;
            if (FixturePlaceMode)
            {
                if (TryPlacePoint(p.Position, out var placePoint, out var placeNormal, out _))
                    FixturePlaced?.Invoke(placePoint, placeNormal);
                else
                    FixtureHoverMissed?.Invoke();
                return;
            }
            Pick(p.Position, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
    }

    private void ZoomPointer(PointerWheelEventArgs e)
    {
        _camera.Zoom((float)e.Delta.Y);
        RequestRedraw();
        e.Handled = true;
    }

    private void Pick(AvPoint position, bool additive)
    {
        if (Project == null) return;
        var aspect = (float)(Bounds.Width / Math.Max(1, Bounds.Height));
        var nx = (float)(position.X / Math.Max(1, Bounds.Width) * 2 - 1);
        var ny = (float)(1 - position.Y / Math.Max(1, Bounds.Height) * 2);

        if (MeasureMode)
        {
            if (TryPickPoint(position, aspect, out var point))
            {
                if (_measureA == null || _measureB != null)
                {
                    _measureA = point;
                    _measureB = null;
                    MeasurementChanged?.Invoke("Measure: click a second point.");
                }
                else
                {
                    _measureB = point;
                    var meters = Vector3.Distance(_measureA.Value, point);
                    MeasurementChanged?.Invoke($"Distance {meters:0.###} m  ({meters * 1000f:0.#} mm).");
                }
                RequestRedraw();
            }
            return;
        }

        if (EditMode == EditMode.Vertex)
        {
            var best = 14f;
            Guid bestId = Guid.Empty;
            var bestIndex = -1;
            foreach (var obj in Project.Objects)
            {
                if (!SceneGraph.IsEffectivelyVisible(Project, obj)) continue;
                if (Project.SelectedObject != null && obj.Id != Project.SelectedObject.Id) continue;
                var world = SceneGraph.WorldMatrix(Project, obj);
                for (var i = 0; i < obj.Mesh.Vertices.Count; i++)
                {
                    var wp = Vector3.Transform(obj.Mesh.Vertices[i].Position, world);
                    if (!_camera.Project(wp, aspect, out var ndc)) continue;
                    var sx = (ndc.X * 0.5f + 0.5f) * (float)Bounds.Width;
                    var sy = (0.5f - ndc.Y * 0.5f) * (float)Bounds.Height;
                    var d = MathF.Sqrt((sx - (float)position.X) * (sx - (float)position.X) + (sy - (float)position.Y) * (sy - (float)position.Y));
                    if (d < best)
                    {
                        best = d;
                        bestId = obj.Id;
                        bestIndex = i;
                    }
                }
            }
            if (bestIndex >= 0)
            {
                VertexPicked?.Invoke(bestId, bestIndex, additive);
                return;
            }
        }

        var ray = _camera.PointerRay(nx, ny, aspect);
        Guid? hit = null;
        var bestT = float.MaxValue;
        foreach (var obj in Project.Objects)
        {
            if (!SceneGraph.IsEffectivelyVisible(Project, obj) || obj.Mesh.Faces.Count == 0) continue;
            var world = SceneGraph.WorldMatrix(Project, obj);
            if (RaycastObject(obj, world, ray.Origin, ray.Direction, out var t, out _) && t < bestT)
            {
                bestT = t;
                hit = obj.Id;
            }
        }
        ObjectPicked?.Invoke(hit);
    }

    private bool TryPickPoint(AvPoint position, float aspect, out Vector3 point)
    {
        point = default;
        if (Project == null) return false;
        var best = 16f;
        var found = false;
        foreach (var obj in Project.Objects)
        {
            if (!SceneGraph.IsEffectivelyVisible(Project, obj)) continue;
            var world = SceneGraph.WorldMatrix(Project, obj);
            foreach (var vertex in obj.Mesh.Vertices)
            {
                var wp = Vector3.Transform(vertex.Position, world);
                if (!_camera.Project(wp, aspect, out var ndc)) continue;
                var sx = (ndc.X * 0.5f + 0.5f) * (float)Bounds.Width;
                var sy = (0.5f - ndc.Y * 0.5f) * (float)Bounds.Height;
                var d = MathF.Sqrt((sx - (float)position.X) * (sx - (float)position.X) + (sy - (float)position.Y) * (sy - (float)position.Y));
                if (d < best)
                {
                    best = d;
                    point = wp;
                    found = true;
                }
            }
        }
        return found;
    }

    private unsafe void DrawGl(int fb)
    {
        var gl = _gl!;
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
        var scaling = VisualRoot?.RenderScaling ?? 1.0;
        var width = Math.Max(1, (int)(Bounds.Width * scaling));
        var height = Math.Max(1, (int)(Bounds.Height * scaling));
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
        gl.Enable(EnableCap.CullFace);
        gl.CullFace(TriangleFace.Back);
        gl.FrontFace(FrontFaceDirection.Ccw);
        if (!_gles)
            gl.Enable(EnableCap.Multisample);
        gl.ClearColor(0.137f, 0.153f, 0.184f, 1f);
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        DrawBackdrop();

        var aspect = width / (float)height;
        _ = aspect;
        var viewProj = BuildViewProj();
        var frame = _camera.GetFrame();
        var clip = ClipPlane();

        DrawStudioFloor(viewProj);
        if (ShowGrid) DrawGrid(viewProj);
        if (ShowAxes) DrawAxes(viewProj);
        if (ShowLattice) DrawLattice(viewProj);
        DrawBlueprints(viewProj);

        if (Project == null)
        {
            DrawFixturePreview(viewProj);
            return;
        }
        if (Shading != ShadingMode.Wireframe && Shading != ShadingMode.XRay)
            DrawMaterialBatches(viewProj, frame.Eye, clip);
        foreach (var passGlass in new[] { false, true })
        {
            foreach (var obj in Project.Objects)
            {
                if (!SceneGraph.IsEffectivelyVisible(Project, obj) || obj.Mesh.Faces.Count == 0) continue;
                var glass = obj.Category.ToString() == "Window" || obj.Surface == "Glass";
                if (glass != passGlass) continue;
                var selected = obj.Selected;
                if (Shading != ShadingMode.Wireframe && !IsBatched(obj))
                    DrawMeshSolid(obj, viewProj, frame.Eye, clip, selected);
                if (Shading == ShadingMode.Wireframe)
                    DrawMeshEdges(obj, viewProj, selected);
                if (selected && EditMode == EditMode.Vertex)
                    DrawSelectedVertices(obj, viewProj);
            }
        }
        DrawFixturePreview(viewProj);
        DrawPokeHighlights(viewProj);
        DrawGuides(viewProj);
        DrawMeasurement(viewProj);
        DrawBrushRing(viewProj);
        DrawTerrainGl(viewProj);
        DrawJBeamGl(viewProj);
        _ = _sceneVersion;
        _sceneVersion = SceneVersion;
    }

    private unsafe void DrawMeshSolid(SceneObject obj, float[] viewProj, Vector3 eye, Vector4 clip, bool selected)
    {
        DrawCachedSolid(obj, viewProj, eye, clip, selected);
    }

    private unsafe void DrawMeshEdges(SceneObject obj, float[] viewProj, bool selected)
    {
        DrawCachedEdges(obj, viewProj, selected);
    }

    private unsafe void DrawSelectedVertices(SceneObject obj, float[] viewProj)
    {
        var gl = _gl!;
        var world = SceneGraph.WorldMatrix(Project!, obj);
        var verts = new List<float>();
        foreach (var v in obj.Mesh.Vertices)
        {
            if (!v.Selected) continue;
            AddLine(verts, Vector3.Transform(v.Position, world), new Vector3(1f, 0.85f, 0.2f));
        }
        if (verts.Count == 0) return;
        gl.UseProgram(_lineProgram);
        SetMatrix(_lineProgram, "uViewProj", viewProj);
        if (!_gles)
            gl.Enable(EnableCap.ProgramPointSize);
        UploadLines(verts);
        gl.DrawArrays(PrimitiveType.Points, 0, (uint)(verts.Count / 6));
    }

    private void DrawGrid(float[] viewProj)
    {
        var verts = new List<float>();
        const int extent = 12;
        for (var i = -extent; i <= extent; i++)
        {
            var major = i == 0;
            var c = major ? new Vector3(0.28f, 0.32f, 0.38f) : new Vector3(0.18f, 0.20f, 0.24f);
            AddLine(verts, new Vector3(i, -extent, 0), c);
            AddLine(verts, new Vector3(i, extent, 0), c);
            AddLine(verts, new Vector3(-extent, i, 0), c);
            AddLine(verts, new Vector3(extent, i, 0), c);
        }
        DrawLines(verts, viewProj);
    }

    private void DrawLattice(float[] viewProj)
    {
        if (LatticePoints == null || LatticePoints.Length < 27) return;
        var verts = new List<float>();
        var line = new Vector3(1f, 0.55f, 0.18f);
        int Index(int u, int v, int w) => u + v * 3 + w * 9;
        for (var w = 0; w < 3; w++)
        for (var v = 0; v < 3; v++)
        for (var u = 0; u < 3; u++)
        {
            var i = Index(u, v, w);
            if (u < 2) AddSegment(verts, LatticePoints[i], LatticePoints[Index(u + 1, v, w)], line);
            if (v < 2) AddSegment(verts, LatticePoints[i], LatticePoints[Index(u, v + 1, w)], line);
            if (w < 2) AddSegment(verts, LatticePoints[i], LatticePoints[Index(u, v, w + 1)], line);
        }
        DrawLines(verts, viewProj);
    }

    private void AddSegment(List<float> verts, Vector3 a, Vector3 b, Vector3 color)
    {
        AddLine(verts, a, color);
        AddLine(verts, b, color);
    }

    private bool TryPickLattice(AvPoint position, out int index)
    {
        index = -1;
        if (LatticePoints == null) return false;
        var aspect = (float)(Math.Max(1.0, Bounds.Width) / Math.Max(1.0, Bounds.Height));
        var best = 14.0;
        for (var i = 0; i < LatticePoints.Length; i++)
        {
            if (!_camera.Project(LatticePoints[i], aspect, out var ndc)) continue;
            var sx = (ndc.X * 0.5 + 0.5) * Bounds.Width;
            var sy = (0.5 - ndc.Y * 0.5) * Bounds.Height;
            var d = Math.Sqrt((sx - position.X) * (sx - position.X) + (sy - position.Y) * (sy - position.Y));
            if (d >= best) continue;
            best = d;
            index = i;
        }
        return index >= 0;
    }

    private void DrawAxes(float[] viewProj)
    {
        var verts = new List<float>();
        AddLine(verts, Vector3.Zero, new Vector3(0.90f, 0.25f, 0.25f));
        AddLine(verts, new Vector3(1.2f, 0, 0), new Vector3(0.90f, 0.25f, 0.25f));
        AddLine(verts, Vector3.Zero, new Vector3(0.30f, 0.80f, 0.35f));
        AddLine(verts, new Vector3(0, 1.2f, 0), new Vector3(0.30f, 0.80f, 0.35f));
        AddLine(verts, Vector3.Zero, new Vector3(0.30f, 0.55f, 0.95f));
        AddLine(verts, new Vector3(0, 0, 1.2f), new Vector3(0.30f, 0.55f, 0.95f));
        DrawLines(verts, viewProj);
    }

    private unsafe void DrawLines(List<float> verts, float[] viewProj)
    {
        if (verts.Count == 0 || _gl == null) return;
        _gl.UseProgram(_lineProgram);
        SetMatrix(_lineProgram, "uViewProj", viewProj);
        UploadLines(verts);
        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)(verts.Count / 6));
    }

    private unsafe void DrawBlueprints(float[] viewProj)
    {
        if (Project?.Blueprint == null || !Project.ShowBlueprint || !Project.Blueprint.IsCalibrated || _gl == null)
            return;
        var sheet = Project.Blueprint;
        var length = (float)(sheet.LengthMm / 1000.0);
        var width = (float)(sheet.WidthMm / 1000.0);
        var height = (float)(sheet.HeightMm / 1000.0);

        foreach (var view in sheet.Views)
        {
            if (!view.Visible || view.ProcessedPng.Length == 0) continue;
            var tex = GetTexture(view);
            var (center, axisU, axisV, sizeU, sizeV) = PlaneFor(view.Kind, length, width, height);
            if (view.FlipU) axisU = -axisU;
            if (view.FlipV) axisV = -axisV;
            DrawTexturedQuad(viewProj, tex, center, axisU, axisV, sizeU, sizeV);
        }

        if (sheet.WheelbaseMm > 0 && sheet.Find(BlueprintViewKind.Side)?.Visible == true)
        {
            var half = (float)(sheet.WheelbaseMm / 2000.0);
            var marks = new List<float>();
            var c = new Vector3(0.95f, 0.8f, 0.2f);
            AddLine(marks, new Vector3(0, -half, 0), c);
            AddLine(marks, new Vector3(0, -half, 0.35f), c);
            AddLine(marks, new Vector3(0, half, 0), c);
            AddLine(marks, new Vector3(0, half, 0.35f), c);
            DrawLines(marks, viewProj);
        }
    }

    private static (Vector3 Center, Vector3 AxisU, Vector3 AxisV, float SizeU, float SizeV) PlaneFor(
        BlueprintViewKind kind, float length, float width, float height)
    {
        return kind switch
        {
            // Side image: left is the nose (-Y), up is +Z.
            BlueprintViewKind.Side => (new Vector3(0, 0, height * 0.5f), Vector3.UnitY, Vector3.UnitZ, length, height),
            // Front image: viewed from -Y, image left is -X.
            BlueprintViewKind.Front => (new Vector3(0, -length * 0.5f, height * 0.5f), Vector3.UnitX, Vector3.UnitZ, width, height),
            // Rear image: viewed from +Y, image left is +X.
            BlueprintViewKind.Rear => (new Vector3(0, length * 0.5f, height * 0.5f), -Vector3.UnitX, Vector3.UnitZ, width, height),
            // Top image: left is the nose, image up is +X.
            _ => (new Vector3(0, 0, 0.002f), Vector3.UnitY, Vector3.UnitX, length, width)
        };
    }

    private unsafe void DrawTexturedQuad(float[] viewProj, uint tex, Vector3 center, Vector3 axisU, Vector3 axisV, float sizeU, float sizeV)
    {
        var gl = _gl!;
        Vector3 Corner(float u, float v) => center + axisU * ((u - 0.5f) * sizeU) + axisV * ((0.5f - v) * sizeV);
        // Two triangles. v=0 is the top of the image.
        var corners = new (Vector3 P, float U, float V)[]
        {
            (Corner(0, 0), 0, 0), (Corner(1, 0), 1, 0), (Corner(1, 1), 1, 1),
            (Corner(0, 0), 0, 0), (Corner(1, 1), 1, 1), (Corner(0, 1), 0, 1)
        };
        var data = new float[corners.Length * 5];
        for (var i = 0; i < corners.Length; i++)
        {
            data[i * 5] = corners[i].P.X;
            data[i * 5 + 1] = corners[i].P.Y;
            data[i * 5 + 2] = corners[i].P.Z;
            data[i * 5 + 3] = corners[i].U;
            data[i * 5 + 4] = corners[i].V;
        }

        gl.UseProgram(_texProgram);
        SetMatrix(_texProgram, "uViewProj", viewProj);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        gl.DepthMask(false);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, tex);
        gl.Uniform1(gl.GetUniformLocation(_texProgram, "uTex"), 0);

        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* p = data)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 5 * sizeof(float), (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 5 * sizeof(float), (void*)(3 * sizeof(float)));
        gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    private unsafe uint GetTexture(BlueprintView view)
    {
        var key = view.Kind + ":" + view.ProcessedPng.Length + ":" + view.X + ":" + view.Y + ":" + Project!.Blueprint!.WatermarkThreshold;
        if (_textures.TryGetValue(key, out var existing)) return existing;
        using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(view.ProcessedPng);
        var pixels = new byte[image.Width * image.Height * 4];
        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var i = (y * image.Width + x) * 4;
                    pixels[i] = row[x].R;
                    pixels[i + 1] = row[x].G;
                    pixels[i + 2] = row[x].B;
                    pixels[i + 3] = row[x].A;
                }
            }
        });
        var tex = _gl!.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, tex);
        fixed (byte* p = pixels)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba, (uint)image.Width, (uint)image.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        }
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        _textures[key] = tex;
        return tex;
    }

    private Vector4 ClipPlane()
    {
        if (Project == null) return Vector4.Zero;
        if (Project.HalfCarCutaway)
            return new Vector4(1, 0, 0, 0);
        if (Project.Cutaway <= 0.001) return Vector4.Zero;
        var bounds = SceneGraph.VehicleBounds(Project);
        if (bounds.IsEmpty) return Vector4.Zero;
        var t = (float)Math.Clamp(Project.Cutaway, 0, 1);
        var planeX = bounds.Max.X - t * (bounds.Max.X - bounds.Min.X);
        // Discard fragments with x > planeX.
        return new Vector4(1, 0, 0, planeX);
    }

    private bool IsClipped(Vector3 world, Vector4 clip)
    {
        if (Project?.HalfCarCutaway == true) return world.X > 0f;
        if (clip.X * clip.X + clip.Y * clip.Y + clip.Z * clip.Z < 0.5f) return false;
        return Vector3.Dot(world, new Vector3(clip.X, clip.Y, clip.Z)) > clip.W;
    }

    private Vector3 GuideSeat()
    {
        var seat = new Vector3(0.35f, 0.15f, 0.32f);
        if (Project == null) return seat;
        var body = Project.Objects.FirstOrDefault(o => o.Category.ToString() == "BodyShell");
        if (body == null) return seat;
        var bounds = SceneGraph.WorldBounds(Project, body);
        if (bounds.IsEmpty) return seat;
        return new Vector3(MathF.Min(0.38f, bounds.Size.X * 0.18f), bounds.Center.Y + bounds.Size.Y * 0.05f, bounds.Min.Z + 0.32f);
    }

    private float? RoofCutZ(SceneObject obj)
    {
        if (Project?.HideRoof != true || obj.Category.ToString() != "BodyShell") return null;
        var bounds = SceneGraph.WorldBounds(Project, obj);
        if (bounds.IsEmpty) return null;
        return bounds.Min.Z + bounds.Size.Z * 0.72f;
    }

    private void DrawPokeHighlights(float[] viewProj)
    {
        if (Project?.ShowPokeHighlights != true || _poke.Count == 0 || _gl == null) return;
        var verts = new List<float>();
        foreach (var obj in Project.Objects)
        {
            var world = SceneGraph.WorldMatrix(Project, obj);
            foreach (var (id, index) in _poke)
            {
                if (id != obj.Id || (uint)index >= (uint)obj.Mesh.Vertices.Count) continue;
                AddLine(verts, Vector3.Transform(obj.Mesh.Vertices[index].Position, world), new Vector3(1f, 0.12f, 0.12f));
            }
        }
        if (verts.Count == 0) return;
        _gl.UseProgram(_lineProgram);
        SetMatrix(_lineProgram, "uViewProj", viewProj);
        if (!_gles)
            _gl.Enable(EnableCap.ProgramPointSize);
        UploadLines(verts);
        _gl.DrawArrays(PrimitiveType.Points, 0, (uint)(verts.Count / 6));
    }

    private void DrawGuides(float[] viewProj)
    {
        if (Project?.ShowErgonomicGuides != true) return;
        var seat = GuideSeat();
        var verts = new List<float>();
        var color = new Vector3(0.45f, 0.85f, 0.95f);
        foreach (var (a, b) in InteriorTools.ErgonomicGuides(seat, Project.GuideScale))
        {
            AddLine(verts, a, color);
            AddLine(verts, b, color);
        }
        DrawLines(verts, viewProj);
    }

    private void DrawMeasurement(float[] viewProj)
    {
        if (_measureA is not Vector3 a || _measureB is not Vector3 b) return;
        var verts = new List<float>();
        var color = new Vector3(1f, 0.85f, 0.2f);
        AddLine(verts, a, color);
        AddLine(verts, b, color);
        DrawLines(verts, viewProj);
    }

    public Control HitTarget => _input;
    public EditableMesh? PreviewMesh { get; set; }
    public EditableMesh? PreviewMirrorMesh { get; set; }
    public Vector3 PreviewPosition { get; set; }
    public Vector3 PreviewMirrorPosition { get; set; }
    public Vector3 PreviewNormal { get; set; } = Vector3.UnitZ;
    public Vector3 PreviewRotation { get; set; }
    public Vector3 PreviewMirrorRotation { get; set; }
    public Guid LastPlaceHitId { get; private set; }
    public bool FixturePlaceMode { get; set; }
    public bool FixtureDragMode { get; set; }
    public event Action<Vector3, Vector3>? FixturePlaced;
    public event Action<Vector3, Vector3>? FixtureHovered;
    public event Action<Vector3, Vector3>? FixtureDragged;
    public event Action? FixtureHoverMissed;
    public event Action? FixturePlaceCanceled;
    public event EventHandler<DragEventArgs>? FixtureDragOver;
    public event EventHandler<DragEventArgs>? FixtureDrop;

    public bool TryRaycast(AvPoint position, out Vector3 point, out Vector3 normal, out Guid id)
    {
        point = default;
        normal = Vector3.UnitZ;
        id = Guid.Empty;
        if (Project == null) return false;
        LastPlaceHitId = Guid.Empty;
        // Pointer positions are DIPs in 0..Bounds. Do not multiply by RenderScaling.
        if (!ScreenPointToRay(position, out var origin, out var direction)) return false;
        var bestT = float.MaxValue;
        var hit = false;
        foreach (var obj in Project.Objects.OrderBy(o => BodyHitRank(o)))
        {
            if (!CanMountFixture(Project, obj) || !IsBodySurface(obj)) continue;
            var world = SceneGraph.WorldMatrix(Project, obj);
            if (!RaycastWorld(obj, world, origin, direction, out var t, out var n) || t >= bestT) continue;
            bestT = t;
            point = origin + direction * t;
            normal = n;
            if (Vector3.Dot(normal, -direction) < 0f) normal = -normal;
            id = obj.Id;
            LastPlaceHitId = obj.Id;
            hit = true;
        }
        return hit;
    }

    public bool TryBodySurface(Guid bodyId, Vector3 origin, Vector3 direction, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = Vector3.UnitZ;
        if (Project == null) return false;
        var bestT = float.MaxValue;
        var hit = false;
        foreach (var obj in Project.Objects)
        {
            if (bodyId != Guid.Empty && obj.Id != bodyId) continue;
            if (!CanMountFixture(Project, obj) || !IsBodySurface(obj)) continue;
            var world = SceneGraph.WorldMatrix(Project, obj);
            if (!Matrix4x4.Invert(world, out var inverse)) continue;
            var localOrigin = Vector3.Transform(origin, inverse);
            var localDir = Vector3.TransformNormal(direction, inverse);
            if (localDir.LengthSquared() < 1e-12f) continue;
            if (!_accel.TryGetValue(obj.Id, out var accel) || accel.Version != obj.Mesh.Version)
            {
                accel = MeshAccel.Build(obj.Mesh);
                _accel[obj.Id] = accel;
            }
            if (!accel.Raycast(localOrigin, localDir, out var localT, out var localN)) continue;
            var localHit = localOrigin + localDir * localT;
            var worldHit = Vector3.Transform(localHit, world);
            var t = Vector3.Dot(worldHit - origin, direction) / MathF.Max(direction.LengthSquared(), 1e-8f);
            if (t <= 0f || t >= bestT) continue;
            bestT = t;
            point = worldHit;
            normal = Vector3.TransformNormal(localN, world);
            if (normal.LengthSquared() > 1e-10f) normal = Vector3.Normalize(normal);
            if (Vector3.Dot(normal, -direction) < 0f) normal = -normal;
            hit = true;
        }
        return hit;
    }

    /// <summary>
    /// Shared camera matrices for drawing and picking. System.Numerics uses row vectors
    /// (v * view * proj). GLSL uses column vectors, so the uploaded matrix is the transpose
    /// written by ToArray and matches proj * view * v.
    /// </summary>
    public void ComputeCameraMatrices(double width, double height, out Matrix4x4 view, out Matrix4x4 proj)
    {
        var aspect = (float)(Math.Max(width, 1.0) / Math.Max(height, 1.0));
        var frame = _camera.GetFrame();
        view = Matrix4x4.CreateLookAt(frame.Eye, frame.Eye + frame.Forward, frame.Up);
        if (_camera.IsOrthographic)
        {
            var halfH = _camera.OrthoHeight * 0.5f;
            proj = Matrix4x4.CreateOrthographic(halfH * 2f * aspect, halfH * 2f, -200f, 200f);
        }
        else
        {
            proj = Matrix4x4.CreatePerspectiveFieldOfView(_camera.FovDegrees * MathF.PI / 180f, aspect, 0.05f, 400f);
        }
    }

    /// <summary>Unprojects a viewport DIP point with the same matrices OnOpenGlRender draws.</summary>
    public bool ScreenPointToRay(AvPoint position, out Vector3 origin, out Vector3 direction)
    {
        origin = default;
        direction = -Vector3.UnitY;
        var width = Math.Max(1.0, Bounds.Width);
        var height = Math.Max(1.0, Bounds.Height);
        if (width <= 0 || height <= 0) return false;
        if (position.X < 0 || position.Y < 0 || position.X > width || position.Y > height) return false;
        var ndcX = 2f * (float)(position.X / width) - 1f;
        var ndcY = 1f - 2f * (float)(position.Y / height);
        ComputeCameraMatrices(width, height, out var view, out var proj);
        // Row-vector clip = world * view * proj. Invert that product, not proj * view.
        if (!Matrix4x4.Invert(view * proj, out var invVP)) return false;
        if (!Unproject(invVP, ndcX, ndcY, -1f, out var near) || !Unproject(invVP, ndcX, ndcY, 1f, out var far))
            return false;
        direction = far - near;
        if (direction.LengthSquared() < 1e-12f) return false;
        direction = Vector3.Normalize(direction);
        origin = near;
        return true;
    }

    private static bool Unproject(Matrix4x4 inverseViewProj, float ndcX, float ndcY, float ndcZ, out Vector3 world)
    {
        world = default;
        var clip = Vector4.Transform(new Vector4(ndcX, ndcY, ndcZ, 1f), inverseViewProj);
        if (MathF.Abs(clip.W) < 1e-8f) return false;
        world = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        return float.IsFinite(world.X) && float.IsFinite(world.Y) && float.IsFinite(world.Z);
    }

    /// <summary>Raycast the live drag point onto the car body. Preview meshes are assigned by the window.</summary>
    public bool UpdateLiveFixturePreview(AvPoint pt, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = Vector3.UnitZ;
        if (HitTarget.Bounds.Width <= 0 || HitTarget.Bounds.Height <= 0) return false;
        if (pt.X < 0 || pt.Y < 0 || pt.X > HitTarget.Bounds.Width || pt.Y > HitTarget.Bounds.Height) return false;
        if (!TryPlacePoint(pt, out point, out normal, out _)) return false;
        RequestRedraw();
        return true;
    }

    /// <summary>Keep the placed fixture on the GPU after the drag ends.</summary>
    public void CommitLiveFixturePreview()
    {
        PreviewMesh = null;
        PreviewMirrorMesh = null;
        RequestRedraw();
    }

    private bool RaycastWorld(SceneObject obj, Matrix4x4 world, Vector3 origin, Vector3 direction, out float t, out Vector3 normal)
    {
        t = float.MaxValue;
        normal = Vector3.UnitZ;
        if (!Matrix4x4.Invert(world, out var inverse)) return false;
        var localOrigin = Vector3.Transform(origin, inverse);
        var localDir = Vector3.TransformNormal(direction, inverse);
        if (localDir.LengthSquared() < 1e-12f) return false;
        if (!_accel.TryGetValue(obj.Id, out var accel) || accel.Version != obj.Mesh.Version)
        {
            accel = MeshAccel.Build(obj.Mesh);
            _accel[obj.Id] = accel;
        }
        if (!accel.Raycast(localOrigin, localDir, out var localT, out var localN)) return false;
        var localHit = localOrigin + localDir * localT;
        var worldHit = Vector3.Transform(localHit, world);
        t = Vector3.Dot(worldHit - origin, direction) / MathF.Max(direction.LengthSquared(), 1e-8f);
        if (t <= 0f) return false;
        normal = Vector3.TransformNormal(localN, world);
        if (normal.LengthSquared() > 1e-10f) normal = Vector3.Normalize(normal);
        return true;
    }

    private static int BodyHitRank(SceneObject obj)
    {
        if (obj.Category == BMS.Components.ComponentCategory.BodyShell) return 0;
        if (obj.Name.Contains("body_paint", StringComparison.OrdinalIgnoreCase)) return 0;
        if (obj.Name.Contains("wheel_well", StringComparison.OrdinalIgnoreCase)) return 2;
        return 1;
    }

    private static bool IsBodySurface(SceneObject obj)
    {
        if (!string.IsNullOrWhiteSpace(obj.FixtureId)) return false;
        if (obj.Surface == "Glass" || obj.Category.ToString() == "Window") return false;
        var category = obj.Category.ToString();
        return category is not ("Wheel" or "Tire" or "Rim" or "Seat" or "Dashboard" or "SteeringWheel"
            or "Engine" or "Transmission" or "Suspension");
    }

    /// <summary>Hits the car under the cursor, or snaps to the nearest body point if the drop slightly misses a triangle.</summary>
    public bool TryPlacePoint(AvPoint position, out Vector3 point, out Vector3 normal, out Guid id)
    {
        if (TryRaycast(position, out point, out normal, out id))
            return true;
        return TrySnapToCar(position, out point, out normal, out id);
    }

    private bool TrySnapToCar(AvPoint position, out Vector3 point, out Vector3 normal, out Guid id)
    {
        point = default;
        normal = Vector3.UnitZ;
        id = Guid.Empty;
        if (Project == null) return false;
        if (!ScreenPointToRay(position, out var origin, out var direction)) return false;
        var aspect = (float)(Bounds.Width / Math.Max(1, Bounds.Height));
        var best = float.MaxValue;
        var found = false;
        foreach (var obj in Project.Objects)
        {
            if (!CanMountFixture(Project, obj) || !IsBodySurface(obj)) continue;
            var world = SceneGraph.WorldMatrix(Project, obj);
            var step = Math.Max(1, obj.Mesh.Vertices.Count / 4000);
            for (var i = 0; i < obj.Mesh.Vertices.Count; i += step)
            {
                var vertex = obj.Mesh.Vertices[i];
                var worldPoint = Vector3.Transform(vertex.Position, world);
                if (!_camera.Project(worldPoint, aspect, out var ndc)) continue;
                var sx = (ndc.X * 0.5f + 0.5f) * (float)Bounds.Width;
                var sy = (0.5f - ndc.Y * 0.5f) * (float)Bounds.Height;
                var dx = sx - (float)position.X;
                var dy = sy - (float)position.Y;
                var d = dx * dx + dy * dy;
                if (d >= best) continue;
                best = d;
                point = worldPoint;
                normal = Vector3.TransformNormal(vertex.Normal, world);
                if (normal.LengthSquared() > 1e-10f) normal = Vector3.Normalize(normal);
                else normal = Vector3.UnitZ;
                if (Vector3.Dot(normal, -direction) < 0f) normal = -normal;
                id = obj.Id;
                LastPlaceHitId = obj.Id;
                found = true;
            }
        }
        return found && best <= 36f * 36f;
    }

    private static bool CanMountFixture(BmsProject project, SceneObject obj)
    {
        if (!SceneGraph.IsEffectivelyVisible(project, obj) || obj.Mesh.Faces.Count == 0) return false;
        var category = obj.Category.ToString();
        return category is not ("Wheel" or "Tire" or "Rim");
    }

    private static int SurfaceCode(SceneObject obj)
    {
        var surface = obj.Surface;
        if (string.IsNullOrWhiteSpace(surface))
        {
            if (obj.Category.ToString() == "Window") return 1;
            if (obj.Category.ToString() is "Headlight" or "Taillight") return 5;
            if (obj.Category.ToString() is "Wheel" or "Tire") return 3;
            if (obj.Category.ToString() is "Seat" or "Dashboard" or "SteeringWheel") return 6;
            return 0;
        }
        return surface switch
        {
            "Glass" => 1,
            "Chrome" => 2,
            "Rubber" => 3,
            "Trim" => 4,
            "Emissive" or "Taillight" or "Signal" or "Reverse" => 5,
            "Interior" => 6,
            _ => 0
        };
    }

    private void DrawStudioFloor(float[] viewProj)
    {
        DrawShowroomFloor(viewProj);
    }

    private static EditableMesh FloorDisc(float radius, int steps)
    {
        var mesh = new EditableMesh();
        var center = mesh.AddVertex(new Vector3(0, 0, 0));
        var ring = new int[steps];
        for (var i = 0; i < steps; i++)
        {
            var a = i * MathF.Tau / steps;
            ring[i] = mesh.AddVertex(new Vector3(MathF.Cos(a) * radius, MathF.Sin(a) * radius, 0f));
        }
        for (var i = 0; i < steps; i++)
            mesh.AddFace(center, ring[i], ring[(i + 1) % steps]);
        mesh.RecalculateAll();
        return mesh;
    }

    private void DrawFixturePreview(float[] viewProj)
    {
        if (PreviewMesh == null || PreviewMesh.Faces.Count == 0 || Project == null) return;
        var ghost = new SceneObject
        {
            Mesh = PreviewMesh,
            Surface = "Glass",
            Gloss = 0.8f,
            Opacity = 0.55f,
            BaseColor = "#FF6B1A"
        };
        ghost.Transform.Translation = PreviewPosition;
        ghost.Transform.RotationDegrees = PreviewRotation;
        DrawMeshSolid(ghost, viewProj, _camera.GetFrame().Eye, ClipPlane(), false);
        if (PreviewMirrorMesh == null || PreviewMirrorMesh.Faces.Count == 0) return;
        var twin = new SceneObject
        {
            Mesh = PreviewMirrorMesh,
            Surface = "Glass",
            Gloss = 0.8f,
            Opacity = 0.55f,
            BaseColor = "#FF6B1A"
        };
        twin.Transform.Translation = PreviewMirrorPosition;
        twin.Transform.RotationDegrees = PreviewMirrorRotation;
        DrawMeshSolid(twin, viewProj, _camera.GetFrame().Eye, ClipPlane(), false);
    }

    private void DrawSoftwareFixturePreview(DrawingContext context, Vector3 eye, Vector3 light)
    {
        if (Project == null) return;
        DrawSoftwarePreviewMesh(context, PreviewMesh, PreviewPosition, PreviewRotation, eye, light);
        DrawSoftwarePreviewMesh(context, PreviewMirrorMesh, PreviewMirrorPosition, PreviewMirrorRotation, eye, light);
    }

    private void DrawSoftwarePreviewMesh(DrawingContext context, EditableMesh? mesh, Vector3 translation, Vector3 rotation, Vector3 eye, Vector3 light)
    {
        if (mesh == null || mesh.Faces.Count == 0 || Project == null) return;
        var ghost = new SceneObject
        {
            Mesh = mesh,
            Surface = "Chrome",
            BaseColor = "#FF6B1A"
        };
        ghost.Transform.Translation = translation;
        ghost.Transform.RotationDegrees = rotation;
        var world = SceneGraph.WorldMatrix(Project, ghost);
        var w = Bounds.Width;
        var h = Bounds.Height;
        var aspect = (float)(w / Math.Max(1, h));
        var faces = new List<(float Depth, Avalonia.Point A, Avalonia.Point B, Avalonia.Point C, Color Fill)>();
        foreach (var (ia, ib, ic) in mesh.Triangulate())
        {
            var wa = Vector3.Transform(mesh.Vertices[ia].Position, world);
            var wb = Vector3.Transform(mesh.Vertices[ib].Position, world);
            var wc = Vector3.Transform(mesh.Vertices[ic].Position, world);
            if (!_camera.Project(wa, aspect, out var na) || !_camera.Project(wb, aspect, out var nb) || !_camera.Project(wc, aspect, out var nc))
                continue;
            var pa = new Avalonia.Point((na.X * 0.5 + 0.5) * w, (0.5 - na.Y * 0.5) * h);
            var pb = new Avalonia.Point((nb.X * 0.5 + 0.5) * w, (0.5 - nb.Y * 0.5) * h);
            var pc = new Avalonia.Point((nc.X * 0.5 + 0.5) * w, (0.5 - nc.Y * 0.5) * h);
            var normal = Vector3.Cross(wb - wa, wc - wa);
            if (normal.LengthSquared() > 1e-12f) normal = Vector3.Normalize(normal);
            var shade = 0.35f + 0.65f * MathF.Abs(Vector3.Dot(normal, light));
            var fill = Color.FromArgb(255,
                (byte)Math.Clamp(1.0f * shade * 255f, 0, 255),
                (byte)Math.Clamp(0.42f * shade * 255f, 0, 255),
                (byte)Math.Clamp(0.10f * shade * 255f, 0, 255));
            faces.Add((Vector3.Distance(eye, (wa + wb + wc) / 3f), pa, pb, pc, fill));
        }
        faces.Sort((l, r) => r.Depth.CompareTo(l.Depth));
        foreach (var face in faces)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(face.A, true);
                ctx.LineTo(face.B);
                ctx.LineTo(face.C);
                ctx.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(face.Fill), null, geo);
        }
    }

    private static Vector3 ObjectColor(SceneObject obj)
    {
        if (TryParseColor(obj.BaseColor, out var painted)) return painted;
        return CategoryColor(obj);
    }

    private static Vector3 VertexPaint(MeshVertex vertex) =>
        vertex.HasVertexColor ? vertex.Color : Vector3.One;

    private static bool TryParseColor(string? hex, out Vector3 color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var text = hex.Trim();
        if (text.StartsWith('#')) text = text[1..];
        if (text.Length != 6) return false;
        if (!int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var value)) return false;
        color = new Vector3(((value >> 16) & 255) / 255f, ((value >> 8) & 255) / 255f, (value & 255) / 255f);
        return true;
    }

    private float[] BuildViewProj()
    {
        ComputeCameraMatrices(Math.Max(1.0, Bounds.Width), Math.Max(1.0, Bounds.Height), out var view, out var proj);
        return ToArray(view * proj);
    }

    private void DrawSoftware(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        context.FillRectangle(new SolidColorBrush(Color.Parse("#171A1E")), new Rect(0, 0, w, h));
        var aspect = (float)(w / Math.Max(1, h));

        bool Map(Vector3 world, out Avalonia.Point pt)
        {
            pt = default;
            if (!_camera.Project(world, aspect, out var ndc)) return false;
            pt = new Avalonia.Point((ndc.X * 0.5 + 0.5) * w, (0.5 - ndc.Y * 0.5) * h);
            return true;
        }

        void Line(Vector3 a, Vector3 b, IPen pen)
        {
            if (Map(a, out var pa) && Map(b, out var pb))
                context.DrawLine(pen, pa, pb);
        }

        if (ShowGrid)
        {
            var grid = new Pen(new SolidColorBrush(Color.Parse("#2C3138")), 1);
            for (var i = -12; i <= 12; i++)
            {
                Line(new Vector3(i, -12, 0), new Vector3(i, 12, 0), grid);
                Line(new Vector3(-12, i, 0), new Vector3(12, i, 0), grid);
            }
        }
        if (ShowAxes)
        {
            Line(Vector3.Zero, new Vector3(1.2f, 0, 0), new Pen(Brushes.IndianRed, 2));
            Line(Vector3.Zero, new Vector3(0, 1.2f, 0), new Pen(Brushes.YellowGreen, 2));
            Line(Vector3.Zero, new Vector3(0, 0, 1.2f), new Pen(Brushes.CornflowerBlue, 2));
        }
        if (ShowLattice && LatticePoints is { Length: >= 27 })
        {
            var cage = new Pen(new SolidColorBrush(Color.Parse("#FF8A3A")), 1.4);
            int CageIndex(int u, int v, int layer) => u + v * 3 + layer * 9;
            for (var layer = 0; layer < 3; layer++)
            for (var v = 0; v < 3; v++)
            for (var u = 0; u < 3; u++)
            {
                var i = CageIndex(u, v, layer);
                if (u < 2) Line(LatticePoints[i], LatticePoints[CageIndex(u + 1, v, layer)], cage);
                if (v < 2) Line(LatticePoints[i], LatticePoints[CageIndex(u, v + 1, layer)], cage);
                if (layer < 2) Line(LatticePoints[i], LatticePoints[CageIndex(u, v, layer + 1)], cage);
            }
        }

        if (Project == null) return;
        DrawSoftwareBlueprints(context, world =>
        {
            var ok = Map(world, out var point);
            return (ok, point);
        });
        var clip = ClipPlane();
        var eye = _camera.GetFrame().Eye;
        var light = Vector3.Normalize(new Vector3(0.35f, -0.55f, 0.75f));
        foreach (var obj in Project.Objects)
        {
            if (!SceneGraph.IsEffectivelyVisible(Project, obj) || obj.Mesh.Faces.Count == 0) continue;
            var world = SceneGraph.WorldMatrix(Project, obj);
            var baseColor = obj.Selected ? new Vector3(0.95f, 0.62f, 0.18f) : ObjectColor(obj);
            var glass = obj.Category.ToString() == "Window";
            var roofCut = RoofCutZ(obj);
            if (Shading != ShadingMode.Wireframe)
            {
                var faces = new List<(float Depth, Avalonia.Point A, Avalonia.Point B, Avalonia.Point C, Color Fill)>();
                foreach (var (ia, ib, ic) in obj.Mesh.Triangulate())
                {
                    var wa = Vector3.Transform(obj.Mesh.Vertices[ia].Position, world);
                    var wb = Vector3.Transform(obj.Mesh.Vertices[ib].Position, world);
                    var wc = Vector3.Transform(obj.Mesh.Vertices[ic].Position, world);
                    if (IsClipped(wa, clip) || IsClipped(wb, clip) || IsClipped(wc, clip)) continue;
                    if (roofCut is float roofZ && (wa.Z + wb.Z + wc.Z) / 3f > roofZ) continue;
                    if (!Map(wa, out var pa) || !Map(wb, out var pb) || !Map(wc, out var pc)) continue;
                    var normal = Vector3.Cross(wb - wa, wc - wa);
                    if (normal.LengthSquared() > 1e-12f) normal = Vector3.Normalize(normal);
                    var shade = 0.28f + 0.72f * MathF.Abs(Vector3.Dot(normal, light));
                    var alpha = Shading == ShadingMode.XRay || glass ? (byte)90 : (byte)255;
                    var faceColor = baseColor;
                    if (!obj.Selected && (obj.Mesh.Vertices[ia].HasVertexColor || obj.Mesh.Vertices[ib].HasVertexColor || obj.Mesh.Vertices[ic].HasVertexColor))
                    {
                        faceColor = (VertexPaint(obj.Mesh.Vertices[ia]) + VertexPaint(obj.Mesh.Vertices[ib]) + VertexPaint(obj.Mesh.Vertices[ic])) / 3f;
                        if (!string.IsNullOrWhiteSpace(obj.BaseColor))
                            faceColor *= baseColor;
                    }
                    var fill = Color.FromArgb(alpha,
                        (byte)Math.Clamp(faceColor.X * shade * 255f, 0, 255),
                        (byte)Math.Clamp(faceColor.Y * shade * 255f, 0, 255),
                        (byte)Math.Clamp(faceColor.Z * shade * 255f, 0, 255));
                    var depth = Vector3.Distance(eye, (wa + wb + wc) / 3f);
                    faces.Add((depth, pa, pb, pc, fill));
                }
                faces.Sort((l, r) => r.Depth.CompareTo(l.Depth));
                foreach (var face in faces)
                {
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(face.A, true);
                        ctx.LineTo(face.B);
                        ctx.LineTo(face.C);
                        ctx.EndFigure(true);
                    }
                    context.DrawGeometry(new SolidColorBrush(face.Fill), null, geo);
                }
            }

            if (Shading == ShadingMode.Wireframe)
            {
                var pen = new Pen(new SolidColorBrush(obj.Selected ? Color.Parse("#F0A202") : Color.Parse("#8FB4D6")), obj.Selected ? 1.6 : 1.0);
                obj.Mesh.RecalculateEdges();
                foreach (var edge in obj.Mesh.Edges)
                {
                    var a = Vector3.Transform(obj.Mesh.Vertices[edge.A].Position, world);
                    var b = Vector3.Transform(obj.Mesh.Vertices[edge.B].Position, world);
                    if (IsClipped(a, clip) || IsClipped(b, clip)) continue;
                    Line(a, b, pen);
                }
            }
        }

        DrawSoftwareFixturePreview(context, eye, light);
        if (Project.ShowPokeHighlights)
        {
            var poke = new SolidColorBrush(Color.Parse("#FF3030"));
            foreach (var obj in Project.Objects)
            {
                var world = SceneGraph.WorldMatrix(Project, obj);
                foreach (var (id, index) in _poke)
                {
                    if (id != obj.Id || (uint)index >= (uint)obj.Mesh.Vertices.Count) continue;
                    var wp = Vector3.Transform(obj.Mesh.Vertices[index].Position, world);
                    if (!Map(wp, out var sp)) continue;
                    context.DrawEllipse(poke, null, sp, 4, 4);
                }
            }
        }
        if (Project.ShowErgonomicGuides)
        {
            var guidePen = new Pen(new SolidColorBrush(Color.Parse("#73D9F2")), 1.4);
            foreach (var (a, b) in InteriorTools.ErgonomicGuides(GuideSeat(), Project.GuideScale))
                Line(a, b, guidePen);
        }
        if (_measureA is Vector3 ma && _measureB is Vector3 mb)
            Line(ma, mb, new Pen(new SolidColorBrush(Color.Parse("#FFD84A")), 2));
        DrawSoftwareBrush(context, world =>
        {
            var ok = Map(world, out var point);
            return (ok, point);
        });
        DrawSoftwareTerrain(context, world =>
        {
            var ok = Map(world, out var point);
            return (ok, point);
        });
        DrawSoftwareJBeam(context, world =>
        {
            var ok = Map(world, out var point);
            return (ok, point);
        });
    }

    private void DrawSoftwareBlueprints(DrawingContext context, Func<Vector3, (bool Ok, Avalonia.Point Point)> map)
    {
        if (Project?.Blueprint == null || !Project.ShowBlueprint || !Project.Blueprint.IsCalibrated) return;
        var sheet = Project.Blueprint;
        var length = (float)(sheet.LengthMm / 1000.0);
        var width = (float)(sheet.WidthMm / 1000.0);
        var height = (float)(sheet.HeightMm / 1000.0);
        foreach (var view in sheet.Views)
        {
            if (!view.Visible || view.ProcessedPng.Length == 0) continue;
            var (center, axisU, axisV, sizeU, sizeV) = PlaneFor(view.Kind, length, width, height);
            if (view.FlipU) axisU = -axisU;
            if (view.FlipV) axisV = -axisV;
            Vector3 Corner(float u, float v) => center + axisU * ((u - 0.5f) * sizeU) + axisV * ((0.5f - v) * sizeV);
            var c00 = map(Corner(0, 0));
            var c10 = map(Corner(1, 0));
            var c11 = map(Corner(1, 1));
            var c01 = map(Corner(0, 1));
            if (!c00.Ok || !c10.Ok || !c11.Ok || !c01.Ok) continue;
            try
            {
                using var stream = new MemoryStream(view.ProcessedPng);
                using var bitmap = new Avalonia.Media.Imaging.Bitmap(stream);
                var minX = Math.Min(Math.Min(c00.Point.X, c10.Point.X), Math.Min(c11.Point.X, c01.Point.X));
                var minY = Math.Min(Math.Min(c00.Point.Y, c10.Point.Y), Math.Min(c11.Point.Y, c01.Point.Y));
                var maxX = Math.Max(Math.Max(c00.Point.X, c10.Point.X), Math.Max(c11.Point.X, c01.Point.X));
                var maxY = Math.Max(Math.Max(c00.Point.Y, c10.Point.Y), Math.Max(c11.Point.Y, c01.Point.Y));
                using (context.PushOpacity(0.55))
                    context.DrawImage(bitmap, new Rect(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY)));
            }
            catch
            {
                // A corrupt crop should not take down the viewport.
            }
        }
    }

    private unsafe void Upload(List<float> verts, List<uint> indices)
    {
        var gl = _gl!;
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        var varr = verts.ToArray();
        fixed (float* p = varr)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(varr.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, _ebo);
        var iarr = indices.ToArray();
        fixed (uint* p = iarr)
            gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(iarr.Length * sizeof(uint)), p, BufferUsageARB.DynamicDraw);
        const int stride = 9 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)(6 * sizeof(float)));
    }

    private unsafe void UploadLines(List<float> verts)
    {
        var gl = _gl!;
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        var arr = verts.ToArray();
        fixed (float* p = arr)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(arr.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
        const int stride = 6 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        gl.DisableVertexAttribArray(2);
    }

    private unsafe void SetMatrix(uint program, string name, float[] matrix)
    {
        var loc = _gl!.GetUniformLocation(program, name);
        fixed (float* p = matrix)
            _gl.UniformMatrix4(loc, 1, false, p);
    }

    private string AdaptShader(string source)
    {
        var body = source.TrimStart();
        if (body.StartsWith("#version", StringComparison.Ordinal))
        {
            var nl = body.IndexOf('\n');
            body = nl >= 0 ? body[(nl + 1)..] : "";
        }
        if (_gles)
            return "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;\n" + body;
        return "#version 330 core\n" + body;
    }

    private uint CompileProgram(string vs, string fs)
    {
        var gl = _gl!;
        var v = Compile(ShaderType.VertexShader, AdaptShader(vs));
        var f = Compile(ShaderType.FragmentShader, AdaptShader(fs));
        var program = gl.CreateProgram();
        gl.AttachShader(program, v);
        gl.AttachShader(program, f);
        gl.LinkProgram(program);
        gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var status);
        if (status == 0)
            throw new InvalidOperationException(gl.GetProgramInfoLog(program));
        gl.DeleteShader(v);
        gl.DeleteShader(f);
        return program;
    }

    private uint Compile(ShaderType type, string source)
    {
        var gl = _gl!;
        var shader = gl.CreateShader(type);
        gl.ShaderSource(shader, source);
        gl.CompileShader(shader);
        gl.GetShader(shader, ShaderParameterName.CompileStatus, out var status);
        if (status == 0)
            throw new InvalidOperationException(gl.GetShaderInfoLog(shader));
        return shader;
    }

    private static void AddVertex(List<float> verts, MeshVertex v, Matrix4x4 world, Vector3 color)
    {
        var p = Vector3.Transform(v.Position, world);
        var n = Vector3.TransformNormal(v.Normal, world);
        if (n.LengthSquared() > 1e-10f) n = Vector3.Normalize(n);
        verts.Add(p.X); verts.Add(p.Y); verts.Add(p.Z);
        verts.Add(n.X); verts.Add(n.Y); verts.Add(n.Z);
        verts.Add(color.X); verts.Add(color.Y); verts.Add(color.Z);
    }

    private static void AddLine(List<float> verts, Vector3 p, Vector3 c)
    {
        verts.Add(p.X); verts.Add(p.Y); verts.Add(p.Z);
        verts.Add(c.X); verts.Add(c.Y); verts.Add(c.Z);
    }

    private static Vector3 CategoryColor(SceneObject obj) => obj.Category.ToString() switch
    {
        "BodyShell" => new Vector3(0.28f, 0.48f, 0.78f),
        "Wheel" or "Tire" or "Rim" => new Vector3(0.25f, 0.25f, 0.28f),
        "Headlight" => new Vector3(0.92f, 0.88f, 0.55f),
        "Taillight" or "BrakeLight" => new Vector3(0.75f, 0.18f, 0.18f),
        "Window" => new Vector3(0.45f, 0.70f, 0.82f),
        "Engine" => new Vector3(0.55f, 0.40f, 0.28f),
        _ => new Vector3(0.62f, 0.66f, 0.72f)
    };

    private void BeginSculpt(AvPoint position, bool shift)
    {
        if (!TryHitSurface(position, out var id, out var point, out var normal))
        {
            _brushVisible = false;
            return;
        }

        _sculpting = true;
        _sculptMoved = false;
        _sculptId = id;
        _sculptLast = position;
        _brushCenter = point;
        _brushNormal = normal;
        _brushVisible = true;
        ObjectPicked?.Invoke(id);
        SculptStrokeStarted?.Invoke();
        ApplySculptDab(Vector3.Zero, shift, inflateOrSmooth: Brush != SculptBrush.Grab);
        RequestRedraw();
    }

    private void ContinueSculpt(AvPoint position, bool shift)
    {
        if (!_sculpting || Project == null) return;
        var dx = (float)(position.X - _sculptLast.X);
        var dy = (float)(position.Y - _sculptLast.Y);
        _sculptLast = position;
        if (MathF.Abs(dx) + MathF.Abs(dy) < 0.4f && Brush == SculptBrush.Grab)
        {
            UpdateBrushHover(position);
            return;
        }

        var delta = Brush == SculptBrush.Grab ? ScreenDeltaToWorld(dx, dy) : Vector3.Zero;
        if (TryHitSurface(position, out var id, out var point, out var normal) && id == _sculptId)
        {
            _brushCenter = point;
            _brushNormal = normal;
            _brushVisible = true;
        }
        ApplySculptDab(delta, shift, inflateOrSmooth: true);
        RequestRedraw();
    }

    private void EndSculpt()
    {
        var moved = _sculptMoved;
        _sculpting = false;
        if (moved) SculptStrokeFinished?.Invoke();
        else SculptCanceled?.Invoke();
        RequestRedraw();
    }

    public void ClearBrushHover()
    {
        if (_sculpting) return;
        if (!_brushVisible) return;
        _brushVisible = false;
        RequestRedraw();
    }

    public void NudgeBrushRadius(float delta)
    {
        BrushRadius = Math.Clamp(BrushRadius + delta, 0.1f, 1.5f);
        RequestRedraw();
    }

    private void UpdateBrushHover(AvPoint position)
    {
        if (EditMode != EditMode.Mold || _orbitDrag || _panDrag) return;
        if (TryHitSurface(position, out _, out var point, out var normal))
        {
            _brushCenter = point;
            _brushNormal = normal;
            _brushVisible = true;
        }
        else if (!_sculpting)
        {
            _brushVisible = false;
        }
        RequestRedraw();
    }

    private void ApplySculptDab(Vector3 worldDelta, bool shift, bool inflateOrSmooth)
    {
        if (Project == null) return;
        var obj = Project.Find(_sculptId);
        if (obj == null) return;
        if (Brush == SculptBrush.Grab && worldDelta.LengthSquared() < 1e-12f && !inflateOrSmooth)
            return;
        if (Brush != SculptBrush.Grab && !inflateOrSmooth)
            return;

        var world = SceneGraph.WorldMatrix(Project, obj);
        var pushIn = PushIn || shift;
        var changed = MeshSculptor.Apply(
            obj.Mesh,
            world,
            _brushCenter,
            worldDelta,
            _brushNormal,
            BrushRadius,
            BrushStrength,
            Brush,
            pushIn,
            Project.SymmetryX);
        if (changed) _sculptMoved = true;
    }

    private Vector3 ScreenDeltaToWorld(float dx, float dy)
    {
        var frame = _camera.GetFrame();
        var scale = _camera.IsOrthographic
            ? _camera.OrthoHeight / MathF.Max((float)Bounds.Height, 1f)
            : _camera.Distance * 0.0018f;
        return (frame.Right * dx - frame.Up * dy) * scale;
    }

    private bool TryHitSurface(AvPoint position, out Guid id, out Vector3 point, out Vector3 normal)
    {
        id = Guid.Empty;
        point = default;
        normal = Vector3.UnitZ;
        if (Project == null) return false;
        var aspect = (float)(Bounds.Width / Math.Max(1, Bounds.Height));
        var nx = (float)(position.X / Math.Max(1, Bounds.Width) * 2 - 1);
        var ny = (float)(1 - position.Y / Math.Max(1, Bounds.Height) * 2);
        var ray = _camera.PointerRay(nx, ny, aspect);
        var bestT = float.MaxValue;
        var found = false;

        foreach (var obj in Project.Objects)
        {
            if (!SceneGraph.IsEffectivelyVisible(Project, obj) || obj.Mesh.Faces.Count == 0) continue;
            if (_sculpting && obj.Id != _sculptId) continue;
            var world = SceneGraph.WorldMatrix(Project, obj);
            foreach (var (a, b, c) in obj.Mesh.Triangulate())
            {
                var v0 = Vector3.Transform(obj.Mesh.Vertices[a].Position, world);
                var v1 = Vector3.Transform(obj.Mesh.Vertices[b].Position, world);
                var v2 = Vector3.Transform(obj.Mesh.Vertices[c].Position, world);
                if (!RayTriangle(ray.Origin, ray.Direction, v0, v1, v2, out var t) || t >= bestT) continue;
                bestT = t;
                id = obj.Id;
                point = ray.Origin + ray.Direction * t;
                var n = Vector3.Cross(v1 - v0, v2 - v0);
                normal = n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : Vector3.UnitZ;
                if (Vector3.Dot(normal, ray.Direction) > 0f) normal = -normal;
                found = true;
            }
        }
        return found;
    }

    private void DrawBrushRing(float[] viewProj)
    {
        if (!_brushVisible || EditMode != EditMode.Mold) return;
        var verts = BrushRingVertices();
        DrawLines(verts, viewProj);
    }

    private void DrawSoftwareBrush(DrawingContext context, Func<Vector3, (bool Ok, Avalonia.Point Point)> map)
    {
        if (!_brushVisible || EditMode != EditMode.Mold) return;
        var pen = new Pen(new SolidColorBrush(Color.Parse("#F0A202")), 1.6);
        var ring = BrushRingPoints();
        for (var i = 0; i < ring.Count; i++)
        {
            var a = map(ring[i]);
            var b = map(ring[(i + 1) % ring.Count]);
            if (a.Ok && b.Ok)
                context.DrawLine(pen, a.Point, b.Point);
        }
    }

    private List<float> BrushRingVertices()
    {
        var verts = new List<float>();
        var ring = BrushRingPoints();
        var color = new Vector3(0.94f, 0.64f, 0.12f);
        for (var i = 0; i < ring.Count; i++)
        {
            AddLine(verts, ring[i], color);
            AddLine(verts, ring[(i + 1) % ring.Count], color);
        }
        if (Project?.SymmetryX == true && MathF.Abs(_brushCenter.X) > 0.004f)
        {
            var mirror = new Vector3(0.45f, 0.82f, 0.95f);
            var mirrored = BrushRingPoints(new Vector3(-_brushCenter.X, _brushCenter.Y, _brushCenter.Z), new Vector3(-_brushNormal.X, _brushNormal.Y, _brushNormal.Z));
            for (var i = 0; i < mirrored.Count; i++)
            {
                AddLine(verts, mirrored[i], mirror);
                AddLine(verts, mirrored[(i + 1) % mirrored.Count], mirror);
            }
        }
        return verts;
    }

    private List<Vector3> BrushRingPoints() => BrushRingPoints(_brushCenter, _brushNormal);

    private List<Vector3> BrushRingPoints(Vector3 center, Vector3 normal)
    {
        var n = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : Vector3.UnitZ;
        var tangent = Vector3.Cross(n, MathF.Abs(n.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX);
        if (tangent.LengthSquared() < 1e-8f) tangent = Vector3.UnitX;
        tangent = Vector3.Normalize(tangent);
        var bitangent = Vector3.Normalize(Vector3.Cross(n, tangent));
        var ring = new List<Vector3>(32);
        for (var i = 0; i < 32; i++)
        {
            var a = i * MathF.Tau / 32f;
            ring.Add(center + (tangent * MathF.Cos(a) + bitangent * MathF.Sin(a)) * BrushRadius + n * 0.004f);
        }
        return ring;
    }

    private static bool RayTriangle(Vector3 orig, Vector3 dir, Vector3 v0, Vector3 v1, Vector3 v2, out float t)
    {
        t = 0;
        var e1 = v1 - v0;
        var e2 = v2 - v0;
        var p = Vector3.Cross(dir, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-8f) return false;
        var inv = 1f / det;
        var s = orig - v0;
        var u = inv * Vector3.Dot(s, p);
        if (u < 0 || u > 1) return false;
        var q = Vector3.Cross(s, e1);
        var v = inv * Vector3.Dot(dir, q);
        if (v < 0 || u + v > 1) return false;
        t = inv * Vector3.Dot(e2, q);
        return t > 1e-5f;
    }

    // Column-major OpenGL matrices.
    private static float[] LookAt(Vector3 eye, Vector3 target, Vector3 up)
    {
        var f = Vector3.Normalize(target - eye);
        var s = Vector3.Normalize(Vector3.Cross(f, up));
        var u = Vector3.Cross(s, f);
        return new float[]
        {
            s.X, u.X, -f.X, 0,
            s.Y, u.Y, -f.Y, 0,
            s.Z, u.Z, -f.Z, 0,
            -Vector3.Dot(s, eye), -Vector3.Dot(u, eye), Vector3.Dot(f, eye), 1
        };
    }

    private static float[] Perspective(float fovDeg, float aspect, float near, float far)
    {
        var f = 1f / MathF.Tan(fovDeg * MathF.PI / 360f);
        var m = new float[16];
        m[0] = f / aspect;
        m[5] = f;
        m[10] = (far + near) / (near - far);
        m[11] = -1;
        m[14] = (2 * far * near) / (near - far);
        return m;
    }

    private static float[] Ortho(float l, float r, float b, float t, float n, float f)
    {
        var m = new float[16];
        m[0] = 2f / (r - l);
        m[5] = 2f / (t - b);
        m[10] = -2f / (f - n);
        m[12] = -(r + l) / (r - l);
        m[13] = -(t + b) / (t - b);
        m[14] = -(f + n) / (f - n);
        m[15] = 1;
        return m;
    }

    private static float[] Mul(float[] a, float[] b)
    {
        var r = new float[16];
        for (var c = 0; c < 4; c++)
        for (var row = 0; row < 4; row++)
        {
            float sum = 0;
            for (var k = 0; k < 4; k++)
                sum += a[k * 4 + row] * b[c * 4 + k];
            r[c * 4 + row] = sum;
        }
        return r;
    }

    private const string MeshVertexShader = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec2 aUv;
        layout(location = 3) in vec4 aColor;
        uniform mat4 uViewProj;
        uniform mat4 uModel;
        out vec3 vNormal;
        out vec3 vWorld;
        out vec2 vUv;
        out vec4 vColor;
        void main() {
            vec4 world = uModel * vec4(aPos, 1.0);
            vWorld = world.xyz;
            vNormal = mat3(uModel) * aNormal;
            vUv = aUv;
            vColor = aColor;
            gl_Position = uViewProj * world;
        }
        """;

    private const string MeshFragmentShader = """
        #version 330 core
        in vec3 vNormal;
        in vec3 vWorld;
        in vec2 vUv;
        in vec4 vColor;
        uniform vec3 uEye;
        uniform vec4 uClip;
        uniform float uAlpha;
        uniform float uMetallic;
        uniform float uRoughness;
        uniform float uClearcoat;
        uniform float uClearcoatRoughness;
        uniform float uIor;
        uniform int uSurface;
        uniform float uRoofCut;
        uniform sampler2D uAlbedo;
        uniform int uHasAlbedo;
        uniform int uSelected;
        out vec4 frag;

        const float PI = 3.14159265;

        vec3 aces(vec3 x) {
            return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), 0.0, 1.0);
        }

        vec3 studioHdri(vec3 dir, float roughness) {
            float z = dir.z;
            vec3 floorCol = vec3(0.028, 0.030, 0.034);
            vec3 horizon = vec3(0.22, 0.24, 0.27);
            vec3 zenith = vec3(0.07, 0.075, 0.085);
            vec3 sky = mix(horizon, zenith, smoothstep(0.02, 0.85, z));
            sky = mix(floorCol, sky, smoothstep(-0.18, 0.04, z));
            float stripA = smoothstep(0.045, 0.0, abs(dir.x) - 0.015) * smoothstep(0.22, 0.62, z) * smoothstep(0.99, 0.70, z);
            float stripB = smoothstep(0.62, 0.0, abs(dir.y + 0.12)) * smoothstep(0.38, 0.82, z);
            float stripC = smoothstep(0.10, 0.0, abs(dir.x - 0.48)) * smoothstep(0.28, 0.78, z);
            float stripD = smoothstep(0.08, 0.0, abs(dir.y - 0.35)) * smoothstep(0.55, 0.92, z);
            vec3 strips = vec3(0.96, 0.98, 1.02) * stripA * 1.35 + vec3(0.90, 0.94, 1.00) * stripB * 0.95 + vec3(0.88, 0.93, 1.00) * stripC * 0.62 + vec3(0.94, 0.97, 1.02) * stripD * 0.80;
            vec3 key = vec3(0.94, 0.97, 1.00) * pow(max(dot(dir, normalize(vec3(0.35, -0.55, 0.75))), 0.0), mix(56.0, 6.0, roughness));
            vec3 rim = vec3(0.55, 0.68, 0.95) * pow(max(dot(dir, normalize(vec3(-0.65, 0.35, 0.45))), 0.0), mix(40.0, 5.0, roughness));
            vec3 fill = vec3(0.62, 0.68, 0.78) * pow(max(dot(dir, normalize(vec3(0.05, 0.15, 0.98))), 0.0), mix(18.0, 3.0, roughness));
            vec3 env = sky + strips * 0.72 + key * 0.62 + rim * 0.36 + fill * 0.10;
            float blur = roughness * roughness;
            return mix(env, sky * 0.85 + horizon * 0.25, blur);
        }

        float D_GGX(float NoH, float roughness) {
            float a = max(roughness * roughness, 0.002);
            float a2 = a * a;
            float d = (NoH * a2 - NoH) * NoH + 1.0;
            return a2 / max(PI * d * d, 1e-5);
        }

        float G_Smith(float NoV, float NoL, float roughness) {
            float a = roughness * roughness;
            float gv = NoL * sqrt(NoV * NoV * (1.0 - a) + a);
            float gl = NoV * sqrt(NoL * NoL * (1.0 - a) + a);
            return 0.5 / max(gv + gl, 1e-4);
        }

        vec3 F_Schlick(float VoH, vec3 f0) {
            return f0 + (1.0 - f0) * pow(1.0 - VoH, 5.0);
        }

        void main() {
            if (dot(uClip.xyz, uClip.xyz) > 0.5 && dot(vWorld, uClip.xyz) > uClip.w) discard;
            if (uRoofCut > 0.0 && vWorld.z > uRoofCut) discard;
            vec3 n = normalize(vNormal);
            vec3 view = normalize(uEye - vWorld);
            if (uSurface == 1 && dot(n, view) < 0.0) n = -n;
            vec3 albedo = vColor.rgb;
            if (dot(albedo, albedo) < 1e-8) albedo = vec3(1.0);
            if (uHasAlbedo == 1) albedo *= texture(uAlbedo, vUv).rgb;
            float metallic = clamp(uMetallic, 0.0, 1.0);
            float roughness = clamp(uRoughness, 0.04, 1.0);
            float clearcoat = clamp(uClearcoat, 0.0, 1.0);
            float coatRough = clamp(uClearcoatRoughness, 0.03, 1.0);
            if (uSurface == 1 && dot(albedo, albedo) < 0.08) { metallic = 0.08; roughness = 0.07; clearcoat = 1.0; albedo = vec3(0.03, 0.045, 0.07); }
            if (uSurface == 2) { metallic = max(metallic, 0.85); }
            if (uSurface == 3) { metallic = 0.0; roughness = 0.88; clearcoat = 0.0; albedo = vec3(0.08, 0.08, 0.09); }
            if (uSurface == 5) { frag = vec4(aces(albedo * 2.4), uAlpha); frag.rgb = pow(frag.rgb, vec3(1.0/2.2)); return; }

            vec3 f0 = mix(vec3(0.04), albedo, metallic);
            if (uSurface == 1) f0 = vec3(0.08);
            float NoV = max(dot(n, view), 0.0);
            vec3 env = studioHdri(reflect(-view, n), roughness);
            vec3 fres = F_Schlick(NoV, f0);
            float ao = 0.72 + 0.28 * max(n.z, 0.0);
            vec3 fillL = normalize(vec3(-0.45, 0.25, 0.55));
            vec3 rimL = normalize(vec3(0.15, 0.75, 0.35));
            vec3 diffuse = albedo * (1.0 - metallic) * (0.10 + 0.34 * max(n.z, 0.0) + 0.16 * max(dot(n, normalize(vec3(0.2, -0.4, 0.8))), 0.0) + 0.10 * max(dot(n, fillL), 0.0) + 0.06 * max(dot(n, rimL), 0.0)) * ao;
            vec3 spec = env * fres * (0.62 - roughness * 0.28);

            vec3 l = normalize(vec3(0.35, -0.45, 0.82));
            vec3 h = normalize(l + view);
            float NoL = max(dot(n, l), 0.0);
            float NoH = max(dot(n, h), 0.0);
            float VoH = max(dot(view, h), 0.0);
            vec3 direct = (D_GGX(NoH, roughness) * G_Smith(NoV, NoL, roughness) * F_Schlick(VoH, f0)) * NoL * vec3(0.96, 0.98, 1.02);

            vec3 coatN = n;
            vec3 coatEnv = studioHdri(reflect(-view, coatN), coatRough);
            float coatF = 0.04 + 0.96 * pow(1.0 - NoV, 5.0);
            vec3 coat = coatEnv * coatF * clearcoat * (1.0 - coatRough);
            vec3 coatWide = studioHdri(reflect(-view, coatN), min(1.0, coatRough + 0.18));
            coat += coatWide * coatF * clearcoat * 0.14;
            coat += vec3(0.78, 0.82, 0.88) * pow(max(dot(reflect(-l, coatN), view), 0.0), 80.0) * clearcoat * 0.10;

            vec3 color = diffuse + spec + direct + coat;
            if (uSurface == 0) color += albedo * fres * 0.05 + coat * 0.12;
            if (uSurface == 1 && dot(albedo, albedo) < 0.08) {
                float glassF = 0.08 + 0.92 * pow(1.0 - NoV, 4.0);
                vec3 smoked = vec3(0.03, 0.045, 0.07);
                color = smoked * (0.42 + 0.18 * max(n.z, 0.0));
                color += studioHdri(reflect(-view, n), 0.04) * (0.10 + glassF * 0.16);
                color += vec3(0.45, 0.52, 0.62) * pow(max(dot(reflect(-l, n), view), 0.0), 96.0) * 0.22;
            }
            if (uSelected == 1) {
                float rim = pow(1.0 - NoV, 2.2);
                color += vec3(1.0, 0.74, 0.32) * rim * 0.55;
            }
            color = aces(color);
            color = pow(color, vec3(1.0 / 2.2));
            float alpha = uAlpha;
            if (uSurface == 1 && uAlpha < 0.99) alpha = clamp(uAlpha + (1.0 - NoV) * 0.10, 0.28, 0.48);
            frag = vec4(color, alpha);
        }
        """;

    private const string FloorVertexShader = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        uniform mat4 uViewProj;
        out vec3 vWorld;
        void main() {
            vWorld = aPos;
            gl_Position = uViewProj * vec4(aPos, 1.0);
        }
        """;

    private const string FloorFragmentShader = """
        #version 330 core
        in vec3 vWorld;
        uniform vec3 uEye;
        uniform vec3 uCarMin;
        uniform vec3 uCarMax;
        uniform vec4 uWheels[8];
        uniform int uWheelCount;
        out vec4 frag;
        void main() {
            float r = length(vWorld.xy);
            vec3 floorNear = vec3(0.145, 0.152, 0.162);
            vec3 wall = vec3(0.055, 0.060, 0.070);
            vec3 floorCol = mix(floorNear, wall, smoothstep(2.4, 12.5, r));
            float spot = exp(-r * r * 0.035);
            floorCol += vec3(0.030, 0.032, 0.036) * spot;
            vec3 view = normalize(uEye - vWorld);
            float fres = pow(1.0 - max(view.z, 0.0), 3.0);
            floorCol = mix(floorCol, wall, fres * 0.22);
            float shadow = 0.0;
            vec2 car = (vWorld.xy - (uCarMin.xy + uCarMax.xy) * 0.5) / max((uCarMax.xy - uCarMin.xy) * 0.62, vec2(0.4));
            shadow = max(shadow, exp(-dot(car, car) * 1.15) * 0.28);
            for (int i = 0; i < uWheelCount; i++) {
                vec2 d = (vWorld.xy - uWheels[i].xy) / vec2(0.16, 0.26);
                shadow = max(shadow, exp(-dot(d, d) * 2.4) * 0.90);
            }
            floorCol *= 1.0 - shadow;
            frag = vec4(pow(floorCol, vec3(1.0/2.2)), 1.0);
        }
        """;

    private const string ShadowFragmentShader = """
        #version 330 core
        in vec3 vWorld;
        uniform vec3 uCarMin;
        uniform vec3 uCarMax;
        uniform vec4 uWheels[8];
        uniform int uWheelCount;
        out vec4 frag;
        void main() {
            vec2 car = (vWorld.xy - (uCarMin.xy + uCarMax.xy) * 0.5) / max((uCarMax.xy - uCarMin.xy) * 0.52, vec2(0.35));
            float shadow = exp(-dot(car, car) * 1.05) * 0.55;
            for (int i = 0; i < uWheelCount; i++) {
                vec2 d = (vWorld.xy - uWheels[i].xy) / vec2(0.15, 0.24);
                shadow = max(shadow, exp(-dot(d, d) * 2.6) * 0.86);
            }
            if (shadow < 0.02) discard;
            frag = vec4(0.02, 0.022, 0.026, shadow);
        }
        """;

    private const string BackdropVertexShader = """
        #version 330 core
        out vec2 vUv;
        void main() {
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            vUv = p;
            gl_Position = vec4(p * 2.0 - 1.0, 0.999, 1.0);
        }
        """;

    private const string BackdropFragmentShader = """
        #version 330 core
        in vec2 vUv;
        out vec4 frag;
        void main() {
            vec3 top = vec3(0.204, 0.227, 0.275);
            vec3 mid = vec3(0.176, 0.196, 0.235);
            vec3 bot = vec3(0.137, 0.153, 0.184);
            vec3 col = mix(bot, mid, smoothstep(0.0, 0.42, vUv.y));
            col = mix(col, top, smoothstep(0.42, 1.0, vUv.y));
            frag = vec4(pow(col, vec3(1.0/2.2)), 1.0);
        }
        """;

    private const string LineVertexShader = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aColor;
        uniform mat4 uViewProj;
        out vec3 vColor;
        void main() {
            vColor = aColor;
            gl_Position = uViewProj * vec4(aPos, 1.0);
            gl_PointSize = 7.0;
        }
        """;

    private const string LineFragmentShader = """
        #version 330 core
        in vec3 vColor;
        out vec4 frag;
        void main() { frag = vec4(vColor, 1.0); }
        """;

    private const string TexVertexShader = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec2 aUv;
        uniform mat4 uViewProj;
        out vec2 vUv;
        void main() {
            vUv = aUv;
            gl_Position = uViewProj * vec4(aPos, 1.0);
        }
        """;

    private const string TexFragmentShader = """
        #version 330 core
        in vec2 vUv;
        uniform sampler2D uTex;
        out vec4 frag;
        void main() {
            vec4 c = texture(uTex, vUv);
            if (c.a < 0.05) discard;
            frag = vec4(c.rgb, c.a * 0.55);
        }
        """;

    private void BeginTerrainStroke(AvPoint position)
    {
        if (!TryTerrainHit(position, out var hit)) return;
        _terrainStroke = true;
        _flattenHeight = hit.Z;
        TerrainStrokeStarted?.Invoke();
        Project?.Map.Sculpt(hit.X, hit.Y, TerrainBrush, TerrainRadius, TerrainStrength, _flattenHeight);
        RequestRedraw();
    }

    private void ContinueTerrainStroke(AvPoint position)
    {
        if (!_terrainStroke || Project == null) return;
        if (!TryTerrainHit(position, out var hit)) return;
        Project.Map.Sculpt(hit.X, hit.Y, TerrainBrush, TerrainRadius, TerrainStrength, _flattenHeight);
        RequestRedraw();
    }

    private bool TryTerrainHit(AvPoint position, out Vector3 hit)
    {
        hit = default;
        if (Project == null || !Project.ShowTerrain) return false;
        Project.Map.EnsureGrid();
        var aspect = (float)(Bounds.Width / Math.Max(1, Bounds.Height));
        var nx = (float)(position.X / Math.Max(1, Bounds.Width) * 2 - 1);
        var ny = (float)(1 - position.Y / Math.Max(1, Bounds.Height) * 2);
        var ray = _camera.PointerRay(nx, ny, aspect);
        var mesh = Project.Map.BuildTerrainMesh();
        var bestT = float.MaxValue;
        var found = false;
        foreach (var (a, b, c) in mesh.Triangulate())
        {
            var v0 = mesh.Vertices[a].Position;
            var v1 = mesh.Vertices[b].Position;
            var v2 = mesh.Vertices[c].Position;
            if (!RayTriangle(ray.Origin, ray.Direction, v0, v1, v2, out var t) || t >= bestT) continue;
            bestT = t;
            hit = ray.Origin + ray.Direction * t;
            found = true;
        }
        return found;
    }

    private bool TryPickJBeam(AvPoint position)
    {
        if (Project?.JBeam == null) return false;
        var aspect = (float)(Bounds.Width / Math.Max(1, Bounds.Height));
        string? bestNode = null;
        var best = 14f;
        foreach (var node in Project.JBeam.Nodes)
        {
            var world = new Vector3((float)node.X, (float)node.Y, (float)node.Z);
            if (!_camera.Project(world, aspect, out var ndc)) continue;
            var sx = (ndc.X * 0.5f + 0.5f) * (float)Bounds.Width;
            var sy = (0.5f - ndc.Y * 0.5f) * (float)Bounds.Height;
            var d = MathF.Sqrt((sx - (float)position.X) * (sx - (float)position.X) + (sy - (float)position.Y) * (sy - (float)position.Y));
            if (d < best)
            {
                best = d;
                bestNode = node.Id;
            }
        }
        if (bestNode != null)
        {
            Project.SelectedJBeamNode = bestNode;
            JBeamNodePicked?.Invoke(bestNode);
            RequestRedraw();
            return true;
        }

        string? bestA = null, bestB = null;
        best = 10f;
        foreach (var beam in Project.JBeam.Beams)
        {
            var a = Project.JBeam.FindNode(beam.IdA);
            var b = Project.JBeam.FindNode(beam.IdB);
            if (a == null || b == null) continue;
            if (!_camera.Project(new Vector3((float)a.X, (float)a.Y, (float)a.Z), aspect, out var na)) continue;
            if (!_camera.Project(new Vector3((float)b.X, (float)b.Y, (float)b.Z), aspect, out var nb)) continue;
            var ax = (na.X * 0.5f + 0.5f) * (float)Bounds.Width;
            var ay = (0.5f - na.Y * 0.5f) * (float)Bounds.Height;
            var bx = (nb.X * 0.5f + 0.5f) * (float)Bounds.Width;
            var by = (0.5f - nb.Y * 0.5f) * (float)Bounds.Height;
            var d = DistanceToSegment((float)position.X, (float)position.Y, ax, ay, bx, by);
            if (d < best)
            {
                best = d;
                bestA = beam.IdA;
                bestB = beam.IdB;
            }
        }
        if (bestA == null || bestB == null) return false;
        Project.SelectedJBeamBeam = bestA + "|" + bestB;
        JBeamBeamPicked?.Invoke(bestA, bestB);
        RequestRedraw();
        return true;
    }

    private void DrawJBeamGl(float[] viewProj)
    {
        if (Project?.ShowJBeam != true || Project.JBeam == null) return;
        var lines = new List<float>();
        var points = new List<float>();
        foreach (var beam in Project.JBeam.Beams)
        {
            var a = Project.JBeam.FindNode(beam.IdA);
            var b = Project.JBeam.FindNode(beam.IdB);
            if (a == null || b == null) continue;
            var color = BeamColor(beam);
            AddLine(lines, new Vector3((float)a.X, (float)a.Y, (float)a.Z), color);
            AddLine(lines, new Vector3((float)b.X, (float)b.Y, (float)b.Z), color);
        }
        foreach (var tri in Project.JBeam.Triangles)
        {
            var a = Project.JBeam.FindNode(tri.A);
            var b = Project.JBeam.FindNode(tri.B);
            var c = Project.JBeam.FindNode(tri.C);
            if (a == null || b == null || c == null) continue;
            var color = new Vector3(0.35f, 0.75f, 0.95f);
            AddLine(lines, new Vector3((float)a.X, (float)a.Y, (float)a.Z), color);
            AddLine(lines, new Vector3((float)b.X, (float)b.Y, (float)b.Z), color);
            AddLine(lines, new Vector3((float)b.X, (float)b.Y, (float)b.Z), color);
            AddLine(lines, new Vector3((float)c.X, (float)c.Y, (float)c.Z), color);
            AddLine(lines, new Vector3((float)c.X, (float)c.Y, (float)c.Z), color);
            AddLine(lines, new Vector3((float)a.X, (float)a.Y, (float)a.Z), color);
        }
        DrawLines(lines, viewProj);
        foreach (var node in Project.JBeam.Nodes)
        {
            var selected = node.Id == Project.SelectedJBeamNode;
            AddLine(points, new Vector3((float)node.X, (float)node.Y, (float)node.Z), selected ? new Vector3(1f, 0.85f, 0.2f) : new Vector3(0.95f, 0.95f, 0.95f));
        }
        var cog = new Vector3((float)Project.JBeam.CogX, (float)Project.JBeam.CogY, (float)Project.JBeam.CogZ);
        AddLine(points, cog, new Vector3(1f, 0.3f, 0.2f));
        if (points.Count == 0 || _gl == null) return;
        _gl.UseProgram(_lineProgram);
        SetMatrix(_lineProgram, "uViewProj", viewProj);
        if (!_gles)
            _gl.Enable(EnableCap.ProgramPointSize);
        UploadLines(points);
        _gl.DrawArrays(PrimitiveType.Points, 0, (uint)(points.Count / 6));
    }

    private void DrawTerrainGl(float[] viewProj)
    {
        if (Project?.ShowTerrain != true) return;
        Project.Map.EnsureGrid();
        var mesh = Project.Map.BuildTerrainMesh();
        var lines = new List<float>();
        var color = new Vector3(0.32f, 0.55f, 0.28f);
        mesh.RecalculateEdges();
        foreach (var edge in mesh.Edges)
        {
            AddLine(lines, mesh.Vertices[edge.A].Position, color);
            AddLine(lines, mesh.Vertices[edge.B].Position, color);
        }
        foreach (var road in Project.Map.Roads)
        {
            var roadMesh = Project.Map.BuildRoadMesh(road);
            roadMesh.RecalculateEdges();
            foreach (var edge in roadMesh.Edges)
            {
                AddLine(lines, roadMesh.Vertices[edge.A].Position, new Vector3(0.25f, 0.25f, 0.28f));
                AddLine(lines, roadMesh.Vertices[edge.B].Position, new Vector3(0.25f, 0.25f, 0.28f));
            }
        }
        if (Project.Map.ShowWater)
        {
            var half = Project.Map.GridSize * Project.Map.SquareSize * 0.5f;
            var z = Project.Map.WaterHeight;
            var water = new Vector3(0.2f, 0.4f, 0.7f);
            AddLine(lines, new Vector3(-half, -half, z), water);
            AddLine(lines, new Vector3(half, -half, z), water);
            AddLine(lines, new Vector3(half, -half, z), water);
            AddLine(lines, new Vector3(half, half, z), water);
            AddLine(lines, new Vector3(half, half, z), water);
            AddLine(lines, new Vector3(-half, half, z), water);
            AddLine(lines, new Vector3(-half, half, z), water);
            AddLine(lines, new Vector3(-half, -half, z), water);
        }
        foreach (var prop in Project.Map.Props)
        {
            prop.Mesh.RecalculateEdges();
            foreach (var edge in prop.Mesh.Edges)
            {
                AddLine(lines, prop.Mesh.Vertices[edge.A].Position + prop.Position, new Vector3(0.78f, 0.72f, 0.55f));
                AddLine(lines, prop.Mesh.Vertices[edge.B].Position + prop.Position, new Vector3(0.78f, 0.72f, 0.55f));
            }
        }
        DrawLines(lines, viewProj);
    }

    private void DrawSoftwareJBeam(DrawingContext context, Func<Vector3, (bool Ok, Avalonia.Point Point)> map)
    {
        if (Project?.ShowJBeam != true || Project.JBeam == null) return;
        foreach (var beam in Project.JBeam.Beams)
        {
            var a = Project.JBeam.FindNode(beam.IdA);
            var b = Project.JBeam.FindNode(beam.IdB);
            if (a == null || b == null) continue;
            var pa = map(new Vector3((float)a.X, (float)a.Y, (float)a.Z));
            var pb = map(new Vector3((float)b.X, (float)b.Y, (float)b.Z));
            if (!pa.Ok || !pb.Ok) continue;
            var c = BeamColor(beam);
            context.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255))), 1.2), pa.Point, pb.Point);
        }
        foreach (var tri in Project.JBeam.Triangles)
        {
            var a = Project.JBeam.FindNode(tri.A);
            var b = Project.JBeam.FindNode(tri.B);
            var c = Project.JBeam.FindNode(tri.C);
            if (a == null || b == null || c == null) continue;
            var pen = new Pen(new SolidColorBrush(Color.Parse("#59BFFF")), 1);
            var pa = map(new Vector3((float)a.X, (float)a.Y, (float)a.Z));
            var pb = map(new Vector3((float)b.X, (float)b.Y, (float)b.Z));
            var pc = map(new Vector3((float)c.X, (float)c.Y, (float)c.Z));
            if (pa.Ok && pb.Ok) context.DrawLine(pen, pa.Point, pb.Point);
            if (pb.Ok && pc.Ok) context.DrawLine(pen, pb.Point, pc.Point);
            if (pc.Ok && pa.Ok) context.DrawLine(pen, pc.Point, pa.Point);
        }
        foreach (var node in Project.JBeam.Nodes)
        {
            var p = map(new Vector3((float)node.X, (float)node.Y, (float)node.Z));
            if (!p.Ok) continue;
            var brush = node.Id == Project.SelectedJBeamNode ? Brushes.Gold : Brushes.White;
            context.DrawEllipse(brush, null, p.Point, 3, 3);
        }
        var cog = map(new Vector3((float)Project.JBeam.CogX, (float)Project.JBeam.CogY, (float)Project.JBeam.CogZ));
        if (cog.Ok) context.DrawEllipse(Brushes.OrangeRed, null, cog.Point, 6, 6);
    }

    private void DrawSoftwareTerrain(DrawingContext context, Func<Vector3, (bool Ok, Avalonia.Point Point)> map)
    {
        if (Project?.ShowTerrain != true) return;
        Project.Map.EnsureGrid();
        var mesh = Project.Map.BuildTerrainMesh();
        var pen = new Pen(new SolidColorBrush(Color.Parse("#4E8A45")), 1);
        mesh.RecalculateEdges();
        foreach (var edge in mesh.Edges)
        {
            var a = map(mesh.Vertices[edge.A].Position);
            var b = map(mesh.Vertices[edge.B].Position);
            if (a.Ok && b.Ok) context.DrawLine(pen, a.Point, b.Point);
        }
        var roadPen = new Pen(new SolidColorBrush(Color.Parse("#3A3D42")), 2);
        foreach (var road in Project.Map.Roads)
        {
            var roadMesh = Project.Map.BuildRoadMesh(road);
            roadMesh.RecalculateEdges();
            foreach (var edge in roadMesh.Edges)
            {
                var a = map(roadMesh.Vertices[edge.A].Position);
                var b = map(roadMesh.Vertices[edge.B].Position);
                if (a.Ok && b.Ok) context.DrawLine(roadPen, a.Point, b.Point);
            }
        }
        var propPen = new Pen(new SolidColorBrush(Color.Parse("#C8B48A")), 1.2);
        foreach (var prop in Project.Map.Props)
        {
            prop.Mesh.RecalculateEdges();
            foreach (var edge in prop.Mesh.Edges)
            {
                var a = map(prop.Mesh.Vertices[edge.A].Position + prop.Position);
                var b = map(prop.Mesh.Vertices[edge.B].Position + prop.Position);
                if (a.Ok && b.Ok) context.DrawLine(propPen, a.Point, b.Point);
            }
        }
        if (Project.Map.ShowWater)
        {
            var half = Project.Map.GridSize * Project.Map.SquareSize * 0.5f;
            var z = Project.Map.WaterHeight;
            var waterPen = new Pen(new SolidColorBrush(Color.Parse("#3A78C2")), 1.4);
            void Water(Vector3 a, Vector3 b)
            {
                var pa = map(a);
                var pb = map(b);
                if (pa.Ok && pb.Ok) context.DrawLine(waterPen, pa.Point, pb.Point);
            }
            Water(new Vector3(-half, -half, z), new Vector3(half, -half, z));
            Water(new Vector3(half, -half, z), new Vector3(half, half, z));
            Water(new Vector3(half, half, z), new Vector3(-half, half, z));
            Water(new Vector3(-half, half, z), new Vector3(-half, -half, z));
        }
    }

    private static Vector3 BeamColor(JBeamBeam beam)
    {
        if (!string.IsNullOrWhiteSpace(beam.BreakGroup)) return new Vector3(0.95f, 0.45f, 0.15f);
        if (beam.Role == "Suspension" || beam.Section == "Suspension") return new Vector3(0.35f, 0.85f, 0.45f);
        if (beam.Role == "Crumple" || beam.Section is "FrontCrumple" or "RearCrumple") return new Vector3(0.95f, 0.75f, 0.2f);
        if (beam.Section is "Firewall" or "Pillars" or "Roof" or "Floorpan") return new Vector3(0.35f, 0.55f, 0.95f);
        return new Vector3(0.75f, 0.78f, 0.82f);
    }

    private static float DistanceToSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var len = dx * dx + dy * dy;
        var t = len < 1e-6f ? 0 : Math.Clamp(((px - ax) * dx + (py - ay) * dy) / len, 0, 1);
        var qx = ax + dx * t;
        var qy = ay + dy * t;
        return MathF.Sqrt((px - qx) * (px - qx) + (py - qy) * (py - qy));
    }

    private sealed class AvaloniaNativeContext : INativeContext
    {
        private readonly GlInterface _gl;
        public AvaloniaNativeContext(GlInterface gl) => _gl = gl;
        public nint GetProcAddress(string proc, int? slot = null) => _gl.GetProcAddress(proc);
        public bool TryGetProcAddress(string proc, out nint addr, int? slot = null)
        {
            addr = _gl.GetProcAddress(proc);
            return addr != 0;
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Ordinary control used when OpenGL cannot start. OpenGlControlBase stops requesting frames
    /// after a failed init, so the software picture has to live on a control that can invalidate itself.
    /// </summary>
    private sealed class SoftwareLayer : Control
    {
        private readonly StudioViewport _owner;

        public SoftwareLayer(StudioViewport owner) => _owner = owner;

        public override void Render(DrawingContext context)
        {
            _owner._redrawQueued = false;
            _owner._lastFrameMs = _owner._frameClock.ElapsedMilliseconds;
            _owner.NoteFrame();
            _owner.DrawSoftware(context);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            _owner.BeginPointer(e);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            _owner.DragPointer(e);
            e.Handled = true;
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            _owner.ClearBrushHover();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            _owner.EndPointer(e);
            e.Handled = true;
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e) => _owner.ZoomPointer(e);
    }

    /// <summary>
    /// Transparent hit-test surface above the OpenGL control. Avalonia OpenGlControlBase
    /// has no draw list, so pointer events never reach it unless a visible overlay catches them.
    /// </summary>
    private sealed class InputLayer : Control, ICustomHitTest
    {
        private readonly StudioViewport _owner;

        public InputLayer(StudioViewport owner)
        {
            _owner = owner;
            ClipToBounds = true;
            IsHitTestVisible = true;
        }

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var right = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
            var placing = _owner.FixturePlaceMode || _owner.FixtureDragMode;
            _owner.BeginPointer(e);
            if (!(placing && right))
                e.Pointer.Capture(this);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            _owner.DragPointer(e);
            e.Handled = true;
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            _owner.ClearBrushHover();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            _owner.EndPointer(e);
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            _owner.ZoomPointer(e);
            e.Handled = true;
        }
    }
}
