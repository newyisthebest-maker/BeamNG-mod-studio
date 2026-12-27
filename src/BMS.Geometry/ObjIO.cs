// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Numerics;
using System.Text;

namespace BMS.Geometry;

/// <summary>Wavefront OBJ reader and writer. Object and group names are preserved.</summary>
public static class ObjIO
{
    public static ImportedModel Import(string path, ImportOptions options)
    {
        if (!File.Exists(path))
            throw new ImportException($"OBJ file not found: {path}");

        var positions = new List<Vector3>();
        var colors = new List<Vector3?>();
        var uvs = new List<Vector2>();
        var objects = new List<ImportedObject>();
        var current = NewObject(Path.GetFileNameWithoutExtension(path));
        var map = new Dictionary<(int V, int Vt), int>();

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = Split(line);
            if (parts.Length == 0) continue;
            switch (parts[0])
            {
                case "v" when parts.Length >= 4:
                    positions.Add(new Vector3(Parse(parts[1]), Parse(parts[2]), Parse(parts[3])));
                    if (parts.Length >= 7)
                    {
                        var color = new Vector3(Parse(parts[4]), Parse(parts[5]), Parse(parts[6]));
                        if (color.X > 1.01f || color.Y > 1.01f || color.Z > 1.01f) color /= 255f;
                        colors.Add(color);
                    }
                    else colors.Add(null);
                    break;
                case "vt" when parts.Length >= 3:
                    uvs.Add(new Vector2(Parse(parts[1]), Parse(parts[2])));
                    break;
                case "o":
                case "g":
                    var name = parts.Length > 1 ? string.Join(" ", parts.Skip(1)) : "Object";
                    if (current.Mesh.Faces.Count > 0)
                    {
                        objects.Add(current);
                        current = NewObject(name);
                        map.Clear();
                    }
                    else
                    {
                        current.Name = name;
                    }
                    break;
                case "f" when parts.Length >= 4:
                    AddFace(current.Mesh, parts, positions, colors, uvs, map);
                    break;
            }
        }

        if (current.Mesh.Faces.Count > 0 || objects.Count == 0)
            objects.Add(current);

        objects.RemoveAll(o => o.Mesh.Faces.Count == 0);
        if (objects.Count == 0)
            throw new ImportException("The OBJ file contains no faces.");

        foreach (var obj in objects)
            obj.Mesh.RecalculateNormals();

        var model = new ImportedModel { Objects = objects };
        if (!options.AlignToBeamNG)
        {
            model.Log = $"Imported {objects.Count} object(s) from {Path.GetFileName(path)} without alignment.";
            return model;
        }
        var align = ModelAligner.Align(objects.Select(o => o.Mesh).ToList(), options, sourceIsGltf: false);
        ModelAligner.ApplyPivotsAndHierarchy(model);
        model.Log = $"Imported {objects.Count} object(s) from {Path.GetFileName(path)}. {align}";
        return model;
    }

    public static void Export(string path, IEnumerable<(string Name, EditableMesh Mesh, Matrix4x4 World)> objects)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# BeamNG Mod Studio OBJ export");
        sb.AppendLine("# Coordinates: meters, +X left, -Y forward, +Z up");
        var vertexBase = 1;
        foreach (var (name, mesh, world) in objects)
        {
            sb.Append("o ").AppendLine(Sanitize(name));
            Matrix4x4.Invert(world, out var inv);
            var normalMatrix = Matrix4x4.Transpose(inv);
            mesh.RecalculateNormals();
            foreach (var v in mesh.Vertices)
            {
                var p = Vector3.Transform(v.Position, world);
                sb.Append("v ").Append(F(p.X)).Append(' ').Append(F(p.Y)).Append(' ').Append(F(p.Z)).AppendLine();
            }
            foreach (var v in mesh.Vertices)
            {
                var n = Vector3.TransformNormal(v.Normal, normalMatrix);
                if (n.LengthSquared() > 1e-12f) n = Vector3.Normalize(n);
                sb.Append("vn ").Append(F(n.X)).Append(' ').Append(F(n.Y)).Append(' ').Append(F(n.Z)).AppendLine();
            }
            foreach (var v in mesh.Vertices)
                sb.Append("vt ").Append(F(v.Uv.X)).Append(' ').Append(F(v.Uv.Y)).AppendLine();

            foreach (var face in mesh.Faces)
            {
                sb.Append('f');
                foreach (var i in face.Indices)
                {
                    var id = vertexBase + i;
                    sb.Append(' ').Append(id).Append('/').Append(id).Append('/').Append(id);
                }
                sb.AppendLine();
            }
            vertexBase += mesh.Vertices.Count;
        }
        File.WriteAllText(path, sb.ToString());
    }

    private static void AddFace(
        EditableMesh mesh,
        string[] parts,
        List<Vector3> positions,
        List<Vector3?> colors,
        List<Vector2> uvs,
        Dictionary<(int V, int Vt), int> map)
    {
        var corners = new List<int>();
        for (var i = 1; i < parts.Length; i++)
        {
            if (!TryParseCorner(parts[i], positions.Count, uvs.Count, out var vi, out var ti))
                continue;
            var key = (vi, ti);
            if (!map.TryGetValue(key, out var local))
            {
                var uv = ti >= 0 && ti < uvs.Count ? uvs[ti] : Vector2.Zero;
                local = mesh.AddVertex(positions[vi], uv);
                if (vi < colors.Count && colors[vi] is Vector3 painted)
                {
                    mesh.Vertices[local].Color = painted;
                    mesh.Vertices[local].HasVertexColor = true;
                }
                map[key] = local;
            }
            corners.Add(local);
        }

        if (corners.Count < 3) return;
        if (corners.Count <= 4)
        {
            mesh.AddFace(corners);
            return;
        }

        for (var i = 1; i < corners.Count - 1; i++)
            mesh.AddFace(corners[0], corners[i], corners[i + 1]);
    }

    private static bool TryParseCorner(string token, int vCount, int vtCount, out int v, out int vt)
    {
        v = -1;
        vt = -1;
        var bits = token.Split('/');
        if (bits.Length == 0 || !int.TryParse(bits[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawV))
            return false;
        v = rawV < 0 ? vCount + rawV : rawV - 1;
        if (v < 0 || v >= vCount) return false;
        if (bits.Length > 1 && bits[1].Length > 0 && int.TryParse(bits[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawT))
        {
            vt = rawT < 0 ? vtCount + rawT : rawT - 1;
        }
        return true;
    }

    private static ImportedObject NewObject(string name) => new() { Name = string.IsNullOrWhiteSpace(name) ? "Object" : name };

    private static string[] Split(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static float Parse(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string F(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Sanitize(string name)
    {
        var cleaned = name.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return cleaned.Length == 0 ? "Object" : cleaned;
    }
}
