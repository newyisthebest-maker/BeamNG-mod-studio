// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using System.Text;

namespace BMS.Geometry;

/// <summary>
/// Aligns an imported model to BeamNG coordinates: -Y forward, +Z up, bottom on Z = 0.
/// The same rigid transform is applied to every mesh so parts keep their relative placement.
/// </summary>
public static class ModelAligner
{
    public static string Align(IReadOnlyList<EditableMesh> meshes, ImportOptions options, bool sourceIsGltf)
    {
        var log = new StringBuilder();
        var points = meshes.SelectMany(m => m.Vertices.Select(v => v.Position)).ToList();
        if (points.Count == 0)
        {
            log.Append("No vertices to align.");
            return log.ToString();
        }

        var bounds = Aabb.FromPoints(points);
        var maxDim = MathF.Max(bounds.Size.X, MathF.Max(bounds.Size.Y, bounds.Size.Z));
        var scale = DetectScale(maxDim, options.Scale, sourceIsGltf);
        log.Append($"Scale {scale:0.######} (source max extent {maxDim:0.###}). ");

        var up = ResolveUp(bounds, options.UpAxis);
        log.Append($"Up axis {up}. ");

        foreach (var mesh in meshes)
        {
            foreach (var v in mesh.Vertices)
            {
                var p = v.Position * scale;
                p = ToZUp(p, up);
                if (options.FlipX) p.X = -p.X;
                v.Position = p;
            }
            // A negative-determinant axis map or FlipX reverses triangle winding.
            // Restore outward CCW order so back-face culling keeps the outer panels.
            if (AxisMapDeterminant(up) * (options.FlipX ? -1f : 1f) < 0f)
            {
                foreach (var face in mesh.Faces)
                    face.Indices.Reverse();
            }
        }

        bounds = CombinedBounds(meshes);
        if (options.GroundOnZ0 && !bounds.IsEmpty)
        {
            var dz = bounds.Min.Z;
            TranslateAll(meshes, new Vector3(0, 0, -dz));
            log.Append("Grounded on Z = 0. ");
        }

        bounds = CombinedBounds(meshes);
        if (options.AlignLengthToY && !bounds.IsEmpty && bounds.Size.X > bounds.Size.Y * 1.12f)
        {
            // +90 degrees around Z: (x, y) -> (-y, x). Length that was along X becomes length along Y.
            foreach (var mesh in meshes)
            {
                foreach (var v in mesh.Vertices)
                    v.Position = new Vector3(-v.Position.Y, v.Position.X, v.Position.Z);
            }
            log.Append("Rotated so the longest horizontal axis lies on Y. ");
        }

        if (options.AimNarrowEndToNegativeY)
        {
            bounds = CombinedBounds(meshes);
            if (!bounds.IsEmpty && TryNoseIsPositiveY(meshes, bounds, out var nosePositive) && nosePositive)
            {
                foreach (var mesh in meshes)
                {
                    foreach (var v in mesh.Vertices)
                        v.Position = new Vector3(-v.Position.X, -v.Position.Y, v.Position.Z);
                }
                log.Append("Rotated 180 degrees so the narrower end faces -Y. ");
            }
            else
            {
                log.Append("Forward direction kept on -Y. ");
            }
        }

        if (options.GroundOnZ0)
        {
            bounds = CombinedBounds(meshes);
            if (!bounds.IsEmpty && MathF.Abs(bounds.Min.Z) > 1e-5f)
                TranslateAll(meshes, new Vector3(0, 0, -bounds.Min.Z));
        }

        foreach (var mesh in meshes)
            mesh.RecalculateAll();

        log.Append("BeamNG axes: +X left, -Y forward, +Z up.");
        return log.ToString();
    }

    /// <summary>
    /// Picks a uniform scale that lands the model's longest side in a plausible meter range.
    /// glTF files whose extent is already plausible stay in meters, as the specification requires.
    /// </summary>
    public static float DetectScale(float maxDim, ScalePreference preference, bool sourceIsGltf)
    {
        switch (preference)
        {
            case ScalePreference.Meters: return 1f;
            case ScalePreference.Centimeters: return 0.01f;
            case ScalePreference.Millimeters: return 0.001f;
            case ScalePreference.Inches: return 0.0254f;
            case ScalePreference.Feet: return 0.3048f;
        }

        if (maxDim <= 1e-8f) return 1f;
        if (sourceIsGltf && maxDim >= 0.05f && maxDim <= 40f)
            return 1f;

        float[] candidates = { 1f, 0.01f, 0.001f, 0.0254f, 0.3048f };
        var best = 1f;
        var bestScore = float.MaxValue;
        foreach (var scale in candidates)
        {
            var d = maxDim * scale;
            float score;
            if (d >= 1.2f && d <= 7.5f)
                score = MathF.Abs(d - 4.5f);
            else if (d >= 0.12f && d <= 14f)
                score = 10f + MathF.Abs(d - 4.5f);
            else
                score = 1000f + MathF.Abs(MathF.Log(MathF.Max(d, 1e-6f) / 4.5f));
            if (score < bestScore)
            {
                bestScore = score;
                best = scale;
            }
        }
        return best;
    }

