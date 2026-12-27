// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Numerics;
using System.Xml;

namespace BMS.Geometry;

/// <summary>Collada .dae importer. Streams XML with XmlReader so large BeamNG meshes never load as a DOM.</summary>
public static class DaeImport
{
    public static ImportedModel Import(string path, ImportOptions options)
    {
        if (!File.Exists(path))
            throw new ImportException($"Collada file not found: {path}");
        using var stream = File.OpenRead(path);
        return ImportStream(stream, Path.GetFileName(path), options);
    }

    public static ImportedModel ImportXml(string xml, string name, ImportOptions options)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        return ImportStream(stream, name, options);
    }

    public static ImportedModel ImportStream(Stream stream, string name, ImportOptions options, Func<string, bool>? keepNode = null)
    {
        try
        {
            var parsed = ReadCollada(stream, keepNode);
            return Finish(parsed, name, options);
        }
        catch (ImportException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ImportException($"Could not read {name}: {ex.Message}", ex);
        }
    }

    private static ImportedModel Finish(ParsedCollada parsed, string fileName, ImportOptions options)
    {
        var objects = parsed.Objects;
        if (objects.Count == 0)
        {
            foreach (var pair in parsed.Geometries)
                objects.Add(new ImportedObject { Name = pair.Key, Mesh = pair.Value.Mesh, Material = pair.Value.Material });
        }

        objects.RemoveAll(o => o.Mesh.Faces.Count == 0);
        foreach (var obj in objects)
            obj.ParentIndex = -1;
        if (objects.Count == 0)
            throw new ImportException("The Collada file contains no triangle meshes.");

        var up = parsed.UpAxis;
        if (up.StartsWith("Z", StringComparison.Ordinal) && options.UpAxis == UpAxisPreference.Auto)
            options.UpAxis = UpAxisPreference.ZUp;
        else if (up.StartsWith("Y", StringComparison.Ordinal) && options.UpAxis == UpAxisPreference.Auto)
            options.UpAxis = UpAxisPreference.YUp;

        var result = new ImportedModel { Objects = objects };
        if (!options.AlignToBeamNG)
        {
            if (up.StartsWith("Y", StringComparison.Ordinal))
            {
                foreach (var obj in objects)
                {
                    foreach (var v in obj.Mesh.Vertices)
                        v.Position = new Vector3(v.Position.X, -v.Position.Z, v.Position.Y);
                    obj.Mesh.RecalculateAll();
                }
            }
            result.Log = $"Imported {objects.Count} Collada node(s) from {fileName} without alignment.";
            return result;
        }

        var align = ModelAligner.Align(objects.Select(o => o.Mesh).ToList(), options, sourceIsGltf: false);
        ModelAligner.ApplyPivotsAndHierarchy(result);
        result.Log = $"Imported {objects.Count} Collada node(s) from {fileName}. {align}";
        return result;
    }

    private static ParsedCollada ReadCollada(Stream stream, Func<string, bool>? keepNode)
    {
        var settings = new XmlReaderSettings
        {
            IgnoreComments = true,
            IgnoreWhitespace = true,
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            CloseInput = false
        };
        using var reader = XmlReader.Create(stream, settings);
        var parsed = new ParsedCollada();
        if (reader.Read())
        {
            while (!reader.EOF)
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    if (!reader.Read()) break;
                    continue;
                }
                switch (reader.LocalName)
                {
                    case "up_axis":
                        parsed.UpAxis = reader.ReadElementContentAsString().Trim().ToUpperInvariant();
                        continue;
                    case "geometry":
                        ReadGeometry(reader, parsed);
                        break;
                    case "visual_scene":
                        ReadVisualScene(reader, parsed, keepNode);
                        break;
                }
                if (!reader.Read()) break;
            }
        }
        if (string.IsNullOrWhiteSpace(parsed.UpAxis))
            parsed.UpAxis = "Y_UP";
        return parsed;
    }

    private static void ReadGeometry(XmlReader reader, ParsedCollada parsed)
    {
        var id = reader.GetAttribute("id") ?? "";
        var name = reader.GetAttribute("name") ?? id;
        if (reader.IsEmptyElement) return;
        var depth = reader.Depth;
        var mesh = new EditableMesh();
        var material = "";
        var faceMaterials = new List<string>();
        var sources = new Dictionary<string, float[]>(StringComparer.Ordinal);
        string? verticesId = null;
        string? positionSource = null;

        if (!reader.Read()) return;
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == "geometry")
                break;
            if (reader.NodeType != XmlNodeType.Element)
            {
                if (!reader.Read()) break;
                continue;
            }
            switch (reader.LocalName)
            {
                case "source":
                    ReadSource(reader, sources);
                    break;
                case "vertices":
                    verticesId = reader.GetAttribute("id");
                    positionSource = ReadVerticesPosition(reader, verticesId);
                    break;
                case "triangles":
                case "polylist":
                case "polygons":
                    material = ReadPrimitive(reader, mesh, sources, verticesId, positionSource, material, faceMaterials);
                    break;
            }
            if (!reader.Read()) break;
        }

        if (mesh.Faces.Count == 0 || string.IsNullOrWhiteSpace(id)) return;
        mesh.RecalculateAll();
        parsed.Geometries[id] = new GeometryRecord { Mesh = mesh, Material = material, Name = name, FaceMaterials = faceMaterials };
        if (!string.IsNullOrWhiteSpace(name) && !parsed.Geometries.ContainsKey(name))
            parsed.Geometries[name] = parsed.Geometries[id];
    }

    private static void ReadSource(XmlReader reader, Dictionary<string, float[]> sources)
    {
        var id = reader.GetAttribute("id");
        if (reader.IsEmptyElement || id == null) return;
        var depth = reader.Depth;
        if (!reader.Read()) return;
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == "source")
                break;
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "float_array")
            {
                sources[id] = ParseFloats(reader.ReadElementContentAsString());
                continue;
            }
            if (!reader.Read()) break;
        }
    }

    private static string? ReadVerticesPosition(XmlReader reader, string? verticesId)
    {
        if (reader.IsEmptyElement) return verticesId;
        var depth = reader.Depth;
        string? position = null;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == "vertices")
                break;
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "input"
                && reader.GetAttribute("semantic") == "POSITION")
                position = (reader.GetAttribute("source") ?? "").TrimStart('#');
        }
        return position ?? verticesId;
    }

    private static string ReadPrimitive(XmlReader reader, EditableMesh mesh, Dictionary<string, float[]> sources, string? verticesId, string? positionSource, string currentMaterial, List<string> faceMaterials)
    {
        var material = reader.GetAttribute("material") ?? currentMaterial;
        if (reader.IsEmptyElement) return material;
        var depth = reader.Depth;
        var local = reader.LocalName;
        var inputs = new List<(string Semantic, int Offset)>();
        string? p = null;
        string? vcount = null;
        if (!reader.Read()) return material;
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == local)
                break;
            if (reader.NodeType != XmlNodeType.Element)
            {
                if (!reader.Read()) break;
                continue;
            }
            if (reader.LocalName == "input")
            {
                var semantic = reader.GetAttribute("semantic") ?? "";
                int.TryParse(reader.GetAttribute("offset"), out var offset);
                inputs.Add((semantic, offset));
            }
            else if (reader.LocalName == "p")
            {
                p = reader.ReadElementContentAsString();
                continue;
            }
            else if (reader.LocalName == "vcount")
            {
                vcount = reader.ReadElementContentAsString();
                continue;
            }
            if (!reader.Read()) break;
        }

        if (p == null || inputs.Count == 0) return material;
        // BeamNG glass_invisible is a collision/shadow proxy, not a visible window.
        if (material.Contains("glass_invisible", StringComparison.OrdinalIgnoreCase))
            return material;
        var stride = 1;
        var vertexOffset = 0;
        foreach (var input in inputs)
        {
            stride = Math.Max(stride, input.Offset + 1);
            if (input.Semantic is "VERTEX" or "POSITION")
                vertexOffset = input.Offset;
        }

        float[]? positions = null;
        if (positionSource != null && sources.TryGetValue(positionSource, out var pos))
            positions = pos;
        else if (verticesId != null && sources.TryGetValue(verticesId, out var direct))
            positions = direct;
        if (positions == null || positions.Length < 3) return material;

        var indices = ParseInts(p);
        if (local == "triangles" || vcount == null)
        {
            for (var i = 0; i + stride * 3 - 1 < indices.Length; i += stride * 3)
            {
                var a = AddPosition(mesh, positions, indices[i + vertexOffset]);
                var b = AddPosition(mesh, positions, indices[i + stride + vertexOffset]);
                var c = AddPosition(mesh, positions, indices[i + stride * 2 + vertexOffset]);
                mesh.AddFace(a, b, c);
                faceMaterials.Add(material);
            }
        }
        else
        {
            var counts = ParseInts(vcount);
            var cursor = 0;
            foreach (var count in counts)
            {
                if (count < 3) { cursor += count * stride; continue; }
                var face = new int[count];
                for (var i = 0; i < count; i++)
                {
                    var at = cursor + i * stride + vertexOffset;
                    face[i] = at < indices.Length ? AddPosition(mesh, positions, indices[at]) : 0;
                }
                mesh.AddFace(face);
                faceMaterials.Add(material);
                cursor += count * stride;
            }
        }
        return material;
    }

    private static void ReadVisualScene(XmlReader reader, ParsedCollada parsed, Func<string, bool>? keepNode)
    {
        if (reader.IsEmptyElement) return;
        var depth = reader.Depth;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == "visual_scene")
                break;
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "node" && reader.Depth == depth + 1)
                ReadNode(reader, parsed, keepNode, Matrix4x4.Identity, -1);
        }
    }

    private static void ReadNode(XmlReader reader, ParsedCollada parsed, Func<string, bool>? keepNode, Matrix4x4 parent, int parentIndex)
    {
        var name = reader.GetAttribute("name") ?? reader.GetAttribute("id") ?? "Node";
        var empty = reader.IsEmptyElement;
        var local = Matrix4x4.Identity;
        var mesh = new EditableMesh();
        var material = "";
        var faceMaterials = new List<string>();
        var bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var children = new List<int>();
        var index = parsed.Objects.Count;
        parsed.Objects.Add(new ImportedObject { Name = name, ParentIndex = parentIndex, Mesh = mesh });

        if (!empty)
        {
            var depth = reader.Depth;
            if (!reader.Read()) return;
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == "node")
                    break;
                if (reader.NodeType != XmlNodeType.Element)
                {
                    if (!reader.Read()) break;
                    continue;
                }
                if (reader.LocalName == "matrix")
                {
                    var v = ParseFloats(reader.ReadElementContentAsString());
                    if (v.Length >= 16)
                    {
                        local = new Matrix4x4(
                            v[0], v[4], v[8], v[12],
                            v[1], v[5], v[9], v[13],
                            v[2], v[6], v[10], v[14],
                            v[3], v[7], v[11], v[15]);
                    }
                    continue;
                }
                if (reader.LocalName == "translate")
                {
                    var v = ParseFloats(reader.ReadElementContentAsString());
                    if (v.Length >= 3)
                        local *= Matrix4x4.CreateTranslation(v[0], v[1], v[2]);
                    continue;
                }
                if (reader.LocalName == "instance_geometry")
                {
                    var url = (reader.GetAttribute("url") ?? "").TrimStart('#');
                    bindings = ReadInstanceMaterials(reader);
                    if (parsed.Geometries.TryGetValue(url, out var source))
                    {
                        mesh = Transformed(source.Mesh, local * parent);
                        faceMaterials = new List<string>(source.FaceMaterials);
                        material = source.Material;
                    }
                }
                else if (reader.LocalName == "node" && reader.Depth == depth + 1)
                {
                    children.Add(parsed.Objects.Count);
                    ReadNode(reader, parsed, keepNode, local * parent, index);
                }
                if (!reader.Read()) break;
            }
        }

        var keep = keepNode == null || keepNode(name);
        var obj = parsed.Objects[index];
        if (!keep || mesh.Faces.Count == 0)
        {
            obj.Mesh = new EditableMesh();
            obj.Material = material;
            _ = children;
            return;
        }

        var groups = SplitByMaterial(mesh, faceMaterials, bindings, material);
        if (groups.Count == 0)
        {
            obj.Mesh = new EditableMesh();
            obj.Material = material;
            _ = children;
            return;
        }
        obj.Mesh = groups[0].Mesh;
        obj.Material = groups[0].Material;
        for (var i = 1; i < groups.Count; i++)
        {
            parsed.Objects.Add(new ImportedObject
            {
                Name = name,
                Material = groups[i].Material,
                Mesh = groups[i].Mesh,
                ParentIndex = parentIndex
            });
        }
        _ = children;
    }

    private static Dictionary<string, string> ReadInstanceMaterials(XmlReader reader)
    {
        var bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (reader.IsEmptyElement) return bindings;
        var depth = reader.Depth;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == "instance_geometry")
                break;
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "instance_material")
            {
                var symbol = (reader.GetAttribute("symbol") ?? "").Trim();
                var target = (reader.GetAttribute("target") ?? symbol).Trim().TrimStart('#');
                if (symbol.Length == 0) symbol = target;
                if (target.Length > 0)
                    bindings[symbol] = target;
            }
        }
        return bindings;
    }

    private static string ResolveBoundMaterial(string symbol, Dictionary<string, string> bindings, string fallback)
    {
        if (bindings.TryGetValue(symbol, out var bound) && !string.IsNullOrWhiteSpace(bound))
            return bound;
        foreach (var pair in bindings)
        {
            if (pair.Key.Equals(symbol, StringComparison.OrdinalIgnoreCase)
                || pair.Value.Equals(symbol, StringComparison.OrdinalIgnoreCase)
                || pair.Key.StartsWith(symbol, StringComparison.OrdinalIgnoreCase)
                || symbol.StartsWith(pair.Key, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        }
        if (!string.IsNullOrWhiteSpace(symbol)) return symbol;
        return fallback;
    }

    private static List<(string Material, EditableMesh Mesh)> SplitByMaterial(
        EditableMesh mesh, List<string> faceMaterials, Dictionary<string, string> bindings, string fallback)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, EditableMesh>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < mesh.Faces.Count; i++)
        {
            var symbol = i < faceMaterials.Count && !string.IsNullOrWhiteSpace(faceMaterials[i]) ? faceMaterials[i] : fallback;
            if (symbol.Contains("glass_invisible", StringComparison.OrdinalIgnoreCase))
                continue;
            var material = ResolveBoundMaterial(symbol, bindings, fallback);
            if (material.Contains("glass_invisible", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!groups.TryGetValue(material, out var part))
            {
                part = new EditableMesh();
                groups[material] = part;
                order.Add(material);
            }
            var face = mesh.Faces[i];
            var mapped = new int[face.Indices.Count];
            for (var k = 0; k < face.Indices.Count; k++)
            {
                var src = mesh.Vertices[face.Indices[k]];
                mapped[k] = part.AddVertex(src.Position);
                var dst = part.Vertices[mapped[k]];
                dst.Normal = src.Normal;
                dst.Uv = src.Uv;
            }
            part.AddFace(mapped);
        }
        if (order.Count == 0)
            return [];
        var result = new List<(string Material, EditableMesh Mesh)>();
        foreach (var key in order)
        {
            groups[key].RecalculateAll();
            result.Add((key, groups[key]));
        }
        return result;
    }

    private static int AddPosition(EditableMesh mesh, float[] positions, int index)
    {
        var i = index * 3;
        if (i < 0 || i + 2 >= positions.Length)
            return mesh.AddVertex(Vector3.Zero);
        return mesh.AddVertex(new Vector3(positions[i], positions[i + 1], positions[i + 2]));
    }

    private static EditableMesh Transformed(EditableMesh source, Matrix4x4 world)
    {
        var copy = source.Clone();
        copy.TransformPositions(world);
        // BeamNG mirrors left/right panels with a negative-scale node matrix, which flips winding.
        if (world.GetDeterminant() < 0f)
        {
            foreach (var face in copy.Faces)
                face.Indices.Reverse();
            copy.RecalculateNormals();
        }
        return copy;
    }

    private static float[] ParseFloats(string text)
    {
        var list = new List<float>(Math.Max(16, text.Length / 8));
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) break;
            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            if (float.TryParse(text.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                list.Add(v);
            else
                list.Add(0f);
        }
        return list.ToArray();
    }

    private static int[] ParseInts(string text)
    {
        var list = new List<int>(Math.Max(16, text.Length / 3));
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) break;
            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            if (int.TryParse(text.AsSpan(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                list.Add(v);
            else
                list.Add(0);
        }
        return list.ToArray();
    }

    private sealed class ParsedCollada
    {
        public string UpAxis { get; set; } = "Y_UP";
        public Dictionary<string, GeometryRecord> Geometries { get; } = new(StringComparer.Ordinal);
        public List<ImportedObject> Objects { get; } = new();
    }

    private sealed class GeometryRecord
    {
        public EditableMesh Mesh { get; set; } = new();
        public string Material { get; set; } = "";
        public string Name { get; set; } = "";
        public List<string> FaceMaterials { get; set; } = new();
    }
}
