// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Core;
using BMS.Geometry;
using Silk.NET.OpenGL;

namespace BMS.Viewport;

public sealed partial class StudioViewport
{
    private readonly Dictionary<Guid, GpuMesh> _gpu = new();
    private readonly Dictionary<Guid, MeshAccel> _accel = new();
    private readonly Dictionary<Guid, uint> _albedo = new();
    private GpuMesh? _floorGpu;
    private GpuMesh? _shadowGpu;
    private EditableMesh? _previewUploaded;
    private EditableMesh? _previewMirrorUploaded;
    private Vector3 _lastPreview;
    private uint _whiteTex;

    private sealed class GpuMesh
    {
        public uint Vao;
        public uint Vbo;
        public uint Ebo;
        public int Version = -1;
        public int IndexCount;
        public int ColorKey;
        public uint EdgeVao;
        public uint EdgeVbo;
        public int EdgeVersion = -1;
        public int EdgeCount;
        public int EdgeColorKey;
    }

    private void ReleaseGpuCache()
    {
        if (_gl == null) return;
        foreach (var mesh in _gpu.Values)
            DeleteGpu(mesh);
        _gpu.Clear();
        ReleaseBatches();
        if (_floorGpu != null) DeleteGpu(_floorGpu);
        _floorGpu = null;
        if (_shadowGpu != null) DeleteGpu(_shadowGpu);
        _shadowGpu = null;
        foreach (var tex in _albedo.Values)
            _gl.DeleteTexture(tex);
        _albedo.Clear();
        if (_whiteTex != 0) _gl.DeleteTexture(_whiteTex);
        _whiteTex = 0;
        _accel.Clear();
    }

    private void DeleteGpu(GpuMesh mesh)
    {
        if (_gl == null) return;
        if (mesh.Vbo != 0) _gl.DeleteBuffer(mesh.Vbo);
        if (mesh.Ebo != 0) _gl.DeleteBuffer(mesh.Ebo);
        if (mesh.Vao != 0) _gl.DeleteVertexArray(mesh.Vao);
        if (mesh.EdgeVbo != 0) _gl.DeleteBuffer(mesh.EdgeVbo);
        if (mesh.EdgeVao != 0) _gl.DeleteVertexArray(mesh.EdgeVao);
    }

    private bool PreviewMoved()
    {
        if (Vector3.DistanceSquared(_lastPreview, PreviewPosition) < 1e-8f) return false;
        _lastPreview = PreviewPosition;
        return true;
    }

