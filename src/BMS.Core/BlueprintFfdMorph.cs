// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Blueprint;
using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

/// <summary>
/// Smooth free-form deformation of a real multi-part car so its wheelbase, greenhouse,
/// and profile match a measured blueprint without rebuilding the artist mesh.
/// </summary>
public static class BlueprintFfdMorph
{
    public static void Apply(BmsProject project, BlueprintMorphTarget target)
    {
        Flatten(project);
        NormalizeAxes(project);
        FaceNegativeY(project);
        CenterOnX(project);

        if (IsBeamNGDaeCar(project))
        {
            ApplyUniformBeamNGScale(project, target);
            return;
        }

        var wheels = project.Objects.Where(IsWheelHardware).ToList();
        var bodyParts = project.Objects.Where(o => !IsWheelHardware(o) && o.Mesh.Vertices.Count > 0).ToList();
        if (bodyParts.Count == 0)
            throw new InvalidOperationException("The base car has no body mesh to morph.");

        var bounds = BoundsOf(bodyParts);
        if (bounds.IsEmpty || bounds.Size.Y < 0.4f)
            throw new InvalidOperationException("The base car bounds could not be measured.");

        var baseLength = bounds.Size.Y;
        var baseWidth = Math.Max(0.4f, bounds.Size.X);
        var baseHeight = Math.Max(0.4f, bounds.Max.Z - Math.Min(0f, bounds.Min.Z));
        var baseMinY = bounds.Min.Y;
        var baseProfile = SampleTop(bodyParts, baseMinY, baseLength, 64);
        var baseMarks = MeasureLandmarks(baseProfile, wheels, baseMinY, baseLength);
        var baseAxles = MeasureAxles(wheels, baseMarks, baseMinY, baseLength, baseHeight);

        var targetMarks = new[]
        {
            0f,
            target.FrontAxleY,
            target.WindshieldBaseY,
            target.RoofStartY,
            target.RoofEndY,
            target.RearAxleY,
            1f
        };
        var baseMarksU = new[]
        {
            0f,
            baseMarks.FrontAxle,
            baseMarks.Windshield,
            baseMarks.RoofStart,
            baseMarks.RoofEnd,
            baseMarks.RearAxle,
            1f
        };
        MakeMonotone(baseMarksU);
        MakeMonotone(targetMarks);
        // A missed wheel measurement used to park the front axle on the bumper and crush the headlights.
        if (target.RearAxleY - target.FrontAxleY < 0.46f || target.FrontAxleY < 0.12f || target.RearAxleY > 0.90f)
        {
            targetMarks[1] = baseMarksU[1];
            targetMarks[5] = baseMarksU[5];
            MakeMonotone(targetMarks);
        }

        // Artist-preserving proportion morph. No per-slice blueprint Z samples.
        var lengthScale = Math.Clamp(target.Length / baseLength, 0.93f, 1.07f);
        var widthScale = Math.Clamp(target.Width / baseWidth, 0.93f, 1.07f);
        var heightScale = Math.Clamp(target.Height / baseHeight, 0.93f, 1.07f);
        var (minLh, maxLh) = ClassLengthOverHeight(target.BodyClass);
        var lengthOverHeight = (baseLength * lengthScale) / Math.Max(0.2f, baseHeight * heightScale);
        if (lengthOverHeight < minLh)
            lengthScale = Math.Clamp(minLh * baseHeight * heightScale / baseLength, 0.93f, 1.07f);
        else if (lengthOverHeight > maxLh)
            lengthScale = Math.Clamp(maxLh * baseHeight * heightScale / baseLength, 0.93f, 1.07f);
        var archScale = MathF.Sqrt(Math.Max(0.01f, lengthScale * heightScale));
        var outLength = baseLength * lengthScale;
        var belt = Math.Clamp(baseHeight * 0.52f, 0.42f, baseHeight * 0.70f);
        var roofBias = Math.Clamp(target.RoofHeightRatio - 0.92f, -0.03f, 0.03f);
        var hoodBias = Math.Clamp(target.HoodHeightRatio - 0.55f, -0.03f, 0.03f);
        var trunkBias = Math.Clamp(target.TrunkHeightRatio - 0.62f, -0.03f, 0.03f);

        var axleOut = new float[baseAxles.Count];
        for (var i = 0; i < baseAxles.Count; i++)
        {
            var axleU = Math.Clamp((baseAxles[i].Y - baseMinY) / baseLength, 0f, 1f);
            // Keep the arch on the scaled factory hub so the circular wheel never leaves the opening.
            axleOut[i] = -outLength * 0.5f + axleU * outLength;
        }

        foreach (var obj in bodyParts)
        {
            foreach (var vertex in obj.Mesh.Vertices)
            {
                var p = vertex.Position;
                var u = Math.Clamp((p.Y - baseMinY) / baseLength, 0f, 1f);
                var x = p.X * widthScale;
                var y = -outLength * 0.5f + u * outLength;
                var z = p.Z * heightScale;

                var arch = -1;
                var archDist = float.MaxValue;
                for (var i = 0; i < baseAxles.Count; i++)
                {
                    var dy = MathF.Abs(p.Y - baseAxles[i].Y);
                    if (dy <= baseAxles[i].Radius * 1.35f && dy < archDist)
                    {
                        arch = i;
                        archDist = dy;
                    }
                }

                if (arch >= 0)
                {
                    // Wheel-arch zones stay rigid in Y and Z so the opening stays circular.
                    var axle = baseAxles[arch];
                    y = axleOut[arch] + (p.Y - axle.Y) * archScale;
                    z = axle.Z * archScale + (p.Z - axle.Z) * archScale;
                }
                else
                {
                    y += MidDoorShift(p.Y, y, baseAxles, axleOut, archScale, baseMinY, baseLength, outLength);
                    var contour = ContourBias(u, p.Z, belt, roofBias, hoodBias, trunkBias);
                    z = p.Z * heightScale * (1f + contour);
                }

                vertex.Position = new Vector3(x, y, z);
            }
            obj.Mesh.RecalculateAll();
        }

        var wheelScale = archScale;
        var fenders = bodyParts.Where(o => !o.Name.Contains("mirror", StringComparison.OrdinalIgnoreCase)).ToList();
        var bodyHalf = MathF.Max(0.4f, BoundsOf(fenders.Count > 0 ? fenders : bodyParts).Size.X * 0.5f);
        ReseatWheels(wheels, baseAxles, baseMinY, baseLength, outLength, wheelScale, widthScale, bodyHalf);
        PaintBody(project, target.PaintHex);
        GroundVehicle(project);
        KeepGlassTransparent(project);
    }

