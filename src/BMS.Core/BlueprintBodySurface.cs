// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using BMS.Blueprint;

namespace BMS.Core;

/// <summary>
/// Evaluates the curved Class-A body implied by extracted blueprint splines.
/// Fixtures query this surface so they sit flush on the panels.
/// </summary>
public sealed class BlueprintBodySurface
{
    public const int Stations = 80;
    public const int Girth = 36;

    public BlueprintDetail Detail { get; }
    public float Length => Detail.Length;
    public float HalfLength => Detail.Length * 0.5f;

    public BlueprintBodySurface(BlueprintDetail detail) => Detail = detail;

    public float Y(float t) => -HalfLength + Math.Clamp(t, 0f, 1f) * Length;

    public float TFromY(float y) => Math.Clamp((y + HalfLength) / Math.Max(0.4f, Length), 0f, 1f);

    public float HalfWidth(float t) =>
        Math.Max(0.34f, BlueprintDetailExtractor.Sample(Detail.BodyHalfWidth, t));

    public float CabinHalf(float t) =>
        Math.Max(0.24f, BlueprintDetailExtractor.Sample(Detail.CabinHalfWidth, t));

    public float Roof(float t) =>
        Math.Max(0.34f, BlueprintDetailExtractor.Sample(Detail.UpperRoofline, t));

    public float Rocker(float t) =>
        Math.Clamp(BlueprintDetailExtractor.Sample(Detail.LowerRocker, t), 0.10f, Detail.BodyClass is "SUV" or "Pickup" ? 0.34f : 0.24f);

    public float Belt(float t)
    {
        var roof = Roof(t);
        if (!InCabin(t)) return roof;
        var sill = BlueprintDetailExtractor.Sample(Detail.WindowSill, t);
        var stable = Math.Min(Detail.Height * 0.66f, Roof(0.55f) - 0.30f);
        if (sill < Detail.Height * 0.48f || sill > stable + 0.04f)
            sill = stable;
        var lo = Math.Min(Detail.Height * 0.54f, roof - 0.22f);
        var hi = Math.Max(lo + 0.02f, Math.Min(stable + 0.03f, roof - 0.16f));
        return Math.Clamp(sill, lo, hi);
    }

    public float CabinStart => Math.Clamp(Detail.WindshieldT, 0.22f, 0.44f);

    public float CabinEnd => Detail.ThreeBox
        ? Math.Clamp(Detail.RoofEndT, CabinStart + 0.18f, 0.78f)
        : Math.Clamp(Detail.RoofEndT, 0.78f, 0.90f);

    public bool InCabin(float t) => t >= CabinStart && t <= CabinEnd;

    /// <summary>
    /// Upper skin of the lower body. Hood and trunk follow the measured silhouette.
    /// The cabin uses the belt so the greenhouse can sit above it.
    /// </summary>
    public float Deck(float t)
    {
        var roof = Roof(t);
        if (t < CabinStart)
        {
            // Keep the measured nose. Only ease the last bit of the hood into the cowl.
            if (t > CabinStart - 0.04f)
            {
                var k = Smooth((t - (CabinStart - 0.04f)) / 0.04f);
                return roof + (Belt(CabinStart) - roof) * k * 0.35f;
            }
            return roof;
        }

        if (t <= CabinEnd) return Belt(t);

        // Behind the cabin the skin follows the measured deck: a flat trunk, or a sloping tailgate.
        var belt = Belt(CabinEnd);
        var kDrop = Smooth((t - CabinEnd) / (Detail.ThreeBox ? 0.07f : 0.10f));
        var skin = belt + (roof - belt) * kDrop;
        if (!Detail.ThreeBox)
            skin = Math.Min(skin, roof);
        return skin;
    }

