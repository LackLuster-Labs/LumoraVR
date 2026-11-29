// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;

namespace Lumora.Source.Godot.Bootstrap;

// window-UV to eye-UV homography keeps view stabilization in one 2D draw - xlinka
public sealed class EyeMirrorView
{
    // smoothing on the head's rotation that loosens as it speeds up, slow wobble gets smoothed hard and a fast turn lags
    // by about 1 / (2 pi beta) degrees at most
    private const float MinCutoffHz = 0.7f;
    private const float SpeedCutoffHz = 2.5f;
    private const float BetaPerDegree = 0.05f;
    // the crop still fits with the view this far off the head in any direction and this far rolled, room for the
    // smoothing to lag and the horizon to level. past that the eye's edge drags the view along
    private const float HeadroomDegrees = 2.5f;
    private const float RollRoomDegrees = 6f;
    // the old spectator camera's vertical fov, the crop never goes wider than that
    private const float MaxVerticalFovDegrees = 75f;
    private const float MinVerticalFovDegrees = 20f;
    // crop corners stay this far inside the eye in ndc, the corner cut keeps them off the lens mask's undrawn corners
    private const float EdgeLimit = 0.94f;
    private const float CornerLimit = 1.5f;
    // the left eye's frustum is lopsided, wider outward. the view turns to its middle, never more than this off the head
    private const float MaxLeanDegrees = 10f;
    // a jump this big is a recentre or a snap, not a head movement, the view goes straight there
    private const float ResetDegrees = 60f;

    private Quaternion _smoothed = Quaternion.Identity;
    private Quaternion _lastTarget = Quaternion.Identity;
    private float _speed;
    private bool _primed;
    private Projection _cropEye;
    private Basis _cropOffset;
    private float _cropAspect;
    private float _cropTan;

    public float VerticalFovDegrees { get; private set; }
    public float HorizontalFovDegrees { get; private set; }

    public void Reset()
    {
        _primed = false;
        _speed = 0f;
    }

