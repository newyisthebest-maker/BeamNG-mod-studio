// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Core;
using Silk.NET.OpenGL;

namespace BMS.Viewport;

public sealed partial class StudioViewport
{
    private readonly Dictionary<int, GpuMesh> _batches = new();
    private readonly HashSet<Guid> _batchedIds = new();
    private int _batchSignature = int.MinValue;

    private bool IsBatched(SceneObject obj) =>
        Shading != ShadingMode.Wireframe && Shading != ShadingMode.XRay && _batchedIds.Contains(obj.Id);

    private void ReleaseBatches()
    {
        foreach (var mesh in _batches.Values)
            DeleteGpu(mesh);
        _batches.Clear();
        _batchedIds.Clear();
        _batchSignature = int.MinValue;
    }

    private unsafe void DrawMaterialBatches(float[] viewProj, Vector3 eye, Vector4 clip)
    {
        EnsureBatches();
        var gl = _gl!;
        foreach (var passGlass in new[] { false, true })
        {
            foreach (var pair in _batches)
            {
                var glass = pair.Key == 1;
                if (glass != passGlass) continue;
                var gpu = pair.Value;
                if (gpu.IndexCount == 0) continue;
                DrawBatch(gpu, pair.Key, viewProj, eye, clip, glass);
            }
        }
        _ = gl;
    }

    private unsafe void DrawBatch(GpuMesh gpu, int surface, float[] viewProj, Vector3 eye, Vector4 clip, bool glass)
    {
        var gl = _gl!;
        gl.UseProgram(_program);
        SetMatrix(_program, "uViewProj", viewProj);
        SetMatrix(_program, "uModel", ToArray(Matrix4x4.Identity));
        gl.Uniform3(gl.GetUniformLocation(_program, "uEye"), eye.X, eye.Y, eye.Z);
        gl.Uniform4(gl.GetUniformLocation(_program, "uClip"), clip.X, clip.Y, clip.Z, clip.W);
        gl.Uniform1(gl.GetUniformLocation(_program, "uAlpha"), glass ? 0.36f : 1f);
        gl.Uniform1(gl.GetUniformLocation(_program, "uMetallic"), surface == 2 ? 0.96f : surface == 3 ? 0.0f : surface == 0 ? 0.75f : surface == 1 ? 0.08f : surface == 6 ? 0.04f : 0.05f);
        gl.Uniform1(gl.GetUniformLocation(_program, "uRoughness"), surface == 1 ? 0.07f : surface == 2 ? 0.10f : surface == 3 ? 0.88f : surface == 6 ? 0.72f : surface == 0 ? 0.22f : 0.28f);
        gl.Uniform1(gl.GetUniformLocation(_program, "uClearcoat"), surface == 0 ? 1f : surface == 1 ? 0.35f : 0f);
        gl.Uniform1(gl.GetUniformLocation(_program, "uClearcoatRoughness"), surface == 0 ? 0.04f : 0.08f);
        gl.Uniform1(gl.GetUniformLocation(_program, "uIor"), surface == 1 ? 1.52f : 1.5f);
        gl.Uniform1(gl.GetUniformLocation(_program, "uSurface"), surface);
        gl.Uniform1(gl.GetUniformLocation(_program, "uRoofCut"), -1f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, WhiteTexture());
        gl.Uniform1(gl.GetUniformLocation(_program, "uAlbedo"), 0);
        gl.Uniform1(gl.GetUniformLocation(_program, "uHasAlbedo"), 0);
        gl.Uniform1(gl.GetUniformLocation(_program, "uSelected"), 0);

        if (glass)
        {
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.Blend);
            gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            gl.DepthMask(false);
        }
        else
        {
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Disable(EnableCap.Blend);
            gl.DepthMask(true);
        }

        gl.BindVertexArray(gpu.Vao);
        gl.DrawElements(PrimitiveType.Triangles, (uint)gpu.IndexCount, DrawElementsType.UnsignedInt, null);

