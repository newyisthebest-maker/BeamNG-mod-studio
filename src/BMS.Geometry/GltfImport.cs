// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using SharpGLTF.Schema2;

namespace BMS.Geometry;

/// <summary>glTF and GLB importer. Node names and parent hierarchy are preserved.</summary>
public static class GltfImport
{
    public static ImportedModel Import(string path, ImportOptions options)
    {
        if (!File.Exists(path))
            throw new ImportException($"glTF file not found: {path}");

        ModelRoot model;
        try
        {
            model = ModelRoot.Load(path);
        }
        catch (Exception ex)
        {
            throw new ImportException($"Could not read {Path.GetFileName(path)}: {ex.Message}", ex);
        }

        var nodes = new List<Node>();
        void Walk(Node node)
        {
            nodes.Add(node);
            foreach (var child in node.VisualChildren)
                Walk(child);
        }

        if (model.DefaultScene != null)
        {
            foreach (var root in model.DefaultScene.VisualChildren)
                Walk(root);
        }
        else
        {
            foreach (var node in model.LogicalNodes.Where(n => n.VisualParent == null))
                Walk(node);
        }

        if (nodes.Count == 0)
            throw new ImportException("The glTF file contains no nodes.");

        var indexOf = new Dictionary<Node, int>();
        for (var i = 0; i < nodes.Count; i++)
            indexOf[nodes[i]] = i;

        var imported = new List<ImportedObject>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var parent = node.VisualParent != null && indexOf.TryGetValue(node.VisualParent, out var p) ? p : -1;
            var name = !string.IsNullOrWhiteSpace(node.Name)
                ? node.Name
                : node.Mesh?.Name ?? $"Node_{i + 1}";
            var mesh = node.Mesh == null ? new EditableMesh() : ReadMesh(node.Mesh, node.WorldMatrix);
            var importedObject = new ImportedObject
            {
                Name = name!,
                ParentIndex = parent,
                Mesh = mesh
            };
            ReadMaterial(node.Mesh, importedObject);
            imported.Add(importedObject);
        }

        if (imported.All(o => o.Mesh.Faces.Count == 0))
            throw new ImportException("The glTF file contains no triangle meshes.");

        var result = new ImportedModel { Objects = imported };
        if (!options.AlignToBeamNG)
        {
            result.Log = $"Imported {imported.Count} node(s) from {Path.GetFileName(path)} without alignment.";
            return result;
        }
        var align = ModelAligner.Align(imported.Select(o => o.Mesh).ToList(), options, sourceIsGltf: true);
        ModelAligner.ApplyPivotsAndHierarchy(result);
        result.Log = $"Imported {imported.Count} node(s) from {Path.GetFileName(path)}. {align}";
        return result;
    }

    private static EditableMesh ReadMesh(Mesh mesh, Matrix4x4 world)
    {
        var result = new EditableMesh();
        foreach (var prim in mesh.Primitives)
        {
            var posAcc = prim.GetVertexAccessor("POSITION");
            if (posAcc == null) continue;
            var positions = posAcc.AsVector3Array();
            var normals = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
            var uvs = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
            var colors = ReadColors(prim, positions.Count);
            var baseIndex = result.Vertices.Count;
            for (var i = 0; i < positions.Count; i++)
            {
                var p = Vector3.Transform(positions[i], world);
                var uv = uvs != null && i < uvs.Count ? uvs[i] : Vector2.Zero;
                var id = result.AddVertex(p, uv);
                if (normals != null && i < normals.Count)
                {
                    var n = Vector3.TransformNormal(normals[i], world);
                    result.Vertices[id].Normal = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
                }
                if (colors != null && i < colors.Length)
                {
                    result.Vertices[id].Color = colors[i];
                    result.Vertices[id].HasVertexColor = true;
                }
            }

            foreach (var tri in prim.GetTriangleIndices())
                result.AddFace(baseIndex + tri.Item1, baseIndex + tri.Item2, baseIndex + tri.Item3);
        }
        result.RecalculateAll();
        return result;
    }

    private static void ReadMaterial(Mesh? mesh, ImportedObject target)
    {
        if (mesh == null) return;
        foreach (var prim in mesh.Primitives)
        {
            var material = prim.Material;
            if (material == null) continue;
            target.Material = material.Name ?? "";
            try
            {
                var channel = material.FindChannel("BaseColor");
                var color = channel == null ? null : ReadChannelColor(channel.Value);
                if (color == null) continue;
                var paint = color.Value;
                target.BaseColor = "#"
                    + ((int)Math.Clamp(paint.X * 255f, 0, 255)).ToString("X2")
                    + ((int)Math.Clamp(paint.Y * 255f, 0, 255)).ToString("X2")
                    + ((int)Math.Clamp(paint.Z * 255f, 0, 255)).ToString("X2");
                target.Opacity = paint.W <= 0f ? 1f : paint.W;
                var metal = material.FindChannel("MetallicRoughness");
                if (metal != null)
                {
                    foreach (var parameter in metal.Value.Parameters)
                    {
                        if (parameter.Name.Contains("Metallic", StringComparison.OrdinalIgnoreCase) && parameter.Value is float metalValue)
                            target.Metallic = metalValue;
                        if (parameter.Name.Contains("Roughness", StringComparison.OrdinalIgnoreCase) && parameter.Value is float roughValue)
                            target.Roughness = roughValue;
                    }
                }
                if (material.Alpha == AlphaMode.OPAQUE)
                    target.Opacity = 1f;
            }
            catch
            {
                // Keep the node even when a material channel cannot be read.
            }
            return;
        }
    }

    private static Vector4? ReadChannelColor(MaterialChannel channel)
    {
        try { return channel.Color; }
        catch
        {
            foreach (var parameter in channel.Parameters)
            {
                if (parameter.Value is Vector4 packed) return packed;
                if (parameter.Value is Vector3 rgb) return new Vector4(rgb, 1f);
            }
        }
        return null;
    }

    private static Vector3[]? ReadColors(MeshPrimitive prim, int count)
    {
        var accessor = prim.GetVertexAccessor("COLOR_0") ?? prim.GetVertexAccessor("COLOR_1");
        if (accessor == null) return null;
        try
        {
            var colors4 = accessor.AsVector4Array();
            if (colors4 != null && colors4.Count > 0)
            {
                var colors = new Vector3[Math.Min(count, colors4.Count)];
                for (var i = 0; i < colors.Length; i++)
                    colors[i] = NormalizeColor(new Vector3(colors4[i].X, colors4[i].Y, colors4[i].Z));
                return colors;
            }
        }
        catch
        {
            // Some exporters store COLOR_0 as VEC3.
        }

        try
        {
            var colors3 = accessor.AsVector3Array();
            if (colors3 == null || colors3.Count == 0) return null;
            var colors = new Vector3[Math.Min(count, colors3.Count)];
            for (var i = 0; i < colors.Length; i++)
                colors[i] = NormalizeColor(colors3[i]);
            return colors;
        }
        catch
        {
            return null;
        }
    }

    private static Vector3 NormalizeColor(Vector3 color)
    {
        if (color.X > 1.01f || color.Y > 1.01f || color.Z > 1.01f)
            return color / 255f;
        return color;
    }
}

