// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;

namespace Lumora.Godot.Helpers;

internal struct CaptureHold
{
    public Vector2I Size;
    public Vector2I Plain;
    public Vector2I Peak;
    public Vector2I High;
    public Vector2I Before;
    public double ShrunkAt;
    public double OverSince;
    public double SeenAt;
    public double Waste;
}

internal static class MirrorCaptureMath
{
    // frustum follows the glass edges, not head rotation or display aspect. each eye keeps its own reflected position
    public static bool TryFrame(Vector3 eye, Transform3D glass, Vector2 size, float distance,
        out Transform3D camera, out Projection projection)
    {
        camera = Transform3D.Identity;
        projection = Projection.Identity;
        var right = glass.Basis.X.Normalized();
        var normal = glass.Basis.X.Cross(glass.Basis.Y).Normalized();
        var up = normal.Cross(right);
        float depth = -(eye - glass.Origin).Dot(normal);
        if (!eye.IsFinite() || !normal.IsFinite() || !size.IsFinite() || size.X <= 0f || size.Y <= 0f
            || !(depth > 0.001f) || !float.IsFinite(distance) || !(distance > 0f))
            return false;

        camera = new Transform3D(new Basis(right, up, normal), eye + normal * (2f * depth));
        var centre = camera.AffineInverse() * glass.Origin;
        float halfWidth = glass.Basis.X.Length() * size.X * 0.5f;
        float halfHeight = glass.Basis.Y.Dot(up) * size.Y * 0.5f;
        // 0.5 mm allowance for geometry touching the glass, clip everything behind it
        float near = MathF.Max(0.001f, depth - 0.0005f);
        float scale = near / depth;
        projection = Projection.CreateFrustum(
            (centre.X - halfWidth) * scale, (centre.X + halfWidth) * scale,
            (centre.Y - halfHeight) * scale, (centre.Y + halfHeight) * scale,
            near, depth + distance);
        // non-uniformly scaled rotated parents can shear the bloody glass, cancel it in clip space so the four
        // corners still land on the four texture corners
        float shear = glass.Basis.Y.Dot(right) / glass.Basis.Y.Dot(up);
        projection.Y.X -= projection.X.X * shear;
        projection.Z.X -= projection.X.X * shear * centre.Y / depth;
        return projection.X.IsFinite() && projection.Y.IsFinite()
            && projection.Z.IsFinite() && projection.W.IsFinite();
    }

    public static Vector2I TextureSize(Vector2 size, int resolution)
    {
        if (!size.IsFinite() || size.X <= 0f || size.Y <= 0f)
            size = Vector2.One;
        float scale = resolution / MathF.Max(size.X, size.Y);
        return new Vector2I(Math.Max(16, (int)MathF.Round(size.X * scale)),
            Math.Max(16, (int)MathF.Round(size.Y * scale)));
    }

    public static readonly Rect2 WholeGlass = new(-0.5f, -0.5f, 1f, 1f);
    public static readonly Vector4 WholeTexture = new(0f, 0f, 1f, 1f);

