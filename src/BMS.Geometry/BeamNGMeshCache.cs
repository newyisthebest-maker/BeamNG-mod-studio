// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using System.Text;

namespace BMS.Geometry;

public sealed class CachedBeamNGPart
{
    public string Name { get; set; } = "";
    public string Material { get; set; } = "";
    public string Surface { get; set; } = "";
    public EditableMesh Mesh { get; set; } = new();
}

/// <summary>Local binary cache of parsed BeamNG meshes. Lives under LocalAppData, never inside the game folder.</summary>
public static class BeamNGMeshCache
{
    private const int Magic = 0x314D5342; // BMS1
    private const int Version = 17;

    public static string CacheRoot
    {
        get
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeamNGModStudio", "beamng_cache");
            Directory.CreateDirectory(root);
            return root;
        }
    }

    public static string FixtureRoot
    {
        get
        {
            var root = Path.Combine(CacheRoot, "fixtures");
            Directory.CreateDirectory(root);
            return root;
        }
    }

    public static string KeyFor(string path, string extra = "")
    {
        var info = new FileInfo(path);
        var stamp = info.Exists ? info.LastWriteTimeUtc.Ticks.ToString("x") + "_" + info.Length.ToString("x") : "0";
        var name = Path.GetFileNameWithoutExtension(path);
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name + "_" + stamp + (string.IsNullOrWhiteSpace(extra) ? "" : "_" + extra);
    }

    public static bool TryLoad(string key, out List<CachedBeamNGPart> parts)
    {
        parts = new List<CachedBeamNGPart>();
        var path = Path.Combine(CacheRoot, key + ".bmsc");
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version) return false;
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
                parts.Add(ReadPart(reader));
            return parts.Count > 0;
        }
        catch
        {
            parts = new List<CachedBeamNGPart>();
            return false;
        }
    }

    public static void Save(string key, IReadOnlyList<CachedBeamNGPart> parts)
    {
        var path = Path.Combine(CacheRoot, key + ".bmsc");
        var temp = path + ".tmp";
        try
        {
            using (var stream = File.Create(temp))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(Version);
                writer.Write(parts.Count);
                foreach (var part in parts)
                    WritePart(writer, part);
            }
            File.Copy(temp, path, true);
            File.Delete(temp);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* cache is optional */ }
        }
    }

    public static bool TryLoadFixture(string id, out List<CachedBeamNGPart> parts)
    {
        parts = new List<CachedBeamNGPart>();
        var path = Path.Combine(FixtureRoot, Safe(id) + ".bmsc");
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version) return false;
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
                parts.Add(ReadPart(reader));
            return parts.Count > 0;
        }
        catch
        {
            parts = new List<CachedBeamNGPart>();
            return false;
        }
    }

    public static void SaveFixture(string id, IReadOnlyList<CachedBeamNGPart> parts)
    {
        var path = Path.Combine(FixtureRoot, Safe(id) + ".bmsc");
        try
        {
            using var stream = File.Create(path);
            using var writer = new BinaryWriter(stream, Encoding.UTF8);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(parts.Count);
            foreach (var part in parts)
                WritePart(writer, part);
        }
        catch
        {
            // Cache is optional.
        }
    }

    public static void NormalizeFixture(EditableMesh mesh, float outwardY, bool wheel)
    {
        mesh.RecalculateBounds();
        if (mesh.Bounds.IsEmpty) return;
        var center = mesh.Bounds.Center;
        foreach (var v in mesh.Vertices)
            v.Position -= center;
        mesh.RecalculateBounds();
        if (wheel) return;

        var shift = Vector3.Zero;
        if (outwardY < 0f)
            shift.Y = -mesh.Bounds.Max.Y;
        else if (outwardY > 0f)
            shift.Y = -mesh.Bounds.Min.Y;
        else
        {
            // Side fixtures mount on the inner face toward the car centerline.
            shift.X = mesh.Bounds.Center.X >= 0f ? -mesh.Bounds.Min.X : -mesh.Bounds.Max.X;
        }
        if (shift.LengthSquared() < 1e-12f) return;
        foreach (var v in mesh.Vertices)
            v.Position += shift;
        mesh.RecalculateAll();
    }

    private static void WritePart(BinaryWriter writer, CachedBeamNGPart part)
    {
        writer.Write(part.Name ?? "");
        writer.Write(part.Material ?? "");
        writer.Write(part.Surface ?? "");
        writer.Write(part.Mesh.Vertices.Count);
        foreach (var v in part.Mesh.Vertices)
        {
            writer.Write(v.Position.X); writer.Write(v.Position.Y); writer.Write(v.Position.Z);
            writer.Write(v.Normal.X); writer.Write(v.Normal.Y); writer.Write(v.Normal.Z);
            writer.Write(v.Uv.X); writer.Write(v.Uv.Y);
        }
        writer.Write(part.Mesh.Faces.Count);
        foreach (var face in part.Mesh.Faces)
        {
            writer.Write(face.Indices.Count);
            foreach (var i in face.Indices)
                writer.Write(i);
        }
    }

    private static CachedBeamNGPart ReadPart(BinaryReader reader)
    {
        var part = new CachedBeamNGPart
        {
            Name = reader.ReadString(),
            Material = reader.ReadString(),
            Surface = reader.ReadString()
        };
        var verts = reader.ReadInt32();
        for (var i = 0; i < verts; i++)
        {
            var p = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var n = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var uv = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            var index = part.Mesh.AddVertex(p, uv);
            part.Mesh.Vertices[index].Normal = n;
        }
        var faces = reader.ReadInt32();
        for (var i = 0; i < faces; i++)
        {
            var n = reader.ReadInt32();
            var idx = new int[n];
            for (var k = 0; k < n; k++)
                idx[k] = reader.ReadInt32();
            part.Mesh.AddFace(idx);
        }
        part.Mesh.RecalculateEdges();
        part.Mesh.RecalculateBounds();
        return part;
    }

    private static string Safe(string id)
    {
        var name = id;
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Replace(':', '_').Replace('/', '_').Replace('\\', '_');
    }
}
