// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

/// <summary>
/// Object-level transform. Scale is applied first, then Euler rotation in X, Y, Z order, then translation.
/// Angles are degrees. BeamNG world space is +X left, -Y forward, +Z up.
/// </summary>
public sealed class ObjectTransform
{
    public Vector3 Translation { get; set; }
    public Vector3 RotationDegrees { get; set; }
    public Vector3 Scale { get; set; } = Vector3.One;

    public Matrix4x4 ToMatrix()
    {
        var sx = Scale.X == 0f ? 1e-6f : Scale.X;
        var sy = Scale.Y == 0f ? 1e-6f : Scale.Y;
        var sz = Scale.Z == 0f ? 1e-6f : Scale.Z;
        var rx = RotationDegrees.X * MathF.PI / 180f;
        var ry = RotationDegrees.Y * MathF.PI / 180f;
        var rz = RotationDegrees.Z * MathF.PI / 180f;
        return Matrix4x4.CreateScale(sx, sy, sz)
            * Matrix4x4.CreateRotationX(rx)
            * Matrix4x4.CreateRotationY(ry)
            * Matrix4x4.CreateRotationZ(rz)
            * Matrix4x4.CreateTranslation(Translation);
    }

    public ObjectTransform Clone() => new()
    {
        Translation = Translation,
        RotationDegrees = RotationDegrees,
        Scale = Scale
    };

    public static bool TryInvert(Matrix4x4 matrix, out Matrix4x4 inverse) => Matrix4x4.Invert(matrix, out inverse);
}