    public float ArchLip(float y)
    {
        var radius = Detail.WheelRadius * 1.13f;
        var lip = 0f;
        foreach (var axleT in new[] { Detail.FrontAxleT, Detail.RearAxleT })
        {
            var dy = y - Y(axleT);
            if (Math.Abs(dy) >= radius) continue;
            lip = Math.Max(lip, Detail.WheelRadius + MathF.Sqrt(Math.Max(0f, radius * radius - dy * dy)));
        }
        return lip;
    }

    public Vector3 SectionPoint(float t, int girth)
    {
        girth = ((girth % Girth) + Girth) % Girth;
        t = Math.Clamp(t, 0f, 1f);
        var y = Y(t);
        var half = HalfWidth(t);
        var deck = Deck(t);
        var rocker = Math.Max(Rocker(t), 0.12f);
        var floor = Math.Max(0.08f, Math.Min(rocker - 0.02f, rocker * 0.55f));
        var belt = InCabin(t) ? Belt(t) : Math.Min(deck - 0.03f, rocker + (deck - rocker) * 0.70f);
        var crown = InCabin(t) ? 0.008f : 0.022f;
        var top = deck + crown;

        var ang = girth / (float)Girth * MathF.Tau - MathF.PI * 0.5f;
        var end = EndAmount(t);
        // Mid-body is a soft rectangle. Nose and tail round off on a superellipse.
        var n = 5.2f + (3.5f - 5.2f) * end;
        var sx = SignedPow(MathF.Cos(ang), 2f / n);
        var sz = SignedPow(MathF.Sin(ang), 2f / n);

        var mid = (floor + top) * 0.5f;
        var hz = Math.Max(0.08f, (top - floor) * 0.5f);
        var x = sx * half;
        var z = mid + sz * hz;

        if (sz > 0.08f)
        {
            var rise = Smooth((sz - 0.08f) / 0.92f);
            z = Math.Max(z, deck + crown * (1f - sx * sx) * rise);
        }

        // Soft fender crowns. The shoulder stays below the deck, never a knife edge.
        if (sz > 0.55f && MathF.Abs(sx) > 0.62f)
        {
            var corner = Smooth((sz - 0.55f) / 0.45f) * Smooth((MathF.Abs(sx) - 0.62f) / 0.38f);
            x *= 1f - 0.035f * corner;
            z -= 0.010f * corner;
        }

        var creaseZ = InCabin(t) ? belt : Math.Min(deck - 0.05f, belt);
        if (MathF.Abs(sx) > 0.68f)
        {
            var crease = 1f - Math.Clamp(MathF.Abs(z - creaseZ) / 0.055f, 0f, 1f);
            x += MathF.Sign(x == 0f ? sx : x) * 0.018f * crease;
            if (z > rocker + 0.04f && z < creaseZ - 0.04f)
                x *= 0.978f;
        }
        if (z < rocker + 0.01f)
        {
            var tuck = Smooth((rocker + 0.01f - z) / Math.Max(0.04f, rocker - floor + 0.01f));
            x *= 1f - 0.09f * tuck;
        }

        if (InCabin(t) && z > belt)
        {
            var k = Math.Clamp((z - belt) / Math.Max(0.08f, top - belt), 0f, 1f);
            x *= 1f - 0.06f * k;
        }

        // Fender flare over each axle, strongest at the arch crown.
        var flare = ArchFlare(y);
        if (flare > 0f && MathF.Abs(sx) > 0.55f && z > Detail.WheelRadius * 0.45f)
            x *= 1f + 0.035f * flare * Smooth((MathF.Abs(sx) - 0.55f) / 0.45f);

        var p = new Vector3(x, y, Math.Clamp(z, floor, top + 0.012f));
        p = WrapEnds(p, t, half, deck, floor);
        p = CutArch(p, y, half);
        return p;
    }

    public Vector3[] Section(float t)
    {
        var pts = new Vector3[Girth];
        for (var i = 0; i < Girth; i++)
            pts[i] = SectionPoint(t, i);
        return pts;
    }