    private static bool IsBeamNGDaeCar(BmsProject project) =>
        project.WheelHubs.Count >= 4
        || project.Objects.Any(o => (o.ClassificationReason ?? "").Contains("BeamNG.drive", StringComparison.OrdinalIgnoreCase));

    /// <summary>Uniform per-axis scale for a real BeamNG DAE. No per-slice vertex warping.</summary>
    private static void ApplyUniformBeamNGScale(BmsProject project, BlueprintMorphTarget target)
    {
        var wheels = project.Objects.Where(IsWheelHardware).ToList();
        var bodyParts = project.Objects.Where(o => !IsWheelHardware(o) && o.Mesh.Vertices.Count > 0).ToList();
        if (bodyParts.Count == 0)
            throw new InvalidOperationException("The base car has no body mesh to morph.");

        var bounds = BoundsOf(bodyParts);
        if (bounds.IsEmpty || bounds.Size.Y < 0.4f)
            throw new InvalidOperationException("The base car bounds could not be measured.");

        var sx = Math.Clamp(target.Width / Math.Max(0.4f, bounds.Size.X), 0.96f, 1.04f);
        var sy = Math.Clamp(target.Length / bounds.Size.Y, 0.96f, 1.04f);
        var sz = Math.Clamp(target.Height / Math.Max(0.4f, bounds.Max.Z - Math.Min(0f, bounds.Min.Z)), 0.96f, 1.04f);
        // Keep the sedan sleek. Length stays close to the factory BeamNG body.
        sy = Math.Clamp(sy, 0.98f, 1.02f);

        var cx = bounds.Center.X;
        var cy = bounds.Center.Y;
        foreach (var obj in bodyParts)
        {
            foreach (var v in obj.Mesh.Vertices)
            {
                var p = v.Position;
                v.Position = new Vector3(cx + (p.X - cx) * sx, cy + (p.Y - cy) * sy, p.Z * sz);
            }
            obj.Mesh.RecalculateAll();
        }

        foreach (var hub in project.WheelHubs)
        {
            hub.X = cx + (hub.X - cx) * sx;
            hub.Y = cy + (hub.Y - cy) * sy;
            hub.Z *= sz;
        }

        var midY = wheels.Count == 0 ? cy : wheels.Average(w =>
        {
            w.Mesh.RecalculateBounds();
            return w.Mesh.Bounds.Center.Y;
        });
        foreach (var group in wheels.GroupBy(w => CornerKey(w, midY)))
        {
            var parts = group.ToList();
            var box = BoundsOf(parts);
            if (box.IsEmpty) continue;
            var center = box.Center;
            var x = cx + (center.X - cx) * sx;
            var y = cy + (center.Y - cy) * sy;
            var hubZ = center.Z * sz;
            foreach (var part in parts)
            {
                foreach (var v in part.Mesh.Vertices)
                {
                    var p = v.Position - center;
                    v.Position = new Vector3(p.X + x, p.Y + y, p.Z + hubZ);
                }
                part.Transform = new ObjectTransform();
                part.ParentId = null;
                part.Mesh.RecalculateAll();
            }
        }

        PaintBody(project, target.PaintHex);
        GroundVehicle(project);
        KeepGlassTransparent(project);
    }

