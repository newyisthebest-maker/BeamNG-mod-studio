// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Viewport;

public enum CameraView
{
    Perspective,
    Front,
    Rear,
    Side,
    Top
}

public enum ShadingMode
{
    Solid,
    Wireframe,
    XRay
}

/// <summary>Orbit camera with perspective and the four orthographic BeamNG views.</summary>
public sealed class CameraRig
{
    public CameraView View { get; set; } = CameraView.Perspective;
    public Vector3 Target { get; set; } = new(0f, 0f, 0.6f);
    public float Yaw { get; set; } = 2.45f;
    public float Pitch { get; set; } = 0.42f;
    public float Distance { get; set; } = 8f;
    public float FovDegrees { get; set; } = 40f;
    public float OrthoHeight { get; set; } = 6f;

    public bool IsOrthographic => View != CameraView.Perspective;

    public void Frame(Vector3 center, float radius)
    {
        Target = center;
        radius = MathF.Max(radius, 0.4f);
        var fov = FovDegrees * MathF.PI / 180f;
        Distance = Math.Clamp(radius / MathF.Sin(fov * 0.5f) * 1.15f, 1.2f, 200f);
        OrthoHeight = Math.Clamp(radius * 2.4f, 1f, 200f);
    }

    public void Orbit(float dx, float dy)
    {
        if (IsOrthographic) return;
        Yaw -= dx * 0.01f;
        Pitch = Math.Clamp(Pitch + dy * 0.01f, -1.35f, 1.35f);
    }

    public void Pan(float dx, float dy, float viewportHeight)
    {
        var frame = GetFrame();
        var scale = IsOrthographic
            ? OrthoHeight / MathF.Max(viewportHeight, 1f)
            : Distance * 0.0018f;
        Target += (-frame.Right * dx + frame.Up * dy) * scale;
    }

    public void Zoom(float wheelDelta)
    {
        var factor = wheelDelta > 0 ? 0.9f : 1.1f;
        if (IsOrthographic)
            OrthoHeight = Math.Clamp(OrthoHeight * factor, 0.2f, 250f);
        else
            Distance = Math.Clamp(Distance * factor, 0.3f, 250f);
    }

    public CameraFrame GetFrame()
    {
        Vector3 forward;
        Vector3 up;
        Vector3 eye;
        switch (View)
        {
            case CameraView.Front:
                forward = Vector3.UnitY;
                up = Vector3.UnitZ;
                eye = Target - forward * Distance;
                break;
            case CameraView.Rear:
                forward = -Vector3.UnitY;
                up = Vector3.UnitZ;
                eye = Target - forward * Distance;
                break;
            case CameraView.Side:
                // Look from +X (BeamNG left) toward the origin.
                forward = -Vector3.UnitX;
                up = Vector3.UnitZ;
                eye = Target - forward * Distance;
                break;
            case CameraView.Top:
                forward = -Vector3.UnitZ;
                up = -Vector3.UnitY; // front (-Y) points up the screen
                eye = Target - forward * Distance;
                break;
            default:
                var cp = MathF.Cos(Pitch);
                var offset = new Vector3(
                    Distance * cp * MathF.Sin(Yaw),
                    Distance * cp * MathF.Cos(Yaw),
                    Distance * MathF.Sin(Pitch));
                eye = Target + offset;
                forward = Vector3.Normalize(Target - eye);
                up = Vector3.UnitZ;
                break;
        }

        var right = Vector3.Cross(forward, up);
        if (right.LengthSquared() < 1e-8f)
            right = Vector3.UnitX;
        else
            right = Vector3.Normalize(right);
        up = Vector3.Normalize(Vector3.Cross(right, forward));
        return new CameraFrame(eye, forward, right, up);
    }

    /// <summary>nx and ny are in -1..1 with +Y up.</summary>
    public Ray PointerRay(float nx, float ny, float aspect)
    {
        var frame = GetFrame();
        if (IsOrthographic)
        {
            var halfH = OrthoHeight * 0.5f;
            var halfW = halfH * aspect;
            var origin = frame.Eye + frame.Right * (nx * halfW) + frame.Up * (ny * halfH);
            return new Ray(origin, frame.Forward);
        }

        var tan = MathF.Tan(FovDegrees * MathF.PI / 360f);
        var dir = Vector3.Normalize(frame.Forward + frame.Right * (nx * tan * aspect) + frame.Up * (ny * tan));
        return new Ray(frame.Eye, dir);
    }

    public bool Project(Vector3 world, float aspect, out Vector2 ndc)
    {
        var frame = GetFrame();
        var delta = world - frame.Eye;
        var z = Vector3.Dot(delta, frame.Forward);
        var x = Vector3.Dot(delta, frame.Right);
        var y = Vector3.Dot(delta, frame.Up);
        if (IsOrthographic)
        {
            var halfH = OrthoHeight * 0.5f;
            var halfW = halfH * MathF.Max(aspect, 0.01f);
            ndc = new Vector2(x / halfW, y / halfH);
            return true;
        }

        if (z <= 0.05f)
        {
            ndc = default;
            return false;
        }
        var tan = MathF.Tan(FovDegrees * MathF.PI / 360f);
        ndc = new Vector2(x / (z * tan * aspect), y / (z * tan));
        return true;
    }
}

public readonly record struct CameraFrame(Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up);

public readonly record struct Ray(Vector3 Origin, Vector3 Direction);
