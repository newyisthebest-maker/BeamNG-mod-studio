// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using System.Numerics;
using System.Text;

namespace BMS.Geometry;

public sealed class DaeExportMesh
{
    public string Name { get; set; } = "mesh";
    public string Material { get; set; } = "body";
    public List<Vector3> Positions { get; set; } = new();
    public List<Vector3> Normals { get; set; } = new();
    public List<Vector2> Uvs { get; set; } = new();
    public List<(int A, int B, int C)> Triangles { get; set; } = new();
}

/// <summary>Writes a Collada 1.4.1 document with Z-up BeamNG coordinates.</summary>
public static class DaeExporter
{
    public static string Export(IReadOnlyList<DaeExportMesh> meshes, string documentName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<COLLADA xmlns=\"http://www.collada.org/2005/11/COLLADASchema\" version=\"1.4.1\">");
        sb.AppendLine("  <asset>");
        sb.AppendLine("    <contributor><authoring_tool>BeamNG Mod Studio</authoring_tool></contributor>");
        sb.AppendLine("    <created>" + DateTime.UtcNow.ToString("o") + "</created>");
        sb.AppendLine("    <modified>" + DateTime.UtcNow.ToString("o") + "</modified>");
        sb.AppendLine("    <unit name=\"meter\" meter=\"1\"/>");
        sb.AppendLine("    <up_axis>Z_UP</up_axis>");
        sb.AppendLine("  </asset>");

        var materials = meshes.Select(m => Safe(m.Material)).Distinct(StringComparer.Ordinal).ToList();
        sb.AppendLine("  <library_effects>");
        foreach (var material in materials)
        {
            sb.AppendLine("    <effect id=\"" + material + "-effect\">");
            sb.AppendLine("      <profile_COMMON><technique sid=\"common\"><phong>");
            sb.AppendLine("        <diffuse><color>0.75 0.78 0.82 1</color></diffuse>");
            sb.AppendLine("      </phong></technique></profile_COMMON>");
            sb.AppendLine("    </effect>");
        }
        sb.AppendLine("  </library_effects>");
        sb.AppendLine("  <library_materials>");
        foreach (var material in materials)
            sb.AppendLine("    <material id=\"" + material + "-material\" name=\"" + material + "\"><instance_effect url=\"#" + material + "-effect\"/></material>");
        sb.AppendLine("  </library_materials>");

        sb.AppendLine("  <library_geometries>");
        foreach (var mesh in meshes)
            WriteGeometry(sb, mesh);
        sb.AppendLine("  </library_geometries>");

        sb.AppendLine("  <library_visual_scenes>");
        sb.AppendLine("    <visual_scene id=\"Scene\" name=\"" + Xml(documentName) + "\">");
        foreach (var mesh in meshes)
        {
            var id = Safe(mesh.Name);
            var material = Safe(mesh.Material);
            sb.AppendLine("      <node id=\"" + id + "-node\" name=\"" + id + "\">");
            sb.AppendLine("        <instance_geometry url=\"#" + id + "-mesh\">");
            sb.AppendLine("          <bind_material><technique_common>");
            sb.AppendLine("            <instance_material symbol=\"" + material + "\" target=\"#" + material + "-material\"/>");
            sb.AppendLine("          </technique_common></bind_material>");
            sb.AppendLine("        </instance_geometry>");
            sb.AppendLine("      </node>");
        }
        sb.AppendLine("    </visual_scene>");
        sb.AppendLine("  </library_visual_scenes>");
        sb.AppendLine("  <scene><instance_visual_scene url=\"#Scene\"/></scene>");
        sb.AppendLine("</COLLADA>");
        return sb.ToString();
    }

    public static void WriteFile(string path, IReadOnlyList<DaeExportMesh> meshes, string documentName)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, Export(meshes, documentName));
    }

    private static void WriteGeometry(StringBuilder sb, DaeExportMesh mesh)
    {
        var id = Safe(mesh.Name);
        var material = Safe(mesh.Material);
        var count = mesh.Positions.Count;
        sb.AppendLine("    <geometry id=\"" + id + "-mesh\" name=\"" + id + "\">");
        sb.AppendLine("      <mesh>");
        WriteSource(sb, id + "-positions", "XYZ", mesh.Positions.SelectMany(p => new[] { p.X, p.Y, p.Z }));
        var normals = mesh.Normals.Count == count ? mesh.Normals : Enumerable.Repeat(Vector3.UnitZ, count).ToList();
        WriteSource(sb, id + "-normals", "XYZ", normals.SelectMany(p => new[] { p.X, p.Y, p.Z }));
        var uvs = mesh.Uvs.Count == count ? mesh.Uvs : Enumerable.Repeat(Vector2.Zero, count).ToList();
        WriteSource(sb, id + "-uvs", "ST", uvs.SelectMany(p => new[] { p.X, p.Y }));
        sb.AppendLine("        <vertices id=\"" + id + "-vertices\"><input semantic=\"POSITION\" source=\"#" + id + "-positions\"/></vertices>");
        sb.AppendLine("        <triangles material=\"" + material + "\" count=\"" + mesh.Triangles.Count + "\">");
        sb.AppendLine("          <input semantic=\"VERTEX\" source=\"#" + id + "-vertices\" offset=\"0\"/>");
        sb.AppendLine("          <input semantic=\"NORMAL\" source=\"#" + id + "-normals\" offset=\"1\"/>");
        sb.AppendLine("          <input semantic=\"TEXCOORD\" source=\"#" + id + "-uvs\" offset=\"2\" set=\"0\"/>");
        sb.Append("          <p>");
        foreach (var tri in mesh.Triangles)
        {
            AppendIndex(sb, tri.A);
            AppendIndex(sb, tri.B);
            AppendIndex(sb, tri.C);
        }
        sb.AppendLine("</p>");
        sb.AppendLine("        </triangles>");
        sb.AppendLine("      </mesh>");
        sb.AppendLine("    </geometry>");
    }

    private static void WriteSource(StringBuilder sb, string id, string axes, IEnumerable<float> values)
    {
        var list = values.ToList();
        var stride = axes.Length;
        sb.AppendLine("        <source id=\"" + id + "\">");
        sb.Append("          <float_array id=\"" + id + "-array\" count=\"" + list.Count + "\">");
        sb.Append(string.Join(" ", list.Select(v => v.ToString("0.######", CultureInfo.InvariantCulture))));
        sb.AppendLine("</float_array>");
        sb.AppendLine("          <technique_common><accessor source=\"#" + id + "-array\" count=\"" + (list.Count / stride) + "\" stride=\"" + stride + "\">");
        foreach (var axis in axes)
            sb.AppendLine("            <param name=\"" + axis + "\" type=\"float\"/>");
        sb.AppendLine("          </accessor></technique_common>");
        sb.AppendLine("        </source>");
    }

    private static void AppendIndex(StringBuilder sb, int index)
    {
        sb.Append(index); sb.Append(' ');
        sb.Append(index); sb.Append(' ');
        sb.Append(index); sb.Append(' ');
    }

    public static string Safe(string name)
    {
        var cleaned = new string((name ?? "mesh").Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
        if (cleaned.Length == 0 || char.IsDigit(cleaned[0])) cleaned = "m_" + cleaned;
        return cleaned;
    }

    private static string Xml(string value) =>
        (value ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