    // Capture only visible glass to preserve texel density near the mirror. Window coordinates are centered glass fractions (-0.5..0.5, +Y up). - xlinka
    // Margin expands each half-size for late head motion; texels provide at least one sample per eye pixel at the most magnified point. False means no visible glass. - xlinka
    public static bool Window(in Transform3D eye, in Projection projection, in Transform3D glass, Vector2 size,
        Vector2 eyePixels, float margin, out Rect2 window, out Vector2 texels)
    {
        window = WholeGlass;
        texels = Vector2.Zero;
        var toView = eye.AffineInverse();
        var axisS = glass.Basis.X * size.X;
        var axisT = glass.Basis.Y * size.Y;
        Span<Vector4> clip = stackalloc Vector4[16];
        Span<Vector2> at = stackalloc Vector2[16];
        Span<Vector4> clipOut = stackalloc Vector4[16];
        Span<Vector2> atOut = stackalloc Vector2[16];
        int count = 4;
        for (int i = 0; i < 4; i++)
        {
            var st = new Vector2(i == 1 || i == 2 ? 0.5f : -0.5f, i >= 2 ? 0.5f : -0.5f);
            clip[i] = Clip(projection, toView, glass.Origin + axisS * st.X + axisT * st.Y);
            at[i] = st;
        }
        float widen = 1f + margin;
        for (int plane = 0; plane < 5 && count >= 3; plane++)
        {
            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                float a = Side(clip[i], plane, widen), b = Side(clip[j], plane, widen);
                if (a >= 0f)
                {
                    clipOut[kept] = clip[i];
                    atOut[kept++] = at[i];
                }
                if ((a >= 0f) != (b >= 0f))
                {
                    float f = a / (a - b);
                    clipOut[kept] = clip[i].Lerp(clip[j], f);
                    atOut[kept++] = at[i].Lerp(at[j], f);
                }
            }
            count = kept;
            clipOut[..kept].CopyTo(clip);
            atOut[..kept].CopyTo(at);
        }
        if (count < 3)
            return false;
        float minS = float.MaxValue, minT = float.MaxValue, maxS = float.MinValue, maxT = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            minS = MathF.Min(minS, at[i].X);
            maxS = MathF.Max(maxS, at[i].X);
            minT = MathF.Min(minT, at[i].Y);
            maxT = MathF.Max(maxT, at[i].Y);
        }
        minS = MathF.Max(minS, -0.5f);
        minT = MathF.Max(minT, -0.5f);
        maxS = MathF.Min(maxS, 0.5f);
        maxT = MathF.Min(maxT, 0.5f);
        if (!(maxS - minS > 1e-4f) || !(maxT - minT > 1e-4f))
            return false;
        window = new Rect2(minS, minT, maxS - minS, maxT - minT);

        // the glass is largest on screen where its nearest, on the edge of whats seen or inside it, so the corners
        // left after clipping plus a grid over the window find it
        var dirS = toView.Basis * axisS;
        var dirT = toView.Basis * axisT;
        float needS = 0f, needT = 0f;
        for (int i = 0; i < count + 25; i++)
        {
            Vector2 st;
            if (i < count)
                st = at[i];
            else
            {
                int g = i - count;
                st = new Vector2(minS + (maxS - minS) * (g % 5) * 0.25f, minT + (maxT - minT) * (g / 5) * 0.25f);
            }
            var c = i < count ? clip[i] : Clip(projection, toView, glass.Origin + axisS * st.X + axisT * st.Y);
            if (i >= count && (Side(c, 0, widen) < 0f || Side(c, 1, widen) < 0f || Side(c, 2, widen) < 0f
                || Side(c, 3, widen) < 0f || Side(c, 4, widen) < 0f))
                continue;
            needS = MathF.Max(needS, PixelStep(projection, c, dirS, eyePixels));
            needT = MathF.Max(needT, PixelStep(projection, c, dirT, eyePixels));
        }
        texels = new Vector2(needS * window.Size.X, needT * window.Size.Y);
        return texels.IsFinite();
    }

    // Estimate whole-glass pixels from the visible region when corners are behind the eye or offscreen; otherwise projected bounds force oversized captures. - xlinka
    // Span is the longer projected side, or -1 for a corner behind the eye. Return zero when no glass is visible. - xlinka
    public static float GlassPixels(in Transform3D eye, in Projection projection, in Transform3D glass, Vector2 size,
        Vector2 eyePixels, float margin, out float span)
    {
        var toView = eye.AffineInverse();
        float widen = 1f + margin;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        bool behind = false, partly = false;
        for (int i = 0; i < 4 && !behind; i++)
        {
            float sx = (i & 1) == 0 ? -0.5f : 0.5f;
            float sy = (i & 2) == 0 ? -0.5f : 0.5f;
            var c = Clip(projection, toView, glass.Origin + glass.Basis.X * (size.X * sx) + glass.Basis.Y * (size.Y * sy));
            float nx = c.X / c.W;
            float ny = c.Y / c.W;
            if (!(c.W > 1e-5f) || !float.IsFinite(nx) || !float.IsFinite(ny))
            {
                behind = true;
                break;
            }
            partly |= MathF.Abs(nx) > widen || MathF.Abs(ny) > widen;
            minX = MathF.Min(minX, nx);
            maxX = MathF.Max(maxX, nx);
            minY = MathF.Min(minY, ny);
            maxY = MathF.Max(maxY, ny);
        }
        span = behind ? -1f : MathF.Max((maxX - minX) * 0.5f * eyePixels.X, (maxY - minY) * 0.5f * eyePixels.Y);
        if (!behind && !partly)
            return span;
        if (!Window(eye, projection, glass, size, eyePixels, margin, out var window, out var texels))
            return 0f;
        var world = new Vector2(size.X * glass.Basis.X.Length(), size.Y * glass.Basis.Y.Length());
        float longest = MathF.Max(world.X, world.Y);
        float seen = MathF.Max(texels.X / window.Size.X * longest / world.X, texels.Y / window.Size.Y * longest / world.Y);
        if (!float.IsFinite(seen))
            return span;
        return behind ? seen : MathF.Min(span, seen);
    }

    private static Vector4 Clip(in Projection projection, in Transform3D toView, Vector3 world)
    {
        var view = toView * world;
        return projection * new Vector4(view.X, view.Y, view.Z, 1f);
    }

    // >= 0 on the kept side, in front of the eye then within the widened left, right, bottom, top edges
    private static float Side(in Vector4 c, int plane, float widen) => plane switch
    {
        0 => c.W - 1e-3f,
        1 => widen * c.W + c.X,
        2 => widen * c.W - c.X,
        3 => widen * c.W + c.Y,
        _ => widen * c.W - c.Y,
    };

    // eye pixels the point at clip position c moves for a whole step along a view-space direction
    private static float PixelStep(in Projection projection, in Vector4 c, Vector3 direction, Vector2 eyePixels)
    {
        var d = projection * new Vector4(direction.X, direction.Y, direction.Z, 0f);
        float w2 = c.W * c.W;
        float dx = (d.X * c.W - c.X * d.W) / w2 * 0.5f * eyePixels.X;
        float dy = (d.Y * c.W - c.Y * d.W) / w2 * 0.5f * eyePixels.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    // the glass narrowed to a window of it, for TryFrame with a size of one
    public static Transform3D SubGlass(in Transform3D glass, Vector2 size, in Rect2 window)
    {
        var centre = window.GetCenter();
        return new Transform3D(
            new Basis(glass.Basis.X * (size.X * window.Size.X), glass.Basis.Y * (size.Y * window.Size.Y), glass.Basis.Z),
            glass.Origin + glass.Basis.X * (size.X * centre.X) + glass.Basis.Y * (size.Y * centre.Y));
    }

    // where a window of the glass sits in the quads UVs, v runs down the glass, offset then size
    public static Vector4 SurfaceWindow(in Rect2 window)
        => new(window.Position.X + 0.5f, 0.5f - window.End.Y, window.Size.X, window.Size.Y);

    // the eyes screen rectangle a set of points spans, NDC +y up, within the view widened by margin. false when
    // theyre all past one edge. with a point behind the eye the shape gets cut at the eye first, a quads four corners
    // or a boxs eight in AABB endpoint order, any other set still gives the whole view
    public static bool ScreenRect(in Transform3D eye, in Projection projection, ReadOnlySpan<Vector3> points,
        float margin, out Rect2 rect)
    {
        rect = new Rect2(-1f, -1f, 2f, 2f);
        var toView = eye.AffineInverse();
        float widen = 1f + margin;
        int behind = 0;
        Span<int> outside = stackalloc int[5];
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var point in points)
        {
            var c = Clip(projection, toView, point);
            for (int plane = 0; plane < 5; plane++)
                if (Side(c, plane, widen) < 0f)
                    outside[plane]++;
            if (!(c.W > 1e-3f))
            {
                behind++;
                continue;
            }
            float x = c.X / c.W, y = c.Y / c.W;
            if (!float.IsFinite(x) || !float.IsFinite(y))
                return true;
            minX = MathF.Min(minX, x);
            maxX = MathF.Max(maxX, x);
            minY = MathF.Min(minY, y);
            maxY = MathF.Max(maxY, y);
        }
        for (int plane = 0; plane < 5; plane++)
            if (outside[plane] == points.Length)
                return false;
        if (behind > 0 && !CutRect(projection, toView, points, widen, ref minX, ref minY, ref maxX, ref maxY))
            return points.Length != 4 && points.Length != 8;
        minX = MathF.Max(minX, -widen);
        minY = MathF.Max(minY, -widen);
        maxX = MathF.Min(maxX, widen);
        maxY = MathF.Min(maxY, widen);
        if (!(maxX - minX > 1e-4f) || !(maxY - minY > 1e-4f))
            return false;
        rect = new Rect2(minX, minY, maxX - minX, maxY - minY);
        return true;
    }

    private static readonly int[] QuadFaces = { 0, 1, 3, 2 };
    private static readonly int[] BoxFaces = { 0, 1, 3, 2, 4, 5, 7, 6, 0, 1, 5, 4, 2, 3, 7, 6, 0, 2, 6, 4, 1, 3, 7, 5 };

    // span of a quads or a boxs faces cut to the widened view in front of the eye. false when nothing is left, or
    // when the points arent a quad or a box and the caller keeps the whole view
    private static bool CutRect(in Projection projection, in Transform3D toView, ReadOnlySpan<Vector3> points, float widen,
        ref float minX, ref float minY, ref float maxX, ref float maxY)
    {
        var faces = points.Length == 4 ? QuadFaces : points.Length == 8 ? BoxFaces : null;
        if (faces == null)
            return false;
        minX = minY = float.MaxValue;
        maxX = maxY = float.MinValue;
        bool any = false;
        Span<Vector4> clip = stackalloc Vector4[16];
        Span<Vector4> next = stackalloc Vector4[16];
        for (int face = 0; face < faces.Length; face += 4)
        {
            int count = 4;
            for (int i = 0; i < 4; i++)
                clip[i] = Clip(projection, toView, points[faces[face + i]]);
            for (int plane = 0; plane < 5 && count >= 3; plane++)
            {
                int kept = 0;
                for (int i = 0; i < count; i++)
                {
                    int j = (i + 1) % count;
                    float a = Side(clip[i], plane, widen), b = Side(clip[j], plane, widen);
                    if (a >= 0f)
                        next[kept++] = clip[i];
                    if ((a >= 0f) != (b >= 0f))
                        next[kept++] = clip[i].Lerp(clip[j], a / (a - b));
                }
                count = kept;
                next[..kept].CopyTo(clip);
            }
            for (int i = 0; i < count && count >= 3; i++)
            {
                float x = clip[i].X / clip[i].W, y = clip[i].Y / clip[i].W;
                if (!float.IsFinite(x) || !float.IsFinite(y))
                    continue;
                minX = MathF.Min(minX, x);
                maxX = MathF.Max(maxX, x);
                minY = MathF.Min(minY, y);
                maxY = MathF.Max(maxY, y);
                any = true;
            }
        }
        return any;
    }

    // narrows a projection to a rectangle of its own view in NDC, which then fills the picture
    public static Projection Crop(Projection p, in Rect2 rect)
    {
        var c = rect.GetCenter();
        var h = rect.Size * 0.5f;
        p.X = CropColumn(p.X, c, h);
        p.Y = CropColumn(p.Y, c, h);
        p.Z = CropColumn(p.Z, c, h);
        p.W = CropColumn(p.W, c, h);
        return p;
    }

    private static Vector4 CropColumn(Vector4 column, Vector2 c, Vector2 h)
        => new((column.X - c.X * column.W) / h.X, (column.Y - c.Y * column.W) / h.Y, column.Z, column.W);

    // where a cropped screen capture sits in the screen uv the material samples, u reversed first for a mirror
    public static Vector4 ScreenWindow(in Rect2 rect, bool reversed)
    {
        var c = rect.GetCenter();
        var h = rect.Size * 0.5f;
        return new Vector4((1f - h.X + (reversed ? -c.X : c.X)) * 0.5f, (1f - h.Y - c.Y) * 0.5f, h.X, h.Y);
    }

    // Quantize capture size with a per-side ceiling, a longest-side floor and an area budget; oversample controls density. - xlinka
    // Grow with spare room and shrink hysteretically, then let Hold account for wasted megapixel-seconds. - xlinka
    public static Vector2I Fit(Vector2 texels, ref CaptureHold hold, double now, int ceiling, float oversample, int step,
        int floor, float grow, float shrink, float budget)
    {
        if (!texels.IsFinite() || texels.X < 1f || texels.Y < 1f)
            texels = new Vector2(floor, floor);
        var need = texels * oversample;
        float longest = MathF.Max(need.X, need.Y);
        if (longest < floor)
            need *= MathF.Min(floor, ceiling) / longest;
        need = new Vector2(MathF.Min(need.X, ceiling), MathF.Min(need.Y, ceiling));
        if (budget > 0f && need.X * need.Y > budget)
            need *= MathF.Sqrt(budget / (need.X * need.Y));
        var plain = hold.Plain;
        if (!(plain.X > 0 && plain.Y > 0 && need.X <= plain.X && need.Y <= plain.Y
            && need.X >= plain.X * shrink && need.Y >= plain.Y * shrink))
        {
            bool growing = need.X > plain.X || need.Y > plain.Y;
            plain = new Vector2I(Snap(need.X, growing ? grow : 1f), Snap(need.Y, growing ? grow : 1f));
            if (growing && budget > 0f && plain.X * (float)plain.Y > budget)
                plain = new Vector2I(Snap(need.X, 1f), Snap(need.Y, 1f));
        }
        return Hold(ref hold, plain, now, budget);

        int Snap(float wanted, float scale)
            => Math.Clamp((int)(MathF.Ceiling(wanted * scale / step) * step), 16, ceiling);
    }

    // whole-glass capture for the pixels its glass spans, GlassPixels or -1 for the ceiling, in the glasss aspect.
    // longer side finer by oversample in whole steps, within the floor and the ceiling, plain size kept till the need
    // falls under shrink of it, then held by Hold
    public static Vector2I FitGlass(float glassPixels, ref CaptureHold hold, double now, Vector2 surfaceSize, int ceiling,
        float oversample, int step, int floor, float shrink)
    {
        int target = glassPixels < 0f
            ? ceiling
            : Math.Min(ceiling, (int)(MathF.Ceiling(glassPixels * oversample / step) * step));
        target = Math.Clamp(target, Math.Min(floor, ceiling), ceiling);
        var plain = hold.Plain;
        int plainLong = Math.Max(plain.X, plain.Y);
        if (!(plainLong > 0 && target < plainLong && target > plainLong * shrink))
            plain = TextureSize(surfaceSize, target);
        return Hold(ref hold, plain, now, 0f);
    }

    // Reallocating capture buffers is costly. Grow immediately, retain the recent peak and shrink only after wasted megapixel-seconds exceed WasteBudget. - xlinka
    private const double WasteBudget = 0.5;
    private const double MinHold = 0.2;
    private const float Worth = 0.85f;
    private const double Back = 1.5;
    // a capture that wasn't drawn for this long starts counting again
    private const double Gap = 0.25;

    public static Vector2I Hold(ref CaptureHold hold, Vector2I plain, double now, float budget)
    {
        hold.Plain = plain;
        hold.High = new Vector2I(Math.Max(hold.High.X, plain.X), Math.Max(hold.High.Y, plain.Y));
        double dt = now - hold.SeenAt;
        if (!(dt <= Gap))
        {
            hold.OverSince = double.NaN;
            dt = 0;
        }
        hold.SeenAt = now;
        var size = hold.Size;
        if (size.X <= 0 || size.Y <= 0)
        {
            hold.ShrunkAt = double.NaN;
            return Change(ref hold, plain);
        }
        if (plain.X > size.X || plain.Y > size.Y)
        {
            var to = plain;
            if (now - hold.ShrunkAt < Back)
                to = new Vector2I(Math.Max(to.X, hold.Before.X), Math.Max(to.Y, hold.Before.Y));
            var grown = new Vector2I(Math.Max(size.X, to.X), Math.Max(size.Y, to.Y));
            if (budget > 0f && grown.X * (float)grown.Y > budget)
                grown = new Vector2I(Math.Max(size.X, plain.X), Math.Max(size.Y, plain.Y));
            if (budget > 0f && grown.X * (float)grown.Y > budget)
                grown = plain;
            return Change(ref hold, grown);
        }
        if (plain.X >= size.X * Worth && plain.Y >= size.Y * Worth)
        {
            hold.OverSince = double.NaN;
            return size;
        }
        if (double.IsNaN(hold.OverSince))
        {
            hold.OverSince = now;
            hold.Peak = plain;
            hold.Waste = 0;
            return size;
        }
        hold.Peak = new Vector2I(Math.Max(hold.Peak.X, plain.X), Math.Max(hold.Peak.Y, plain.Y));
        hold.Waste += (size.X * (double)size.Y - plain.X * (double)plain.Y) / 1e6 * dt;
        if (hold.Waste < WasteBudget || now - hold.OverSince < MinHold)
            return size;
        if (hold.Peak.X >= size.X * Worth && hold.Peak.Y >= size.Y * Worth)
        {
            hold.OverSince = now;
            hold.Peak = plain;
            hold.Waste = 0;
            return size;
        }
        hold.Before = now - hold.ShrunkAt < Back
            ? new Vector2I(Math.Max(hold.Before.X, hold.High.X), Math.Max(hold.Before.Y, hold.High.Y)) : hold.High;
        hold.ShrunkAt = now;
        return Change(ref hold, new Vector2I(Math.Min(size.X, hold.Peak.X), Math.Min(size.Y, hold.Peak.Y)));
    }

    private static Vector2I Change(ref CaptureHold hold, Vector2I size)
    {
        hold.Size = size;
        hold.High = hold.Plain;
        hold.OverSince = double.NaN;
        return size;
    }
}