    // head = the head's rotation in tracking space, eyeOffset = the left eye's offset from the head, eye = the left eye's
    // projection, both exactly as the renderer gets them this frame. aspect = width over height of the window
    public bool Update(Basis head, Basis eyeOffset, Projection eye, float aspect, double dt, out Basis warp)
    {
        warp = default;
        if (!Usable(eye) || !(aspect > 0.05f && aspect < 20f) || !head.IsFinite() || !eyeOffset.IsFinite())
            return false;

        Basis headRot = head.Orthonormalized();
        Basis eyeRot = (headRot * eyeOffset.Orthonormalized()).Orthonormalized();
        Basis toEye = eyeRot.Transposed();

        Basis lean = Lean(eye, eyeOffset.Orthonormalized());
        Basis nominal = (headRot * lean).Orthonormalized();

        // the crop's size hangs off the eye, its offset and the window, not the head, so its only searched on a change
        if (eye != _cropEye || eyeOffset != _cropOffset || aspect != _cropAspect)
        {
            _cropEye = eye;
            _cropOffset = eyeOffset;
            _cropAspect = aspect;
            _cropTan = CropTan(eye, toEye * nominal, aspect);
            VerticalFovDegrees = Mathf.RadToDeg(2f * MathF.Atan(_cropTan));
            HorizontalFovDegrees = Mathf.RadToDeg(2f * MathF.Atan(_cropTan * aspect));
        }
        float tv = _cropTan;
        if (tv <= 0f)
            return false;

        Quaternion target = new Quaternion((Level(headRot) * lean).Orthonormalized()).Normalized();
        Step(target, dt);

        // the smoothed view never leaves the eye, it gets pulled toward the head until it fits
        float th = tv * aspect;
        Basis view = new Basis(_smoothed);
        if (!Fits(eye, toEye * view, th, tv))
        {
            Quaternion from = _smoothed, to = new Quaternion(nominal).Normalized();
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 14; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Fits(eye, toEye * new Basis(from.Slerp(to, mid)), th, tv))
                    hi = mid;
                else
                    lo = mid;
            }
            _smoothed = from.Slerp(to, hi).Normalized();
            view = new Basis(_smoothed);
        }

        warp = Warp(eye, toEye * view, th, tv);
        return warp.IsFinite();
    }

    private void Step(Quaternion target, double dt)
    {
        float seconds = (float)Math.Clamp(dt, 0.0, 0.1);
        if (!_primed || seconds <= 0f || Mathf.RadToDeg(_smoothed.AngleTo(target)) > ResetDegrees)
        {
            _smoothed = target;
            _lastTarget = target;
            _speed = 0f;
            _primed = true;
            return;
        }

        float rawSpeed = Mathf.RadToDeg(_lastTarget.AngleTo(target)) / seconds;
        _speed += (rawSpeed - _speed) * Alpha(SpeedCutoffHz, seconds);
        float cutoff = MinCutoffHz + BetaPerDegree * _speed;
        _smoothed = _smoothed.Slerp(target, Alpha(cutoff, seconds)).Normalized();
        _lastTarget = target;
    }

    private static float Alpha(float cutoffHz, float seconds) => 1f - MathF.Exp(-2f * MathF.PI * cutoffHz * seconds);

    // turn from the head to the angular middle of the eye's frustum as seen from the head, a canted display's eye is
    // turned already. capped
    private static Basis Lean(Projection eye, Basis offsetRot)
    {
        float yawMid = (MathF.Atan((eye.Z.X - 1f) / eye.X.X) + MathF.Atan((eye.Z.X + 1f) / eye.X.X)) * 0.5f;
        float pitchMid = (MathF.Atan((eye.Z.Y - 1f) / eye.Y.Y) + MathF.Atan((eye.Z.Y + 1f) / eye.Y.Y)) * 0.5f;
        Vector3 d = offsetRot * (new Basis(Vector3.Up, -yawMid) * new Basis(Vector3.Right, pitchMid) * Vector3.Forward);
        float cap = Mathf.DegToRad(MaxLeanDegrees);
        float yaw = Math.Clamp(MathF.Atan2(-d.X, -d.Z), -cap, cap);
        float pitch = Math.Clamp(MathF.Atan2(d.Y, MathF.Sqrt(d.X * d.X + d.Z * d.Z)), -cap, cap);
        return new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
    }

    // tan of half the crop's height. as tall as fits with the view held on the head and also turned the headroom off it
    // every way, inside the old spectator's 75 degrees. a tiny eye that cant take that gets what fits at all
    private static float CropTan(Projection eye, Basis toEyeAtHead, float aspect)
    {
        float room = Mathf.DegToRad(HeadroomDegrees), roll = Mathf.DegToRad(RollRoomDegrees);
        Basis[] turned =
        {
            toEyeAtHead,
            toEyeAtHead * new Basis(Vector3.Up, room),
            toEyeAtHead * new Basis(Vector3.Up, -room),
            toEyeAtHead * new Basis(Vector3.Right, room),
            toEyeAtHead * new Basis(Vector3.Right, -room),
            toEyeAtHead * new Basis(Vector3.Back, roll),
            toEyeAtHead * new Basis(Vector3.Back, -roll),
        };
        float most = MathF.Tan(Mathf.DegToRad(MaxVerticalFovDegrees) * 0.5f);
        float least = MathF.Tan(Mathf.DegToRad(MinVerticalFovDegrees) * 0.5f);
        float tv = Largest(eye, turned, aspect, most);
        if (tv >= least)
            return tv;
        return Largest(eye, new[] { toEyeAtHead }, aspect, most);
    }

    private static float Largest(Projection eye, Basis[] toEyes, float aspect, float most)
    {
        bool All(float tv)
        {
            foreach (var toEye in toEyes)
                if (!Fits(eye, toEye, tv * aspect, tv))
                    return false;
            return true;
        }

        if (!All(0.005f))
            return 0f;
        if (All(most))
            return most;
        float lo = 0.005f, hi = most;
        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (All(mid))
                lo = mid;
            else
                hi = mid;
        }
        return lo;
    }

    // roll taken out against the tracking space's up. fades off looking near straight up or down, where level means
    // nothing, and when the head is rolled so far a level crop couldn't fit anyway
    private static Basis Level(Basis headRot)
    {
        Vector3 forward = -headRot.Z;
        float upness = MathF.Abs(forward.Y);
        if (upness > 0.97f)
            return headRot;
        Basis level = Basis.LookingAt(forward, Vector3.Up);
        float roll = MathF.Acos(Math.Clamp(level.X.Dot(headRot.X), -1f, 1f));
        float weight = (1f - Mathf.SmoothStep(0.85f, 0.97f, upness)) * (1f - Mathf.SmoothStep(Mathf.DegToRad(25f), Mathf.DegToRad(50f), roll));
        if (weight <= 0f)
            return headRot;
        var from = new Quaternion(headRot).Normalized();
        var to = new Quaternion(level.Orthonormalized()).Normalized();
        return new Basis(from.Slerp(to, weight));
    }

    private static bool Usable(Projection p)
    {
        for (int c = 0; c < 4; c++)
        {
            Vector4 col = c switch { 0 => p.X, 1 => p.Y, 2 => p.Z, _ => p.W };
            if (!float.IsFinite(col.X) || !float.IsFinite(col.Y) || !float.IsFinite(col.Z) || !float.IsFinite(col.W))
                return false;
        }
        return p.X.X > 1e-4f && p.Y.Y > 1e-4f;
    }

    // the crop's four corners inside the eye. straight edges stay straight through a projection and the allowed area is
    // convex, so the corners are enough
    public static bool Fits(Projection eye, Basis toEye, float th, float tv)
    {
        for (int i = 0; i < 4; i++)
        {
            float sx = (i & 1) == 0 ? -1f : 1f;
            float sy = (i & 2) == 0 ? -1f : 1f;
            if (!EyeNdc(eye, toEye * new Vector3(sx * th, sy * tv, -1f), out Vector2 ndc))
                return false;
            float ax = MathF.Abs(ndc.X), ay = MathF.Abs(ndc.Y);
            if (ax > EdgeLimit || ay > EdgeLimit || ax + ay > CornerLimit)
                return false;
        }
        return true;
    }

    public static bool EyeNdc(Projection eye, Vector3 d, out Vector2 ndc)
    {
        float x = eye.X.X * d.X + eye.Y.X * d.Y + eye.Z.X * d.Z;
        float y = eye.X.Y * d.X + eye.Y.Y * d.Y + eye.Z.Y * d.Z;
        float w = eye.X.W * d.X + eye.Y.W * d.Y + eye.Z.W * d.Z;
        if (!(w > 1e-6f))
        {
            ndc = default;
            return false;
        }
        ndc = new Vector2(x / w, y / w);
        return true;
    }

    // window uv (0..1, y down) to the view's ray, into the eye, through the eye's projection to eye uv (y down). row i of
    // the result dotted with (u, v, 1), divided by the third, which is how the engine reads it
    public static Basis Warp(Projection eye, Basis toEye, float th, float tv)
    {
        var cx = new Vector3(eye.X.X, eye.Y.X, eye.Z.X);
        var cy = new Vector3(eye.X.Y, eye.Y.Y, eye.Z.Y);
        var cw = new Vector3(eye.X.W, eye.Y.W, eye.Z.W);
        Basis project = Rows((cx + cw) * 0.5f, (cw - cy) * 0.5f, cw);
        Basis fromWindow = Rows(new Vector3(2f * th, 0f, -th), new Vector3(0f, -2f * tv, tv), new Vector3(0f, 0f, -1f));
        return project * toEye * fromWindow;
    }

    private static Basis Rows(Vector3 r0, Vector3 r1, Vector3 r2)
    {
        Basis b = default;
        b.Row0 = r0;
        b.Row1 = r1;
        b.Row2 = r2;
        return b;
    }
}