        if (glass)
        {
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Enable(EnableCap.CullFace);
        }
    }

    private unsafe void EnsureBatches()
    {
        if (Project == null || _gl == null) return;
        var signature = BatchSignature();
        if (signature == _batchSignature) return;
        ReleaseBatches();
        _batchSignature = signature;
        if (!CanUseBatches()) return;

        var groups = new Dictionary<int, List<SceneObject>>();
        foreach (var obj in Project.Objects)
        {
            if (!CanBatch(obj)) continue;
            var surface = SurfaceCode(obj);
            if (!groups.TryGetValue(surface, out var list))
            {
                list = new List<SceneObject>();
                groups[surface] = list;
            }
            list.Add(obj);
            _batchedIds.Add(obj.Id);
        }

        foreach (var pair in groups)
            _batches[pair.Key] = UploadBatch(pair.Value);
    }

    private bool CanUseBatches()
    {
        if (Project == null) return false;
        if (Shading == ShadingMode.Wireframe || Shading == ShadingMode.XRay) return false;
        if (Project.HideRoof || Project.HalfCarCutaway || Project.Cutaway > 0.001) return false;
        return true;
    }

    private bool CanBatch(SceneObject obj)
    {
        if (Project == null) return false;
        if (!SceneGraph.IsEffectivelyVisible(Project, obj) || obj.Mesh.Faces.Count == 0) return false;
        if (obj.Selected) return false;
        if (!string.IsNullOrWhiteSpace(obj.FixtureId)) return false;
        if (obj.AlbedoPng is { Length: > 8 }) return false;
        if (obj.Mesh.Vertices.Exists(v => v.HasVertexColor)) return false;
        if (obj.Surface == "Glass" && obj.Opacity >= 0.99f) return false;
        return true;
    }

    private int BatchSignature()
    {
        if (Project == null) return 0;
        var hash = new HashCode();
        hash.Add(SceneVersion);
        hash.Add((int)Shading);
        hash.Add((int)EditMode);
        hash.Add(Project.HideRoof);
        hash.Add(Project.HalfCarCutaway);
        hash.Add(Project.Cutaway);
        foreach (var obj in Project.Objects)
        {
            hash.Add(obj.Id);
            hash.Add(obj.Mesh.Version);
            hash.Add(obj.Visible);
            hash.Add(obj.Selected);
            hash.Add(obj.Surface);
            hash.Add(obj.BaseColor);
            hash.Add(obj.FixtureId);
            hash.Add(obj.Transform.Translation);
            hash.Add(obj.Transform.RotationDegrees);
            hash.Add(obj.Transform.Scale);
        }
        return hash.ToHashCode();
    }

    private unsafe GpuMesh UploadBatch(List<SceneObject> objects)
    {
        var verts = new List<float>();
        var indices = new List<uint>();
        foreach (var obj in objects)
        {
            var world = Project == null ? obj.Transform.ToMatrix() : SceneGraph.WorldMatrix(Project, obj);
            var color = ObjectColor(obj);
            var start = (uint)(verts.Count / 12);
            foreach (var v in obj.Mesh.Vertices)
            {
                var p = Vector3.Transform(v.Position, world);
                var n = Vector3.TransformNormal(v.Normal, world);
                if (n.LengthSquared() > 1e-10f) n = Vector3.Normalize(n);
                verts.Add(p.X); verts.Add(p.Y); verts.Add(p.Z);
                verts.Add(n.X); verts.Add(n.Y); verts.Add(n.Z);
                verts.Add(v.Uv.X); verts.Add(v.Uv.Y);
                verts.Add(color.X); verts.Add(color.Y); verts.Add(color.Z); verts.Add(1f);
            }
            foreach (var (a, b, c) in obj.Mesh.Triangulate())
            {
                indices.Add(start + (uint)a);
                indices.Add(start + (uint)b);
                indices.Add(start + (uint)c);
            }
        }

        var gpu = new GpuMesh
        {
            Vao = _gl!.GenVertexArray(),
            Vbo = _gl.GenBuffer(),
            Ebo = _gl.GenBuffer(),
            IndexCount = indices.Count
        };
        var vertArr = verts.ToArray();
        var indexArr = indices.ToArray();
        _gl.BindVertexArray(gpu.Vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.Vbo);
        fixed (float* p = vertArr)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertArr.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, gpu.Ebo);
        fixed (uint* p = indexArr)
            _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(indexArr.Length * sizeof(uint)), p, BufferUsageARB.StaticDraw);
        const int stride = 12 * sizeof(float);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, (void*)(6 * sizeof(float)));
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribPointer(3, 4, VertexAttribPointerType.Float, false, stride, (void*)(8 * sizeof(float)));
        return gpu;
    }
}