    private unsafe void DrawBackdrop()
    {
        var gl = _gl!;
        gl.Disable(EnableCap.DepthTest);
        gl.UseProgram(_backdropProgram);
        gl.BindVertexArray(_vao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.Enable(EnableCap.DepthTest);
    }

    private unsafe void DrawShowroomFloor(float[] viewProj)
    {
        var gl = _gl!;
        EnsureFloor();
        if (_floorGpu == null) return;
        gl.UseProgram(_floorProgram);
        SetMatrix(_floorProgram, "uViewProj", viewProj);
        var eye = _camera.GetFrame().Eye;
        gl.Uniform3(gl.GetUniformLocation(_floorProgram, "uEye"), eye.X, eye.Y, eye.Z);

        var bounds = Project == null ? Aabb.Empty : SceneGraph.VehicleBounds(Project);
        if (bounds.IsEmpty)
        {
            bounds = new Aabb(new Vector3(-0.9f, -2.2f, 0f), new Vector3(0.9f, 2.2f, 1.4f));
        }
        gl.Uniform3(gl.GetUniformLocation(_floorProgram, "uCarMin"), bounds.Min.X, bounds.Min.Y, bounds.Min.Z);
        gl.Uniform3(gl.GetUniformLocation(_floorProgram, "uCarMax"), bounds.Max.X, bounds.Max.Y, bounds.Max.Z);

        var wheels = new List<Vector4>();
        if (Project != null)
        {
            foreach (var obj in Project.Objects)
            {
                if (!obj.Name.Contains("Tire", StringComparison.OrdinalIgnoreCase) && !obj.Name.Contains("Tyre", StringComparison.OrdinalIgnoreCase)) continue;
                if (!SceneGraph.IsEffectivelyVisible(Project, obj)) continue;
                var wb = SceneGraph.WorldBounds(Project, obj);
                if (wb.IsEmpty) continue;
                wheels.Add(new Vector4(wb.Center.X, wb.Center.Y, wb.Center.Z, MathF.Max(wb.Size.Z * 0.5f, 0.2f)));
                if (wheels.Count == 8) break;
            }
        }
        gl.Uniform1(gl.GetUniformLocation(_floorProgram, "uWheelCount"), wheels.Count);
        for (var i = 0; i < wheels.Count; i++)
            gl.Uniform4(gl.GetUniformLocation(_floorProgram, $"uWheels[{i}]"), wheels[i].X, wheels[i].Y, wheels[i].Z, wheels[i].W);

        gl.Disable(EnableCap.CullFace);
        gl.BindVertexArray(_floorGpu.Vao);
        gl.DrawElements(PrimitiveType.Triangles, (uint)_floorGpu.IndexCount, DrawElementsType.UnsignedInt, null);
        DrawContactShadow(viewProj, bounds, wheels);
        gl.Enable(EnableCap.CullFace);
        gl.CullFace(TriangleFace.Back);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    private unsafe void EnsureFloor()
    {
        if (_gl == null || _floorGpu != null) return;
        const float extent = 16f;
        float[] verts =
        [
            -extent, -extent, 0f,
            extent, -extent, 0f,
            extent, extent, 0f,
            -extent, extent, 0f
        ];
        uint[] indices = [0, 1, 2, 0, 2, 3];
        _floorGpu = UploadStatic(verts, indices, 3);
    }

    private unsafe void DrawContactShadow(float[] viewProj, Aabb bounds, List<Vector4> wheels)
    {
        var gl = _gl!;
        if (_shadowGpu == null)
        {
            const float extent = 8f;
            float[] verts =
            [
                -extent, -extent, 0.004f,
                extent, -extent, 0.004f,
                extent, extent, 0.004f,
                -extent, extent, 0.004f
            ];
            uint[] indices = [0, 1, 2, 0, 2, 3];
            _shadowGpu = UploadStatic(verts, indices, 3);
        }
        gl.UseProgram(_shadowProgram);
        SetMatrix(_shadowProgram, "uViewProj", viewProj);
        gl.Uniform3(gl.GetUniformLocation(_shadowProgram, "uCarMin"), bounds.Min.X, bounds.Min.Y, bounds.Min.Z);
        gl.Uniform3(gl.GetUniformLocation(_shadowProgram, "uCarMax"), bounds.Max.X, bounds.Max.Y, bounds.Max.Z);
        gl.Uniform1(gl.GetUniformLocation(_shadowProgram, "uWheelCount"), wheels.Count);
        for (var i = 0; i < wheels.Count; i++)
            gl.Uniform4(gl.GetUniformLocation(_shadowProgram, $"uWheels[{i}]"), wheels[i].X, wheels[i].Y, wheels[i].Z, wheels[i].W);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        gl.DepthMask(false);
        gl.BindVertexArray(_shadowGpu.Vao);
        gl.DrawElements(PrimitiveType.Triangles, (uint)_shadowGpu.IndexCount, DrawElementsType.UnsignedInt, null);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    private unsafe GpuMesh UploadStatic(float[] verts, uint[] indices, int strideFloats)
    {
        var gl = _gl!;
        var mesh = new GpuMesh
        {
            Vao = gl.GenVertexArray(),
            Vbo = gl.GenBuffer(),
            Ebo = gl.GenBuffer(),
            IndexCount = indices.Length
        };
        gl.BindVertexArray(mesh.Vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, mesh.Vbo);
        fixed (float* p = verts)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, mesh.Ebo);
        fixed (uint* p = indices)
            gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(indices.Length * sizeof(uint)), p, BufferUsageARB.StaticDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, (uint)(strideFloats * sizeof(float)), (void*)0);
        return mesh;
    }

    private unsafe void DrawCachedSolid(SceneObject obj, float[] viewProj, Vector3 eye, Vector4 clip, bool selected)
    {
        var gl = _gl!;
        var gpu = EnsureSolid(obj, selected);
        if (gpu.IndexCount == 0) return;

        var world = Project == null ? obj.Transform.ToMatrix() : SceneGraph.WorldMatrix(Project, obj);
        var surface = SurfaceCode(obj);
        var glass = surface == 1 || obj.Category.ToString() == "Window";
        var translucentGlass = glass && obj.Opacity < 0.99f;
        var alpha = Shading == ShadingMode.XRay ? 0.38f : translucentGlass ? Math.Clamp(obj.Opacity <= 0f ? 0.35f : obj.Opacity, 0.28f, 0.48f) : 1f;
        var roughness = obj.Roughness > 0.001f ? obj.Roughness : 1f - Math.Clamp(obj.Gloss, 0f, 1f);
        var clearcoat = obj.Clearcoat;
        if (surface == 0 && clearcoat <= 0f) clearcoat = 1f;
        if (surface == 3) clearcoat = 0f;

        gl.UseProgram(_program);
        SetMatrix(_program, "uViewProj", viewProj);
        SetMatrix(_program, "uModel", ToArray(world));
        gl.Uniform3(gl.GetUniformLocation(_program, "uEye"), eye.X, eye.Y, eye.Z);
        gl.Uniform4(gl.GetUniformLocation(_program, "uClip"), clip.X, clip.Y, clip.Z, clip.W);
        gl.Uniform1(gl.GetUniformLocation(_program, "uAlpha"), alpha);
        gl.Uniform1(gl.GetUniformLocation(_program, "uMetallic"), Math.Clamp(obj.Metallic, 0f, 1f));
        gl.Uniform1(gl.GetUniformLocation(_program, "uRoughness"), Math.Clamp(roughness, 0.04f, 1f));
        gl.Uniform1(gl.GetUniformLocation(_program, "uClearcoat"), Math.Clamp(clearcoat, 0f, 1f));
        gl.Uniform1(gl.GetUniformLocation(_program, "uClearcoatRoughness"), obj.ClearcoatRoughness <= 0f ? 0.08f : obj.ClearcoatRoughness);
        gl.Uniform1(gl.GetUniformLocation(_program, "uIor"), obj.Ior <= 0f ? 1.5f : obj.Ior);
        gl.Uniform1(gl.GetUniformLocation(_program, "uSurface"), surface);
        var roof = RoofCutZ(obj);
        gl.Uniform1(gl.GetUniformLocation(_program, "uRoofCut"), roof ?? -1f);

        var tex = EnsureAlbedo(obj);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, tex);
        gl.Uniform1(gl.GetUniformLocation(_program, "uAlbedo"), 0);
        gl.Uniform1(gl.GetUniformLocation(_program, "uHasAlbedo"), obj.AlbedoPng is { Length: > 8 } ? 1 : 0);
        gl.Uniform1(gl.GetUniformLocation(_program, "uSelected"), selected ? 1 : 0);

        if (translucentGlass || Shading == ShadingMode.XRay)
        {
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.Blend);
            gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            gl.DepthMask(false);
        }
        else if (obj.TwoSided)
        {
            gl.Disable(EnableCap.CullFace);
            gl.Disable(EnableCap.Blend);
            gl.DepthMask(true);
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

        if (translucentGlass || Shading == ShadingMode.XRay)
        {
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            if (!obj.TwoSided)
                gl.Enable(EnableCap.CullFace);
        }
    }