/// <summary>Dispatches .obj, .gltf, .glb, .dae, and .blend files to the matching importer.</summary>
public static class ModelLoader
{
    public static ImportedModel Load(string path, ImportOptions? options = null)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".zip")
        {
            var extracted = ExtractZipModel(path);
            var loaded = Load(extracted, options);
            loaded.Log = "Opened " + Path.GetFileName(path) + ". " + loaded.Log;
            return loaded;
        }
        if (ext == ".fbx")
        {
            var glb = BlendConverter.ConvertToGlb(path);
            try
            {
                options ??= ImportOptions.ForExtension(glb);
                if (options.UpAxis == UpAxisPreference.Auto)
                    options.UpAxis = UpAxisPreference.YUp;
                var converted = GltfImport.Import(glb, options);
                converted.Log = "Converted " + Path.GetFileName(path) + " with local Blender. " + converted.Log;
                return converted;
            }
            finally
            {
                try { File.Delete(glb); } catch { /* Temp cleanup is best-effort. */ }
            }
        }
        if (ext == ".blend")
        {
            var glb = BlendConverter.ConvertToGlb(path);
            try
            {
                options ??= ImportOptions.ForExtension(glb);
                if (options.UpAxis == UpAxisPreference.Auto)
                    options.UpAxis = UpAxisPreference.YUp;
                var converted = GltfImport.Import(glb, options);
                converted.Log = "Converted " + Path.GetFileName(path) + " with local Blender. " + converted.Log;
                return converted;
            }
            finally
            {
                try { File.Delete(glb); } catch { /* Temp cleanup is best-effort. */ }
            }
        }

        options ??= ImportOptions.ForExtension(path);
        return ext switch
        {
            ".obj" => ObjIO.Import(path, options),
            ".gltf" or ".glb" => GltfImport.Import(path, options),
            ".dae" => DaeImport.Import(path, options),
            _ => throw new ImportException("Import supports .obj, .gltf, .glb, .fbx, .dae, .blend, and .zip files.")
        };
    }

    private static string ExtractZipModel(string zipPath)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bms-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, dir);
        var hit = Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories)
            .FirstOrDefault(p =>
            {
                var ext = Path.GetExtension(p).ToLowerInvariant();
                return ext is ".glb" or ".gltf" or ".fbx" or ".obj" or ".blend" or ".dae";
            });
        return hit ?? throw new ImportException("The zip does not contain a .glb, .gltf, .fbx, .obj, .blend, or .dae car.");
    }

    public static Aabb MeasureBounds(ImportedModel model)
    {
        var box = Aabb.Empty;
        foreach (var obj in model.Objects)
        {
            obj.Mesh.RecalculateBounds();
            box = Aabb.Union(box, obj.Mesh.Bounds);
        }
        return box;
    }
}