    /// <summary>Projects a query point onto the curved body and returns the outward normal.</summary>
    public (Vector3 Point, Vector3 Normal) ProjectOntoBodySurface(float x, float y, float z)
    {
        var t = TFromY(y);
        var best = SectionPoint(t, 0);
        var bestD = float.MaxValue;
        var bestI = 0;
        var bestT = t;

        for (var s = -3; s <= 3; s++)
        {
            var ts = Math.Clamp(t + s * 0.010f, 0f, 1f);
            for (var i = 0; i < Girth; i++)
            {
                var p = SectionPoint(ts, i);
                var d = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) * 0.55f + (p.Z - z) * (p.Z - z);
                if (x * p.X < 0f && MathF.Abs(x) > 0.04f) d += 0.45f;
                if (d < bestD)
                {
                    bestD = d;
                    best = p;
                    bestI = i;
                    bestT = ts;
                }
            }
        }

        if (t < 0.10f || t > 0.90f)
        {
            var nose = t < 0.5f;
            var fascia = FasciaPoint(nose, x, z);
            var fd = (fascia.X - x) * (fascia.X - x) + (fascia.Y - y) * (fascia.Y - y) + (fascia.Z - z) * (fascia.Z - z);
            if (fd < bestD + 0.01f)
            {
                best = fascia;
                bestT = nose ? 0.015f : 0.985f;
                bestI = NearestGirth(bestT, best);
            }
        }