    /// <summary>
    /// Measures the loaded car and remaps it so length is Y, width is X, and height is Z.
    /// </summary>
    public static void NormalizeAxes(BmsProject project)
    {
        var bounds = BoundsOf(project.Objects);
        if (bounds.IsEmpty) return;
        var spans = new[] { bounds.Size.X, bounds.Size.Y, bounds.Size.Z };
        var lengthAxis = spans[1] >= spans[0] && spans[1] >= spans[2] ? 1 : spans[0] >= spans[2] ? 0 : 2;
        var heightAxis = 2;
        if (lengthAxis == 2)
            heightAxis = bounds.Min.Y <= bounds.Min.X ? 1 : 0;
        else if (Math.Abs(bounds.Min.Z) > 0.25f && bounds.Min.Y < bounds.Min.Z && spans[1] < spans[lengthAxis] * 0.55f)
            heightAxis = 1;
        var widthAxis = 3 - lengthAxis - heightAxis;
        if (lengthAxis == 1 && widthAxis == 0 && heightAxis == 2) return;

        foreach (var obj in project.Objects)
        {
            foreach (var v in obj.Mesh.Vertices)
            {
                var p = v.Position;
                var n = v.Normal;
                v.Position = new Vector3(Axis(p, widthAxis), Axis(p, lengthAxis), Axis(p, heightAxis));
                v.Normal = new Vector3(Axis(n, widthAxis), Axis(n, lengthAxis), Axis(n, heightAxis));
            }
            obj.Mesh.RecalculateAll();
        }
    }