    public static UpAxisPreference ResolveUp(Aabb bounds, UpAxisPreference preference)
    {
        if (preference != UpAxisPreference.Auto) return preference;
        var sx = bounds.Size.X;
        var sy = bounds.Size.Y;
        var sz = bounds.Size.Z;
        if (ClearlySmaller(sy, sx, sz)) return UpAxisPreference.YUp;
        if (ClearlySmaller(sz, sx, sy)) return UpAxisPreference.ZUp;
        // A wheel is thin on X while Y and Z are both diameters. Do not treat that thin axis as up.
        if (ClearlySmaller(sx, sy, sz) && MathF.Abs(sy - sz) > 0.2f * MathF.Max(sy, sz))
            return UpAxisPreference.XUp;
        return UpAxisPreference.ZUp;
    }

    private static bool ClearlySmaller(float a, float b, float c) => a < b * 0.85f && a < c * 0.85f;

    /// <summary>Right-handed glTF Y-up to BeamNG Z-up. Determinant is +1, so winding stays outward.</summary>
    public static Vector3 YUpToZUp(Vector3 p) => new(p.X, -p.Z, p.Y);

    public static float AxisMapDeterminant(UpAxisPreference up) => up switch
    {
        // (x, -z, y) and (y, z, x) are rotations. The old (x, z, y) swap was a reflection.
        UpAxisPreference.YUp => 1f,
        UpAxisPreference.XUp => 1f,
        _ => 1f
    };

    private static Vector3 ToZUp(Vector3 p, UpAxisPreference up) => up switch
    {
        // glTF/Blender export: +X right, +Y up, -Z forward. Inverse is (x, -z, y).
        UpAxisPreference.YUp => YUpToZUp(p),
        UpAxisPreference.XUp => new Vector3(p.Y, p.Z, p.X),
        _ => p
    };

    private static void TranslateAll(IReadOnlyList<EditableMesh> meshes, Vector3 delta)
    {
        foreach (var mesh in meshes)
        foreach (var v in mesh.Vertices)
            v.Position += delta;
    }

    private static Aabb CombinedBounds(IReadOnlyList<EditableMesh> meshes)
    {
        var box = Aabb.Empty;
        foreach (var mesh in meshes)
        {
            mesh.RecalculateBounds();
            box = Aabb.Union(box, mesh.Bounds);
        }
        return box;
    }

    /// <summary>The narrower end of the long axis is treated as the nose.</summary>
    private static bool TryNoseIsPositiveY(IReadOnlyList<EditableMesh> meshes, Aabb bounds, out bool nosePositive)
    {
        nosePositive = false;
        var span = bounds.Size.Y;
        if (span < 1e-4f) return false;
        var frontCut = bounds.Min.Y + span * 0.15f;
        var rearCut = bounds.Max.Y - span * 0.15f;
        double front = 0, rear = 0;
        var frontN = 0;
        var rearN = 0;
        foreach (var mesh in meshes)
        foreach (var v in mesh.Vertices)
        {
            var ax = MathF.Abs(v.Position.X);
            if (v.Position.Y <= frontCut) { front += ax; frontN++; }
            if (v.Position.Y >= rearCut) { rear += ax; rearN++; }
        }
        if (frontN < 3 || rearN < 3) return false;
        var frontAvg = front / frontN;
        var rearAvg = rear / rearN;
        if (Math.Abs(frontAvg - rearAvg) < 0.08 * Math.Max(frontAvg, rearAvg))
            return false;
        // Front of the mesh is currently Min.Y (-Y). If that end is wider, the nose is at +Y.
        nosePositive = frontAvg > rearAvg;
        return true;
    }

    /// <summary>
    /// Moves each mesh so its pivot is the bottom-center of its bounds, then converts child translations
    /// into parent space. Imported vertices arrive in world space with identity rotations.
    /// </summary>
    public static void ApplyPivotsAndHierarchy(ImportedModel model)
    {
        var worldPivots = new Vector3[model.Objects.Count];
        for (var i = 0; i < model.Objects.Count; i++)
        {
            var mesh = model.Objects[i].Mesh;
            mesh.RecalculateBounds();
            Vector3 pivot;
            if (mesh.Bounds.IsEmpty || mesh.Vertices.Count == 0)
                pivot = Vector3.Zero;
            else
                pivot = new Vector3(mesh.Bounds.Center.X, mesh.Bounds.Center.Y, mesh.Bounds.Min.Z);

            foreach (var v in mesh.Vertices)
                v.Position -= pivot;
            mesh.RecalculateAll();
            worldPivots[i] = pivot;
        }

        for (var i = 0; i < model.Objects.Count; i++)
        {
            var parent = model.Objects[i].ParentIndex;
            var local = parent >= 0 && parent < worldPivots.Length
                ? worldPivots[i] - worldPivots[parent]
                : worldPivots[i];
            model.Objects[i].Transform = new ObjectTransform { Translation = local };
        }
    }
}