        return (best, OutwardNormal(bestT, bestI, best));
    }

    /// <summary>
    /// Point on the closed nose or tail. The lip stays forward, the upper edge and the corners rake back.
    /// </summary>
    public Vector3 FasciaPoint(bool nose, float x, float z)
    {
        var t = nose ? 0.0f : 1.0f;
        var half = Math.Max(0.28f, HalfWidth(nose ? 0.03f : 0.97f));
        var deck = Deck(nose ? 0.02f : 0.98f);
        var floor = Math.Max(0.08f, Rocker(nose ? 0.04f : 0.96f) * 0.50f);
        var edge = Math.Clamp(MathF.Abs(x) / half, 0f, 1.05f);
        var zN = Math.Clamp((z - floor) / Math.Max(0.08f, deck - floor), 0f, 1f);
        // Superellipse falloff so the face is crowned, not a flat rectangle.
        var radial = MathF.Pow(MathF.Pow(Math.Min(edge, 1f), 2.6f) + MathF.Pow(MathF.Abs(zN - 0.42f) * 0.55f, 2.6f), 1f / 2.6f);
        var crown = Math.Clamp(1f - radial, 0f, 1f);
        var y = Y(t);
        if (nose)
        {
            y += 0.16f * Smooth(zN);
            y += 0.11f * edge * edge;
            y -= 0.010f * crown * (1f - edge);
        }
        else
        {
            y -= 0.06f * Smooth(zN);
            y -= 0.08f * edge * edge;
            y += 0.008f * crown * (1f - edge);
        }
        var px = Math.Clamp(x, -half * (1f - 0.06f * edge), half * (1f - 0.06f * edge));
        var pz = Math.Clamp(z, floor, deck + 0.01f);
        return new Vector3(px, y, pz);
    }

    public Vector3 FasciaNormal(bool nose, float x, float z)
    {
        var c = FasciaPoint(nose, x, z);
        var dx = FasciaPoint(nose, x + 0.03f, z) - FasciaPoint(nose, x - 0.03f, z);
        var dz = FasciaPoint(nose, x, z + 0.03f) - FasciaPoint(nose, x, z - 0.03f);
        var n = Vector3.Cross(dx, dz);
        if (n.LengthSquared() < 1e-10f) n = new Vector3(0f, nose ? -1f : 1f, 0.1f);
        n = Vector3.Normalize(n);
        if (nose && n.Y > 0f) n = -n;
        if (!nose && n.Y < 0f) n = -n;
        _ = c;
        return n;
    }

    public Vector3 OutwardNormal(float t, int girth, Vector3 point)
    {
        var a = SectionPoint(t, (girth + Girth - 1) % Girth);
        var b = SectionPoint(t, (girth + 1) % Girth);
        var t1 = Math.Clamp(t + (t > 0.5f ? -0.018f : 0.018f), 0f, 1f);
        var c = SectionPoint(t1, girth);
        var n = Vector3.Cross(b - a, c - point);
        if (n.LengthSquared() < 1e-10f)
            n = new Vector3(point.X, t < 0.5f ? -1f : 1f, 0.15f);
        n = Vector3.Normalize(n);
        var outward = new Vector3(point.X, t < 0.08f ? -1f : t > 0.92f ? 1f : 0f, point.Z - (Deck(t) + Rocker(t)) * 0.5f);
        if (outward.LengthSquared() < 1e-8f) outward = new Vector3(point.X, 0f, 1f);
        if (Vector3.Dot(n, outward) < 0f) n = -n;
        return n;
    }

    private int NearestGirth(float t, Vector3 point)
    {
        var best = 0;
        var bestD = float.MaxValue;
        for (var i = 0; i < Girth; i++)
        {
            var d = Vector3.DistanceSquared(SectionPoint(t, i), point);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }

    private Vector3 WrapEnds(Vector3 p, float t, float half, float deck, float floor)
    {
        if (t < 0.18f)
        {
            var k = Smooth((0.18f - t) / 0.18f);
            var edge = Math.Clamp(MathF.Abs(p.X) / Math.Max(0.05f, half), 0f, 1f);
            var zN = Math.Clamp((p.Z - floor) / Math.Max(0.08f, deck - floor), 0f, 1f);
            // Lip stays at the front tip. The hood leading edge and the corners rake back about 0.18 m.
            p.Y += k * (0.17f * Smooth(zN) + 0.12f * edge * edge);
            p.Y -= k * 0.012f * (1f - edge) * (1f - Smooth(zN));
            p.X *= 1f - 0.015f * k * edge;
        }
        else if (t > 0.84f)
        {
            var k = Smooth((t - 0.84f) / 0.16f);
            var edge = Math.Clamp(MathF.Abs(p.X) / Math.Max(0.05f, half), 0f, 1f);
            var zN = Math.Clamp((p.Z - floor) / Math.Max(0.08f, deck - floor), 0f, 1f);
            p.Y -= k * (0.08f * Smooth(zN) + 0.12f * edge * edge);
            p.Y += k * 0.010f * (1f - edge) * (1f - Smooth(zN));
            p.X *= 1f - 0.02f * k * edge;
        }
        return p;
    }

    private Vector3 CutArch(Vector3 p, float y, float half)
    {
        var lip = ArchLip(y);
        if (lip <= 0.02f || p.Z >= lip) return p;
        if (MathF.Abs(p.X) < half * 0.50f) return p;
        var sign = p.X >= 0f ? 1f : -1f;
        var along = Math.Clamp((lip - Detail.WheelRadius) / Math.Max(0.05f, Detail.WheelRadius * 1.13f), 0f, 1f);
        p.Z = lip;
        p.X = sign * Math.Max(MathF.Abs(p.X), half * (1.012f + 0.028f * along));
        return p;
    }

    private float ArchFlare(float y)
    {
        var radius = Detail.WheelRadius * 1.28f;
        var flare = 0f;
        foreach (var axleT in new[] { Detail.FrontAxleT, Detail.RearAxleT })
        {
            var dy = MathF.Abs(y - Y(axleT));
            if (dy >= radius) continue;
            flare = Math.Max(flare, 1f - dy / radius);
        }
        return flare;
    }

    private static float EndAmount(float t) =>
        t < 0.16f ? Smooth((0.16f - t) / 0.16f) : t > 0.84f ? Smooth((t - 0.84f) / 0.16f) : 0f;

    private static float SignedPow(float v, float e) =>
        MathF.Sign(v) * MathF.Pow(MathF.Abs(v), e);

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
