// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using SharpGLTF.Schema2;

namespace BMS.Geometry;

public sealed class AssetPart
{
    public string Name { get; set; } = "";
    public string Material { get; set; } = "";
    public string Surface { get; set; } = "Paint";
    public EditableMesh Mesh { get; set; } = new();
    public Vector4 BaseColor { get; set; } = Vector4.One;
    public float Metallic { get; set; } = 0.05f;
    public float Roughness { get; set; } = 0.45f;
    public float Clearcoat { get; set; }
    public float ClearcoatRoughness { get; set; } = 0.08f;
    public float Ior { get; set; } = 1.5f;
    public float Opacity { get; set; } = 1f;
    public byte[]? AlbedoPng { get; set; }
}

/// <summary>Loads embedded starter bodies, library cars, and fixtures.</summary>
public static class StudioAssets
{
    public static Func<string, byte[]?>? Read { get; set; }

    public static bool Available(string fileName) => Read?.Invoke(fileName) is { Length: > 0 };

    public static List<AssetPart> Load(string fileName)
    {
        var bytes = Read?.Invoke(fileName) ?? throw new InvalidOperationException("Missing studio asset " + fileName);
        return LoadBytes(bytes, fileName);
    }

    public static List<AssetPart> LoadBytes(byte[] bytes, string fileName)
    {
        using var stream = new MemoryStream(bytes);
        var model = ModelRoot.ReadGLB(stream);
        var parts = new List<AssetPart>();
        var nodes = model.LogicalNodes.Where(n => n.Mesh != null).ToList();
        if (nodes.Count == 0)
            throw new InvalidOperationException(fileName + " contains no meshes.");

        foreach (var node in nodes)
        {
            foreach (var prim in node.Mesh.Primitives)
            {
                var mesh = ReadPrimitive(prim, node.WorldMatrix);
                if (mesh.Faces.Count == 0) continue;
                var material = prim.Material;
                var materialName = material?.Name ?? "BodyPaint";
                var surface = SurfaceFor(materialName + " " + (node.Name ?? ""));
                var part = new AssetPart
                {
                    Name = string.IsNullOrWhiteSpace(node.Name) ? Path.GetFileNameWithoutExtension(fileName) : node.Name!,
                    Material = materialName,
                    Surface = surface,
                    Mesh = mesh
                };
                ReadMaterial(material, part);
                parts.Add(part);
            }
        }

        if (parts.Count == 0)
            throw new InvalidOperationException(fileName + " contains no triangles.");
        return parts;
    }

    public static bool IsCompleteVehicle(IReadOnlyList<AssetPart> parts) =>
        parts.Any(p => IsWheelPart(p.Name, p.Material, p.Surface));

    public static bool IsWheelPart(string name, string material, string surface)
    {
        var text = name + " " + material;
        if (text.Contains("steer", StringComparison.OrdinalIgnoreCase)) return false;
        return text.Contains("wheel", StringComparison.OrdinalIgnoreCase)
            || text.Contains("tire", StringComparison.OrdinalIgnoreCase)
            || text.Contains("tyre", StringComparison.OrdinalIgnoreCase)
            || (surface == "Rubber" && text.Contains("rim", StringComparison.OrdinalIgnoreCase));
    }

    public static EditableMesh Combined(string fileName)
    {
        var parts = Load(fileName);
        var mesh = new EditableMesh();
        foreach (var part in parts)
        {
            var start = mesh.Vertices.Count;
            foreach (var v in part.Mesh.Vertices)
                mesh.AddVertex(v.Position, v.Uv);
            for (var i = start; i < mesh.Vertices.Count; i++)
                mesh.Vertices[i].Normal = part.Mesh.Vertices[i - start].Normal;
            foreach (var face in part.Mesh.Faces)
                mesh.AddFace(face.Indices.Select(i => i + start));
        }
        mesh.RecalculateEdges();
        mesh.RecalculateBounds();
        return mesh;
    }

    public static string SurfaceFor(string material)
    {
        if (Contains(material, "glass") || Contains(material, "lens") || Contains(material, "windshield") || Contains(material, "windscreen") || Contains(material, "window"))
            return "Glass";
        if (Contains(material, "lamp") || Contains(material, "led") || Contains(material, "emissive") || Contains(material, "light_front") || Contains(material, "light_rear") || Contains(material, "drl"))
            return "Emissive";
        if (Contains(material, "chrome") || Contains(material, "alloy") || Contains(material, "disc") || Contains(material, "exhaust") || Contains(material, "reflector") || Contains(material, "machined"))
            return "Chrome";
        if (Contains(material, "rubber") || Contains(material, "tire") || Contains(material, "tyre") || Contains(material, "well"))
            return "Rubber";
        if (Contains(material, "trim") || Contains(material, "carbon") || Contains(material, "leather") || Contains(material, "interior") || Contains(material, "plastic") || Contains(material, "panel_gap") || Contains(material, "caliper"))
            return "Trim";
        if (Contains(material, "paint") || Contains(material, "body"))
            return "Paint";
        return "Paint";
    }

    public static string Hex(Vector4 color)
    {
        static int C(float v) => Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        return $"#{C(color.X):X2}{C(color.Y):X2}{C(color.Z):X2}";
    }

