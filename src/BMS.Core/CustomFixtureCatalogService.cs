// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using System.Text;
using System.Text.Json;
using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>One custom fixture generated from a blueprint and saved for reuse.</summary>
public sealed class CustomFixtureRecord
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string CategoryTab { get; set; } = "CUSTOM / BLUEPRINT";
    public string Category { get; set; } = "Unclassified";
    public bool Paired { get; set; }
    public float OutwardY { get; set; } = -1f;
    public string Surface { get; set; } = "Trim";
    public string BaseColor { get; set; } = "#C5CDD6";
    public string MeshFile { get; set; } = "mesh.obj";
    public string ThumbFile { get; set; } = "thumb.png";
}

/// <summary>
/// Persistent catalog of blueprint-generated small fixtures.
/// Lives under LocalAppData/BeamNGModStudio/custom_fixtures.
/// </summary>
public static class CustomFixtureCatalogService
{
    public const string TabName = "CUSTOM / BLUEPRINT";

    public static string Root
    {
        get
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeamNGModStudio", "custom_fixtures");
            Directory.CreateDirectory(root);
            return root;
        }
    }

    public static IReadOnlyList<FixtureDef> List()
    {
        var list = new List<FixtureDef>();
        if (!Directory.Exists(Root)) return list;
        foreach (var dir in Directory.GetDirectories(Root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var rec = ReadRecord(dir);
            if (rec == null) continue;
            list.Add(ToDef(rec, dir));
        }
        return list;
    }

    public static FixtureDef? Find(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        foreach (var def in List())
        {
            if (def.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || def.File.Equals(id, StringComparison.OrdinalIgnoreCase))
                return def;
        }
        return null;
    }

    public static bool IsCustomFile(string file) =>
        !string.IsNullOrWhiteSpace(file) && (file.EndsWith(".obj", StringComparison.OrdinalIgnoreCase) || file.Contains("custom_fixtures", StringComparison.OrdinalIgnoreCase) || file.StartsWith("custom_", StringComparison.OrdinalIgnoreCase));

    public static List<AssetPart> Load(string idOrFile)
    {
        var def = Find(idOrFile) ?? Find(Path.GetFileNameWithoutExtension(idOrFile));
        var path = def?.File ?? idOrFile;
        if (!File.Exists(path))
        {
            var guess = Path.Combine(Root, Path.GetFileNameWithoutExtension(idOrFile), "mesh.obj");
            if (File.Exists(guess)) path = guess;
        }
        if (!File.Exists(path)) return [];
        var mesh = ReadObj(path);
        var rec = def == null ? null : ReadRecord(Path.GetDirectoryName(path)!);
        return
        [
            new AssetPart
            {
                Name = rec?.Label ?? Path.GetFileNameWithoutExtension(path),
                Surface = rec?.Surface ?? "Trim",
                Mesh = mesh,
                BaseColor = ParseHex(rec?.BaseColor ?? "#C5CDD6"),
                Metallic = rec?.Surface == "Chrome" ? 0.92f : 0.08f,
                Roughness = rec?.Surface == "Chrome" ? 0.16f : 0.45f,
                Clearcoat = rec?.Surface == "Paint" ? 1f : 0.1f
            }
        ];
    }

    public static void Capture(BmsProject project, Blueprint.BlueprintDetail detail)
    {
        var groups = project.Objects
            .Where(o => o.FixtureId.StartsWith("custom_", StringComparison.OrdinalIgnoreCase))
            .GroupBy(o => o.FixtureId, StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var first = group.First();
            var mesh = Combine(group.Select(o => o.Mesh));
            Center(mesh);
            var id = group.Key;
            var dir = Path.Combine(Root, Sanitize(id));
            Directory.CreateDirectory(dir);
            var rec = new CustomFixtureRecord
            {
                Id = id,
                Label = string.IsNullOrWhiteSpace(first.ClassificationReason) ? first.Name : first.ClassificationReason!,
                CategoryTab = TabFor(first),
                Category = first.Category.ToString(),
                Paired = first.Name.Contains(" L", StringComparison.Ordinal) || first.Name.Contains("Left", StringComparison.OrdinalIgnoreCase) || id.EndsWith("_l", StringComparison.OrdinalIgnoreCase),
                OutwardY = first.Category == ComponentCategory.Taillight ? 1f : -1f,
                Surface = string.IsNullOrWhiteSpace(first.Surface) ? "Trim" : first.Surface,
                BaseColor = string.IsNullOrWhiteSpace(first.BaseColor) ? "#C5CDD6" : first.BaseColor
            };
            File.WriteAllText(Path.Combine(dir, "meta.json"), JsonSerializer.Serialize(rec, new JsonSerializerOptions { WriteIndented = true }));
            WriteObj(Path.Combine(dir, "mesh.obj"), rec.Label, mesh);
        }
        _ = detail;
    }

    public static string ThumbPath(FixtureDef def)
    {
        var dir = Path.GetDirectoryName(def.File);
        return string.IsNullOrWhiteSpace(dir) ? "" : Path.Combine(dir, "thumb.png");
    }

    private static FixtureDef ToDef(CustomFixtureRecord rec, string dir)
    {
        Enum.TryParse<ComponentCategory>(rec.Category, out var category);
        return new FixtureDef
        {
            Id = rec.Id,
            File = Path.Combine(dir, rec.MeshFile),
            Label = rec.Label,
            CategoryTab = TabName,
            Category = category,
            Paired = rec.Paired,
            OutwardY = rec.OutwardY
        };
    }

    private static CustomFixtureRecord? ReadRecord(string dir)
    {
        var meta = Path.Combine(dir, "meta.json");
        if (!File.Exists(meta) || !File.Exists(Path.Combine(dir, "mesh.obj"))) return null;
        try
        {
            return JsonSerializer.Deserialize<CustomFixtureRecord>(File.ReadAllText(meta));
        }
        catch
        {
            return null;
        }
    }

    private static string TabFor(SceneObject obj)
    {
        _ = obj;
        return TabName;
    }

    private static EditableMesh Combine(IEnumerable<EditableMesh> meshes)
    {
        var mesh = new EditableMesh();
        foreach (var src in meshes)
        {
            var start = mesh.Vertices.Count;
            foreach (var v in src.Vertices)
                mesh.AddVertex(v.Position, v.Uv);
            foreach (var face in src.Faces)
                mesh.AddFace(face.Indices.Select(i => i + start));
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static void Center(EditableMesh mesh)
    {
        if (mesh.Vertices.Count == 0) return;
        mesh.RecalculateBounds();
        var c = mesh.Bounds.Center;
        foreach (var v in mesh.Vertices)
            v.Position -= c;
        mesh.RecalculateAll();
    }

    private static void WriteObj(string path, string name, EditableMesh mesh)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# BeamNG Mod Studio custom fixture");
        sb.Append("o ").AppendLine(Sanitize(name));
        foreach (var v in mesh.Vertices)
            sb.Append("v ").Append(F(v.Position.X)).Append(' ').Append(F(v.Position.Y)).Append(' ').Append(F(v.Position.Z)).AppendLine();
        foreach (var face in mesh.Faces)
        {
            sb.Append('f');
            foreach (var i in face.Indices)
                sb.Append(' ').Append(i + 1);
            sb.AppendLine();
        }
        File.WriteAllText(path, sb.ToString());
    }

    private static EditableMesh ReadObj(string path)
    {
        var mesh = new EditableMesh();
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("v ", StringComparison.Ordinal))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 4)
                    mesh.AddVertex(new Vector3(Parse(p[1]), Parse(p[2]), Parse(p[3])));
            }
            else if (line.StartsWith("f ", StringComparison.Ordinal))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var ids = new List<int>();
                for (var i = 1; i < p.Length; i++)
                {
                    var token = p[i].Split('/')[0];
                    if (int.TryParse(token, out var id)) ids.Add(id - 1);
                }
                if (ids.Count >= 3) mesh.AddFace(ids);
            }
        }
        mesh.RecalculateAll();
        return mesh;
    }

    private static Vector4 ParseHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex[0] != '#' || hex.Length < 7) return Vector4.One;
        var r = Convert.ToInt32(hex.Substring(1, 2), 16) / 255f;
        var g = Convert.ToInt32(hex.Substring(3, 2), 16) / 255f;
        var b = Convert.ToInt32(hex.Substring(5, 2), 16) / 255f;
        return new Vector4(r, g, b, 1f);
    }

    private static string Sanitize(string value)
    {
        var chars = value.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray();
        return new string(chars);
    }

    private static string F(float v) => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
    private static float Parse(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
}