    private unsafe GpuMesh EnsureSolid(SceneObject obj, bool selected)
    {
        var key = obj.Mesh == PreviewMesh || obj.Mesh == PreviewMirrorMesh ? (obj.Mesh == PreviewMirrorMesh ? PreviewMirrorKey : PreviewKey) : obj.Id;
        if (!_gpu.TryGetValue(key, out var gpu))
        {
            gpu = new GpuMesh();
            _gpu[key] = gpu;
        }
        var color = ObjectColor(obj);
        var colorKey = HashCode.Combine(color.X, color.Y, color.Z, obj.Surface, obj.BaseColor);
        _ = selected;
        var mesh = obj.Mesh;
        if (mesh.Vertices.Exists(v => v.Normal.LengthSquared() < 1e-10f))
            mesh.RecalculateNormals();
        if ((key == PreviewKey || key == PreviewMirrorKey) && !ReferenceEquals(key == PreviewMirrorKey ? _previewMirrorUploaded : _previewUploaded, mesh))
            gpu.Version = -1;
        if (gpu.Version == mesh.Version && gpu.ColorKey == colorKey && gpu.IndexCount > 0)
            return gpu;

        var vertCount = mesh.Vertices.Count;
        var verts = new float[vertCount * 12];
        for (var i = 0; i < vertCount; i++)
        {
            var v = mesh.Vertices[i];
            var o = i * 12;
            verts[o] = v.Position.X; verts[o + 1] = v.Position.Y; verts[o + 2] = v.Position.Z;
            verts[o + 3] = v.Normal.X; verts[o + 4] = v.Normal.Y; verts[o + 5] = v.Normal.Z;
            verts[o + 6] = v.Uv.X; verts[o + 7] = v.Uv.Y;
            var painted = v.HasVertexColor ? v.Color : Vector3.One;
            if (!string.IsNullOrWhiteSpace(obj.BaseColor))
                painted *= color;
            else if (!v.HasVertexColor)
                painted = color;
            verts[o + 8] = painted.X; verts[o + 9] = painted.Y; verts[o + 10] = painted.Z; verts[o + 11] = 1f;
        }
        var indices = new List<uint>(mesh.TriangleCount * 3);
        foreach (var (a, b, c) in mesh.Triangulate())
        {
            indices.Add((uint)a);
            indices.Add((uint)b);
            indices.Add((uint)c);
        }

        var gl = _gl!;
        if (gpu.Vao == 0)
        {
            gpu.Vao = gl.GenVertexArray();
            gpu.Vbo = gl.GenBuffer();
            gpu.Ebo = gl.GenBuffer();
        }
        gl.BindVertexArray(gpu.Vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.Vbo);
        fixed (float* p = verts)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        var iarr = indices.ToArray();
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, gpu.Ebo);
        fixed (uint* p = iarr)
            gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(iarr.Length * sizeof(uint)), p, BufferUsageARB.StaticDraw);
        const int stride = 12 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, (void*)(6 * sizeof(float)));
        gl.EnableVertexAttribArray(3);
        gl.VertexAttribPointer(3, 4, VertexAttribPointerType.Float, false, stride, (void*)(8 * sizeof(float)));
        gpu.Version = mesh.Version;
        gpu.ColorKey = colorKey;
        gpu.IndexCount = iarr.Length;
        if (key == PreviewKey) _previewUploaded = mesh;
        if (key == PreviewMirrorKey) _previewMirrorUploaded = mesh;
        return gpu;
    }

    private static readonly Guid PreviewKey = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    private static readonly Guid PreviewMirrorKey = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeef");

    private unsafe void DrawCachedEdges(SceneObject obj, float[] viewProj, bool selected)
    {
        var gl = _gl!;
        if (!_gpu.TryGetValue(obj.Id, out var gpu))
        {
            gpu = new GpuMesh();
            _gpu[obj.Id] = gpu;
        }
        var color = selected ? new Vector3(1f, 0.72f, 0.25f) : new Vector3(0.55f, 0.68f, 0.82f);
        var colorKey = HashCode.Combine(color.X, color.Y, color.Z);
        if (gpu.EdgeVersion != obj.Mesh.Version || gpu.EdgeColorKey != colorKey || gpu.EdgeCount == 0)
        {
            if (obj.Mesh.Edges.Count == 0) obj.Mesh.RecalculateEdges();
            var world = Project == null ? Matrix4x4.Identity : SceneGraph.WorldMatrix(Project, obj);
            var verts = new float[obj.Mesh.Edges.Count * 12];
            var n = 0;
            foreach (var edge in obj.Mesh.Edges)
            {
                if ((uint)edge.A >= (uint)obj.Mesh.Vertices.Count || (uint)edge.B >= (uint)obj.Mesh.Vertices.Count) continue;
                var a = Vector3.Transform(obj.Mesh.Vertices[edge.A].Position, world);
                var b = Vector3.Transform(obj.Mesh.Vertices[edge.B].Position, world);
                verts[n++] = a.X; verts[n++] = a.Y; verts[n++] = a.Z;
                verts[n++] = color.X; verts[n++] = color.Y; verts[n++] = color.Z;
                verts[n++] = b.X; verts[n++] = b.Y; verts[n++] = b.Z;
                verts[n++] = color.X; verts[n++] = color.Y; verts[n++] = color.Z;
            }
            if (gpu.EdgeVao == 0)
            {
                gpu.EdgeVao = gl.GenVertexArray();
                gpu.EdgeVbo = gl.GenBuffer();
            }
            gl.BindVertexArray(gpu.EdgeVao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.EdgeVbo);
            fixed (float* p = verts)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(n * sizeof(float)), p, BufferUsageARB.StaticDraw);
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)(3 * sizeof(float)));
            gpu.EdgeVersion = obj.Mesh.Version;
            gpu.EdgeColorKey = colorKey;
            gpu.EdgeCount = n / 6;
        }
        if (gpu.EdgeCount == 0) return;
        gl.UseProgram(_lineProgram);
        SetMatrix(_lineProgram, "uViewProj", viewProj);
        gl.BindVertexArray(gpu.EdgeVao);
        gl.DrawArrays(PrimitiveType.Lines, 0, (uint)gpu.EdgeCount);
    }

    private unsafe uint EnsureAlbedo(SceneObject obj)
    {
        if (obj.AlbedoPng == null || obj.AlbedoPng.Length < 8)
            return WhiteTexture();
        if (_albedo.TryGetValue(obj.Id, out var existing)) return existing;
        try
        {
            using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(obj.AlbedoPng);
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
                _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba, (uint)image.Width, (uint)image.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            _albedo[obj.Id] = tex;
            return tex;
        }
        catch
        {
            return WhiteTexture();
        }
    }

    private unsafe uint WhiteTexture()
    {
        if (_whiteTex != 0) return _whiteTex;
        _whiteTex = _gl!.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _whiteTex);
        var px = new byte[] { 255, 255, 255, 255 };
        fixed (byte* p = px)
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba, 1, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        return _whiteTex;
    }

    private bool RaycastObject(SceneObject obj, Matrix4x4 world, Vector3 origin, Vector3 direction, out float t, out Vector3 normal)
    {
        t = 0;
        normal = Vector3.UnitZ;
        if (!_accel.TryGetValue(obj.Id, out var accel) || accel.Version != obj.Mesh.Version)
        {
            accel = MeshAccel.Build(obj.Mesh);
            _accel[obj.Id] = accel;
        }
        if (!Matrix4x4.Invert(world, out var inverse)) return false;
        var localOrigin = Vector3.Transform(origin, inverse);
        var localDir = Vector3.TransformNormal(direction, inverse);
        if (localDir.LengthSquared() < 1e-12f) return false;
        if (!accel.Raycast(localOrigin, localDir, out var localT, out var localN)) return false;
        var localHit = localOrigin + localDir * localT;
        var worldHit = Vector3.Transform(localHit, world);
        t = Vector3.Dot(worldHit - origin, direction) / MathF.Max(direction.LengthSquared(), 1e-8f);
        normal = Vector3.TransformNormal(localN, world);
        if (normal.LengthSquared() > 1e-10f) normal = Vector3.Normalize(normal);
        return t > 0f;
    }

    /// <summary>
    /// System.Numerics is row-major (v * M). GLSL is column-major (M * v) and
    /// UniformMatrix4(..., transpose: false) reads the uploaded floats as columns.
    /// Uploading each System.Numerics row as a GL column makes uModel * v match v * M,
    /// so fixture and preview translations land on the car instead of in empty space.
    /// </summary>
    private static float[] ToArray(Matrix4x4 m) =>
    [
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44
    ];
}