    private static float Axis(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    public static void MountSpoiler(BmsProject project, FixtureDef spoiler)
    {
        if (project.Objects.Any(o =>
                o.Category == ComponentCategory.Wing
                || o.Name.Contains("spoiler", StringComparison.OrdinalIgnoreCase)
                || (o.Name.Contains("wing", StringComparison.OrdinalIgnoreCase)
                    && !o.Name.Contains("steering", StringComparison.OrdinalIgnoreCase)
                    && !o.Name.Contains("window", StringComparison.OrdinalIgnoreCase))))
            return;

        List<AssetPart> parts;
        try
        {
            if (BeamNGLiveParts.IsLiveFile(spoiler.File))
                parts = BeamNGLiveParts.Load(spoiler.File);
            else if (StudioAssets.Available(spoiler.File))
                parts = StudioAssets.Load(spoiler.File);
            else
                return;
        }
        catch
        {
            return;
        }

        var body = project.Objects.Where(o => !IsWheelHardware(o) && o.Category != ComponentCategory.Window).ToList();
        var bounds = BoundsOf(body);
        if (bounds.IsEmpty) return;
        var deckY = bounds.Max.Y - bounds.Size.Y * 0.08f;
        var deckZ = DeckHeight(body, deckY);
        var group = Guid.NewGuid().ToString("N");

        foreach (var part in parts)
        {
            var mesh = BlueprintTemplateBuilder.CloneMesh(part.Mesh);
            LaySpoilerFlat(mesh);
            mesh.RecalculateBounds();
            if (mesh.Bounds.IsEmpty) continue;
            var scale = 1f;
            if (mesh.Bounds.Diagonal > 20f) scale = 0.01f;
            var center = mesh.Bounds.Center;
            foreach (var v in mesh.Vertices)
            {
                v.Position = new Vector3(
                    (v.Position.X - center.X) * scale,
                    (v.Position.Y - center.Y) * scale,
                    (v.Position.Z - mesh.Bounds.Min.Z) * scale);
            }
            mesh.RecalculateAll();

            var surface = string.IsNullOrWhiteSpace(part.Surface) ? "Paint" : part.Surface;
            var obj = new SceneObject
            {
                Name = SceneGraph.UniqueName(project, "Rear spoiler " + surface),
                Mesh = mesh,
                Category = ComponentCategory.Wing,
                CategoryManuallySet = true,
                ClassificationReason = "Mounted from the blueprint rear spoiler.",
                Surface = surface,
                BaseColor = surface == "Paint" ? PaintOr(part, project) : StudioAssets.Hex(part.BaseColor),
                Metallic = surface == "Paint" ? 0.62f : part.Metallic,
                Roughness = surface == "Paint" ? 0.22f : part.Roughness,
                Clearcoat = surface == "Paint" ? 1f : part.Clearcoat,
                ClearcoatRoughness = 0.06f,
                Opacity = part.Opacity <= 0f ? 1f : part.Opacity,
                FixtureId = spoiler.Id,
                FixtureGroup = group,
                TwoSided = true
            };
            obj.Transform.Translation = new Vector3(0f, deckY, deckZ);
            project.Objects.Add(obj);
        }
    }

    private static string PaintOr(AssetPart part, BmsProject project)
    {
        var painted = project.Objects.FirstOrDefault(o => o.Surface == "Paint" && !string.IsNullOrWhiteSpace(o.BaseColor));
        if (painted != null) return painted.BaseColor;
        return StudioAssets.Hex(part.BaseColor);
    }

    private static void LaySpoilerFlat(EditableMesh mesh)
    {
        mesh.RecalculateBounds();
        if (mesh.Bounds.IsEmpty) return;
        var size = mesh.Bounds.Size;
        // Artist spoilers are already Z-up. Only lay a wing down when its height is the long axis.
        if (size.Z <= size.X && size.Z <= Math.Max(size.Y, 0.05f) * 1.35f) return;
        foreach (var v in mesh.Vertices)
        {
            var p = v.Position;
            v.Position = new Vector3(p.X, p.Z, -p.Y);
            v.Normal = new Vector3(v.Normal.X, v.Normal.Z, -v.Normal.Y);
        }
        foreach (var face in mesh.Faces)
            face.Indices.Reverse();
    }

    private static void Flatten(BmsProject project)
    {
        foreach (var obj in project.Objects)
        {
            var world = SceneGraph.WorldMatrix(project, obj);
            foreach (var vertex in obj.Mesh.Vertices)
            {
                vertex.Position = Vector3.Transform(vertex.Position, world);
                var n = Vector3.TransformNormal(vertex.Normal, world);
                if (n.LengthSquared() > 1e-10f) vertex.Normal = Vector3.Normalize(n);
            }
            obj.ParentId = null;
            obj.Transform = new ObjectTransform();
            obj.Mesh.RecalculateAll();
        }
    }

    private static void CenterOnX(BmsProject project)
    {
        var bounds = BoundsOf(project.Objects);
        if (bounds.IsEmpty) return;
        var cx = bounds.Center.X;
        if (Math.Abs(cx) < 0.001f) return;
        foreach (var obj in project.Objects)
        {
            foreach (var v in obj.Mesh.Vertices)
                v.Position = new Vector3(v.Position.X - cx, v.Position.Y, v.Position.Z);
            obj.Mesh.RecalculateAll();
        }
    }

    private static bool IsWheel(SceneObject obj) => IsWheelHardware(obj);

    private static bool IsWheelHardware(SceneObject obj)
    {
        if (obj.Category is ComponentCategory.Wheel or ComponentCategory.Tire or ComponentCategory.Rim) return true;
        var name = obj.Name;
        if (name.Contains("steer", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Contains("arch", StringComparison.OrdinalIgnoreCase) || name.Contains("well", StringComparison.OrdinalIgnoreCase))
            return false;
        return name.Contains("wheel", StringComparison.OrdinalIgnoreCase)
            || name.Contains("tire", StringComparison.OrdinalIgnoreCase)
            || name.Contains("tyre", StringComparison.OrdinalIgnoreCase)
            || name.Contains("caliper", StringComparison.OrdinalIgnoreCase)
            || name.Contains("brake", StringComparison.OrdinalIgnoreCase);
    }

    private static Aabb BoundsOf(IEnumerable<SceneObject> objects)
    {
        var box = Aabb.Empty;
        foreach (var obj in objects)
        {
            obj.Mesh.RecalculateBounds();
            box = Aabb.Union(box, obj.Mesh.Bounds);
        }
        return box;
    }

    private static float[] SampleTop(List<SceneObject> parts, float minY, float length, int stations)
    {
        var top = new float[stations];
        Array.Fill(top, float.NegativeInfinity);
        foreach (var obj in parts)
        {
            if (obj.Category == ComponentCategory.Window) continue;
            foreach (var v in obj.Mesh.Vertices)
            {
                var u = Math.Clamp((v.Position.Y - minY) / length, 0f, 1f);
                var i = Math.Clamp((int)MathF.Round(u * (stations - 1)), 0, stations - 1);
                if (v.Position.Z > top[i]) top[i] = v.Position.Z;
            }
        }
        FillCurve(top);
        return top;
    }

    private static float[] SampleHalfWidth(List<SceneObject> parts, float minY, float length, int stations)
    {
        var half = new float[stations];
        foreach (var obj in parts)
        {
            foreach (var v in obj.Mesh.Vertices)
            {
                var u = Math.Clamp((v.Position.Y - minY) / length, 0f, 1f);
                var i = Math.Clamp((int)MathF.Round(u * (stations - 1)), 0, stations - 1);
                half[i] = Math.Max(half[i], Math.Abs(v.Position.X));
            }
        }
        FillCurve(half);
        return half;
    }

    private static (float FrontAxle, float RearAxle, float Windshield, float RoofStart, float RoofEnd) MeasureLandmarks(
        float[] top, List<SceneObject> wheels, float minY, float length)
    {
        var front = 0.22f;
        var rear = 0.78f;
        if (wheels.Count > 0)
        {
            var centers = wheels.Select(w =>
            {
                w.Mesh.RecalculateBounds();
                return w.Mesh.Bounds.Center.Y;
            }).OrderBy(y => y).ToList();
            front = Math.Clamp((centers.First() - minY) / length, 0.08f, 0.45f);
            rear = Math.Clamp((centers.Last() - minY) / length, 0.55f, 0.92f);
        }

        var peak = top.Max();
        var windshield = 0.28f;
        for (var i = 4; i < top.Length / 2; i++)
        {
            if (top[i] > peak * 0.62f && top[i] - top[i - 3] > peak * 0.04f)
            {
                windshield = i / (float)(top.Length - 1);
                break;
            }
        }
        var roofStart = windshield;
        var roofEnd = 0.7f;
        for (var i = 0; i < top.Length; i++)
        {
            if (top[i] >= peak * 0.94f)
            {
                roofStart = i / (float)(top.Length - 1);
                break;
            }
        }
        for (var i = top.Length - 1; i >= 0; i--)
        {
            if (top[i] >= peak * 0.94f)
            {
                roofEnd = i / (float)(top.Length - 1);
                break;
            }
        }
        if (roofEnd <= roofStart) roofEnd = Math.Min(0.86f, roofStart + 0.2f);
        return (front, rear, windshield, roofStart, roofEnd);
    }

    private sealed class Axle
    {
        public float Y;
        public float Z;
        public float Radius;
        public bool Front;
    }

    private static List<Axle> MeasureAxles(
        List<SceneObject> wheels,
        (float FrontAxle, float RearAxle, float Windshield, float RoofStart, float RoofEnd) marks,
        float minY,
        float length,
        float height)
    {
        var axles = new List<Axle>();
        if (wheels.Count > 0)
        {
            var mid = wheels.Average(w =>
            {
                w.Mesh.RecalculateBounds();
                return w.Mesh.Bounds.Center.Y;
            });
            foreach (var front in new[] { true, false })
            {
                var group = wheels.Where(w =>
                {
                    w.Mesh.RecalculateBounds();
                    return front ? w.Mesh.Bounds.Center.Y <= mid : w.Mesh.Bounds.Center.Y > mid;
                }).ToList();
                if (group.Count == 0) continue;
                var box = BoundsOf(group);
                axles.Add(new Axle
                {
                    Y = box.Center.Y,
                    Z = box.Center.Z,
                    Radius = Math.Max(0.12f, box.Size.Z * 0.5f),
                    Front = front
                });
            }
        }

        if (axles.Count == 0)
        {
            var radius = Math.Clamp(height * 0.22f, 0.28f, 0.40f);
            axles.Add(new Axle { Y = minY + marks.FrontAxle * length, Z = radius, Radius = radius, Front = true });
            axles.Add(new Axle { Y = minY + marks.RearAxle * length, Z = radius, Radius = radius, Front = false });
        }
        return axles;
    }

    private static void RestoreCircularArch(ref float y, ref float z, Vector3 original, List<Axle> axles, BlueprintMorphTarget target, float belt)
    {
        foreach (var axle in axles)
        {
            var dy = original.Y - axle.Y;
            var dz = original.Z - axle.Z;
            var dist = MathF.Sqrt(dy * dy + dz * dz);
            var outer = Math.Abs(original.X) > 0.18f;
            if (!outer || original.Z > belt || dist > axle.Radius * 1.38f) continue;

            var scale = target.WheelRadius / Math.Max(0.08f, axle.Radius);
            var axleU = axle.Front ? target.FrontAxleY : target.RearAxleY;
            var axleY = -target.Length * 0.5f + axleU * target.Length;
            var restoredY = axleY + dy * scale;
            var restoredZ = target.WheelRadius + dz * scale;
            var influence = 1f - SmoothStep((dist - axle.Radius * 1.02f) / Math.Max(0.02f, axle.Radius * 0.36f));
            y = y + (restoredY - y) * influence;
            z = z + (restoredZ - z) * influence;
        }
    }

    private static float MidDoorShift(float sourceY, float uniformY, List<Axle> axles, float[] axleOut, float archScale, float baseMinY, float baseLength, float outLength)
    {
        if (axles.Count < 2 || axleOut.Length < 2) return 0f;
        var front = 0;
        var rear = 0;
        for (var i = 1; i < axles.Count; i++)
        {
            if (axles[i].Y < axles[front].Y) front = i;
            if (axles[i].Y > axles[rear].Y) rear = i;
        }
        var frontReach = axles[front].Radius * 1.35f;
        var rearReach = axles[rear].Radius * 1.35f;
        var frontEdge = axles[front].Y + frontReach;
        var rearEdge = axles[rear].Y - rearReach;
        var frontBound = axleOut[front] + frontReach * archScale;
        var rearBound = axleOut[rear] - rearReach * archScale;
        var frontShift = frontBound - UniformY(frontEdge, baseMinY, baseLength, outLength);
        var rearShift = rearBound - UniformY(rearEdge, baseMinY, baseLength, outLength);
        if (rearEdge <= frontEdge) return (frontShift + rearShift) * 0.5f;

        if (sourceY <= frontEdge)
        {
            // Bumper tip keeps the scaled overall length. The shift fades in toward the arch.
            var nose = axles[front].Y - frontReach * 1.8f;
            var t = SmoothStep(Math.Clamp((sourceY - nose) / Math.Max(0.05f, frontEdge - nose), 0f, 1f));
            return frontShift * t;
        }
        if (sourceY >= rearEdge)
        {
            var tail = axles[rear].Y + rearReach * 1.8f;
            var t = SmoothStep(Math.Clamp((tail - sourceY) / Math.Max(0.05f, tail - rearEdge), 0f, 1f));
            return rearShift * t;
        }
        var span = Math.Max(0.05f, rearEdge - frontEdge);
        var u = SmoothStep((sourceY - frontEdge) / span);
        var want = frontBound + (rearBound - frontBound) * u;
        return want - uniformY;
    }

    private static float UniformY(float sourceY, float baseMinY, float baseLength, float outLength)
    {
        var u = (sourceY - baseMinY) / Math.Max(0.05f, baseLength);
        return -outLength * 0.5f + u * outLength;
    }

    private static float ContourBias(float u, float z, float belt, float roofBias, float hoodBias, float trunkBias)
    {
        if (z <= belt) return 0f;
        var fade = SmoothStep((z - belt) / 0.16f);
        var hood = MathF.Exp(-MathF.Pow((u - 0.18f) / 0.16f, 2f));
        var roof = MathF.Exp(-MathF.Pow((u - 0.50f) / 0.22f, 2f));
        var trunk = MathF.Exp(-MathF.Pow((u - 0.84f) / 0.14f, 2f));
        var bias = hoodBias * hood + roofBias * roof + trunkBias * trunk;
        return Math.Clamp(bias, -0.03f, 0.03f) * fade;
    }

    public static (float Min, float Max) ClassLengthOverHeight(string bodyClass) => bodyClass switch
    {
        "Coupe" => (3.05f, 3.55f),
        "SUV" => (2.50f, 2.95f),
        "Pickup" => (2.75f, 3.45f),
        "Hatchback" => (2.65f, 3.05f),
        _ => (2.95f, 3.35f)
    };

    private static float MapStation(float u, float[] source, float[] target)
    {
        for (var i = 0; i < source.Length - 1; i++)
        {
            if (u > source[i + 1] && i < source.Length - 2) continue;
            var span = Math.Max(1e-4f, source[i + 1] - source[i]);
            var t = Math.Clamp((u - source[i]) / span, 0f, 1f);
            var t2 = t * t;
            var t3 = t2 * t;
            // Cubic Hermite with zero end slope keeps the station map C1 and stops the mesh from kinking.
            var h = 3f * t2 - 2f * t3;
            return target[i] + (target[i + 1] - target[i]) * h;
        }
        return target[^1];
    }

    private static void MakeMonotone(float[] values)
    {
        values[0] = 0f;
        values[^1] = 1f;
        for (var i = 1; i < values.Length; i++)
            values[i] = Math.Max(values[i], values[i - 1] + 0.02f);
        values[^1] = 1f;
        for (var i = values.Length - 2; i >= 0; i--)
            values[i] = Math.Min(values[i], values[i + 1] - 0.02f);
        values[0] = 0f;
    }

    private static void ReseatWheels(
        List<SceneObject> wheels,
        List<Axle> axles,
        float baseMinY,
        float baseLength,
        float outLength,
        float wheelScale,
        float widthScale,
        float bodyHalf)
    {
        if (wheels.Count == 0) return;
        var midY = wheels.Average(w =>
        {
            w.Mesh.RecalculateBounds();
            return w.Mesh.Bounds.Center.Y;
        });
        var groups = wheels.GroupBy(w => CornerKey(w, midY)).Select(g => g.ToList()).ToList();

        foreach (var group in groups)
        {
            var box = BoundsOf(group);
            if (box.IsEmpty) continue;
            var center = box.Center;
            var radius = Math.Max(0.05f, box.Size.Z * 0.5f);
            var scale = wheelScale;
            var front = center.Y <= midY;
            var axle = axles.FirstOrDefault(a => a.Front == front);
            var axleY = axle?.Y ?? center.Y;
            var axleU = Math.Clamp((axleY - baseMinY) / Math.Max(0.05f, baseLength), 0f, 1f);
            // Keep each wheel on the scaled factory hub so the tire stays inside its arch.
            var y = -outLength * 0.5f + axleU * outLength;
            var x = center.X * widthScale;
            var tireHalf = MathF.Max(0.08f, box.Size.X * 0.5f * scale);
            var maxCenter = MathF.Max(0.35f, bodyHalf - tireHalf - 0.015f);
            if (MathF.Abs(x) > maxCenter) x = MathF.Sign(x) * maxCenter;
            var hubZ = radius * scale;
            foreach (var part in group)
            {
                foreach (var v in part.Mesh.Vertices)
                {
                    var p = (v.Position - center) * scale;
                    v.Position = new Vector3(p.X + x, p.Y + y, p.Z + hubZ);
                }
                part.Transform = new ObjectTransform();
                part.ParentId = null;
                part.Mesh.RecalculateAll();
            }
        }
    }

    private static string CornerKey(SceneObject wheel, float midY)
    {
        wheel.Mesh.RecalculateBounds();
        var c = wheel.Mesh.Bounds.Center;
        return (c.Y <= midY ? "F" : "R") + (c.X >= 0f ? "L" : "R");
    }

    private static void KeepGlassTransparent(BmsProject project)
    {
        foreach (var obj in project.Objects)
        {
            if (obj.Surface is "Paint" or "Trim" or "Chrome" or "Interior" or "Taillight" or "Signal" or "Rubber")
                continue;
            var glass = obj.Surface == "Glass"
                || obj.Category == ComponentCategory.Window
                || obj.Name.Contains("windshield", StringComparison.OrdinalIgnoreCase);
            if (!glass) continue;
            var headGlass = obj.Name.Contains("headlight", StringComparison.OrdinalIgnoreCase)
                || obj.Name.Contains("foglight", StringComparison.OrdinalIgnoreCase)
                || MathF.Abs(obj.Opacity - 0.28f) < 0.02f;
            obj.Surface = "Glass";
            obj.Category = ComponentCategory.Window;
            obj.Opacity = headGlass ? 0.28f : 0.36f;
            obj.Roughness = 0.04f;
            obj.Metallic = 0.02f;
            obj.Clearcoat = 0.85f;
            obj.TwoSided = true;
            obj.BaseColor = headGlass ? "#E8F2F8" : "#182028";
        }
    }

    private static void GroundVehicle(BmsProject project)
    {
        var wheels = project.Objects.Where(IsWheel).ToList();
        float shift = 0f;
        if (wheels.Count > 0)
        {
            var minZ = wheels.Min(w =>
            {
                w.Mesh.RecalculateBounds();
                return w.Mesh.Bounds.Min.Z;
            });
            shift = -minZ;
        }
        else
        {
            var bounds = BoundsOf(project.Objects);
            if (!bounds.IsEmpty) shift = -bounds.Min.Z;
        }

        if (Math.Abs(shift) >= 0.002f)
        {
            foreach (var obj in project.Objects)
            {
                foreach (var v in obj.Mesh.Vertices)
                    v.Position = new Vector3(v.Position.X, v.Position.Y, v.Position.Z + shift);
                obj.Mesh.RecalculateAll();
            }
            foreach (var hub in project.WheelHubs)
                hub.Z += shift;
        }
    }

    private static void PaintBody(BmsProject project, string paintHex)
    {
        foreach (var obj in project.Objects)
        {
            if (IsWheelHardware(obj)) continue;
            if (obj.Category is ComponentCategory.Window or ComponentCategory.Headlight or ComponentCategory.Taillight
                or ComponentCategory.Mirror or ComponentCategory.Seat or ComponentCategory.Dashboard
                or ComponentCategory.SteeringWheel or ComponentCategory.Exhaust or ComponentCategory.Radiator)
                continue;
            if (obj.Surface is "Glass" or "Rubber" or "Chrome" or "Interior" or "Emissive" or "Trim" or "Taillight" or "Signal" or "Reverse") continue;
            var label = obj.Name;
            if (label.Contains("glass", StringComparison.OrdinalIgnoreCase)
                || label.Contains("mirror", StringComparison.OrdinalIgnoreCase)
                || label.Contains("lamp", StringComparison.OrdinalIgnoreCase)
                || label.Contains("light", StringComparison.OrdinalIgnoreCase)
                || label.Contains("interior", StringComparison.OrdinalIgnoreCase)
                || label.Contains("headliner", StringComparison.OrdinalIgnoreCase)
                || label.Contains("pillar", StringComparison.OrdinalIgnoreCase)
                || label.Contains("lining", StringComparison.OrdinalIgnoreCase)
                || label.Contains("seat", StringComparison.OrdinalIgnoreCase)
                || label.Contains("steer", StringComparison.OrdinalIgnoreCase))
                continue;
            if (obj.Surface != "Paint" && obj.Category is not (ComponentCategory.BodyShell or ComponentCategory.Door
                or ComponentCategory.Hood or ComponentCategory.Trunk or ComponentCategory.Fender or ComponentCategory.Bumper))
                continue;

            obj.BaseColor = paintHex;
            obj.Surface = "Paint";
            obj.Metallic = 0.55f;
            obj.Roughness = 0.18f;
            obj.Clearcoat = 1f;
            obj.ClearcoatRoughness = 0.05f;
            obj.Opacity = 1f;
            obj.Gloss = 0.78f;
        }
    }

    private static float DeckHeight(List<SceneObject> body, float y)
    {
        var best = 0.6f;
        foreach (var obj in body)
        {
            foreach (var v in obj.Mesh.Vertices)
            {
                if (Math.Abs(v.Position.Y - y) > 0.12f || Math.Abs(v.Position.X) > 0.25f) continue;
                if (v.Position.Z > best) best = v.Position.Z;
            }
        }
        return best;
    }

    private static void FaceNegativeY(BmsProject project)
    {
        var lights = project.Objects.Where(o =>
            o.Category == ComponentCategory.Headlight
            || o.Name.Contains("headlight", StringComparison.OrdinalIgnoreCase)
            || o.Name.Contains("headlamp", StringComparison.OrdinalIgnoreCase)).ToList();
        var tails = project.Objects.Where(o =>
            o.Category == ComponentCategory.Taillight
            || o.Name.Contains("taillight", StringComparison.OrdinalIgnoreCase)
            || o.Name.Contains("taillamp", StringComparison.OrdinalIgnoreCase)).ToList();
        var bounds = BoundsOf(project.Objects);
        if (bounds.IsEmpty) return;
        float noseY;
        if (lights.Count > 0)
        {
            noseY = lights.Average(o =>
            {
                o.Mesh.RecalculateBounds();
                return o.Mesh.Bounds.Center.Y;
            });
        }
        else if (tails.Count > 0)
        {
            var tailY = tails.Average(o =>
            {
                o.Mesh.RecalculateBounds();
                return o.Mesh.Bounds.Center.Y;
            });
            noseY = tailY > bounds.Center.Y ? bounds.Min.Y : bounds.Max.Y;
        }
        else
        {
            noseY = bounds.Min.Y;
        }
        if (noseY <= bounds.Center.Y) return;
        foreach (var obj in project.Objects)
        {
            foreach (var v in obj.Mesh.Vertices)
            {
                v.Position = new Vector3(-v.Position.X, -v.Position.Y, v.Position.Z);
                v.Normal = new Vector3(-v.Normal.X, -v.Normal.Y, v.Normal.Z);
            }
            foreach (var face in obj.Mesh.Faces)
                face.Indices.Reverse();
            obj.Mesh.RecalculateAll();
        }
    }

    private static void FillCurve(float[] values)
    {
        var last = 0f;
        var seen = false;
        for (var i = 0; i < values.Length; i++)
        {
            if (float.IsFinite(values[i]) && values[i] > 0f)
            {
                last = values[i];
                seen = true;
            }
            else if (seen) values[i] = last;
        }
        last = values.LastOrDefault(v => v > 0f);
        for (var i = values.Length - 1; i >= 0; i--)
        {
            if (values[i] > 0f) last = values[i];
            else values[i] = last;
        }
    }

    private static float Sample(float[] values, float u)
    {
        if (values.Length == 0) return 0f;
        if (values.Length == 1) return values[0];
        var x = Math.Clamp(u, 0f, 1f) * (values.Length - 1);
        var i = Math.Clamp((int)x, 0, values.Length - 2);
        var t = x - i;
        return values[i] * (1f - t) + values[i + 1] * t;
    }

    private static float SmoothStep(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