    private static void ReadMaterial(Material? material, AssetPart part)
    {
        part.Metallic = part.Surface == "Chrome" ? 0.96f : part.Surface == "Paint" ? 0.62f : 0.04f;
        part.Roughness = part.Surface switch
        {
            "Glass" => 0.04f,
            "Chrome" => 0.10f,
            "Rubber" => 0.84f,
            "Trim" => 0.55f,
            "Emissive" => 0.18f,
            _ => 0.28f
        };
        part.Clearcoat = part.Surface == "Paint" ? 1f : part.Surface == "Glass" ? 0.35f : 0f;
        part.ClearcoatRoughness = part.Surface == "Paint" ? 0.06f : 0.12f;
        part.Ior = part.Surface == "Glass" ? 1.52f : 1.5f;
        part.Opacity = part.Surface == "Glass" ? 0.40f : 1f;
        part.BaseColor = part.Surface switch
        {
            "Glass" => new Vector4(0.08f, 0.10f, 0.12f, 0.40f),
            "Chrome" => new Vector4(0.82f, 0.84f, 0.86f, 1f),
            "Rubber" => new Vector4(0.06f, 0.06f, 0.065f, 1f),
            "Trim" => new Vector4(0.08f, 0.085f, 0.09f, 1f),
            "Emissive" => new Vector4(0.95f, 0.92f, 0.82f, 1f),
            _ => new Vector4(0.55f, 0.08f, 0.08f, 1f)
        };

        if (material == null) return;
        try
        {
            var baseColor = material.FindChannel("BaseColor");
            if (baseColor != null)
            {
                var color = ReadColor(baseColor.Value);
                if (color.HasValue)
                {
                    var c = color.Value;
                    if (part.Surface == "Glass")
                        part.BaseColor = new Vector4(MathF.Min(c.X, 0.18f), MathF.Min(c.Y, 0.20f), MathF.Min(c.Z, 0.22f), 0.40f);
                    else
                        part.BaseColor = new Vector4(c.X, c.Y, c.Z, 1f);
                }
                part.AlbedoPng = ReadImage(baseColor.Value);
            }
        }
        catch
        {
            // Keep the surface preset when a material channel cannot be read.
        }

        try
        {
            var mr = material.FindChannel("MetallicRoughness");
            if (mr != null)
            {
                foreach (var parameter in mr.Value.Parameters)
                {
                    if (parameter.Name.Contains("Metallic", StringComparison.OrdinalIgnoreCase) && parameter.Value is float metal)
                        part.Metallic = metal;
                    if (parameter.Name.Contains("Roughness", StringComparison.OrdinalIgnoreCase) && parameter.Value is float rough)
                        part.Roughness = rough;
                }
            }
        }
        catch
        {
        }

        if (part.Surface == "Paint")
        {
            part.Clearcoat = 1f;
            part.Metallic = Math.Clamp(MathF.Max(part.Metallic, 0.45f), 0f, 1f);
            part.Roughness = Math.Clamp(part.Roughness, 0.12f, 0.38f);
        }
        if (part.Surface == "Glass")
        {
            part.Opacity = 0.40f;
            part.Roughness = Math.Clamp(part.Roughness, 0.02f, 0.12f);
            part.Metallic = 0f;
        }
        if (part.Surface == "Chrome")
        {
            part.Metallic = MathF.Max(part.Metallic, 0.95f);
            part.Roughness = Math.Clamp(part.Roughness, 0.06f, 0.16f);
        }
        if (part.Surface == "Rubber")
        {
            part.Metallic = 0f;
            part.Roughness = Math.Clamp(MathF.Max(part.Roughness, 0.78f), 0.78f, 0.90f);
        }
    }

    private static Vector4? ReadColor(MaterialChannel channel)
    {
        try { return channel.Color; }
        catch
        {
            foreach (var parameter in channel.Parameters)
            {
                if (parameter.Value is Vector4 v) return v;
                if (parameter.Value is Vector3 v3) return new Vector4(v3, 1f);
            }
        }
        return null;
    }

    private static byte[]? ReadImage(MaterialChannel channel)
    {
        try
        {
            var image = channel.Texture?.PrimaryImage;
            if (image == null) return null;
            var content = image.Content;
            var bytes = content.Content.ToArray();
            if (bytes.Length < 8) return null;
            var mime = content.MimeType ?? "";
            if (mime.Contains("png", StringComparison.OrdinalIgnoreCase) || mime.Contains("jpeg", StringComparison.OrdinalIgnoreCase) || mime.Contains("jpg", StringComparison.OrdinalIgnoreCase))
                return bytes;
            if (bytes[0] == 0x89 && bytes[1] == 0x50) return bytes;
            if (bytes[0] == 0xFF && bytes[1] == 0xD8) return bytes;
        }
        catch
        {
        }
        return null;
    }

    private static bool Contains(string text, string token) =>
        text.Contains(token, StringComparison.OrdinalIgnoreCase);

    private static EditableMesh ReadPrimitive(MeshPrimitive prim, Matrix4x4 world)
    {
        var result = new EditableMesh();
        var posAcc = prim.GetVertexAccessor("POSITION");
        if (posAcc == null) return result;
        var positions = posAcc.AsVector3Array();
        var normals = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
        var uvs = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
        for (var i = 0; i < positions.Count; i++)
        {
            var p = Vector3.Transform(positions[i], world);
            var id = result.AddVertex(GltfToBeamNg(p), uvs != null && i < uvs.Count ? uvs[i] : Vector2.Zero);
            if (normals != null && i < normals.Count)
            {
                var n = Vector3.TransformNormal(normals[i], world);
                n = GltfToBeamNg(n);
                result.Vertices[id].Normal = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
            }
        }
        foreach (var tri in prim.GetTriangleIndices())
            result.AddFace(tri.Item1, tri.Item2, tri.Item3);
        result.RecalculateEdges();
        result.RecalculateBounds();
        if (normals == null)
            result.RecalculateNormals();
        return result;
    }

    /// <summary>Blender exports Z-up scenes as glTF Y-up. Convert back to BeamNG Z-up.</summary>
    public static Vector3 GltfToBeamNg(Vector3 p) => new(p.X, -p.Z, p.Y);
}
