// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// transform tracker deltas through each worlds own scaled tracking frame - xlinka
// focused world uses the headset origin, overlay uses its rig frame, right-side pose offsets cancel - xlinka
internal static class ViewFrameMath
{
    // the origin node at the users size, what the headset draws the eyes in
    public static Transform3D Scaled(in Transform3D place, float scale)
    {
        if (!float.IsFinite(scale) || scale <= 1e-5f)
            scale = 1f;
        return new Transform3D(place.Basis * Basis.FromScale(new Vector3(scale, scale, scale)), place.Origin);
    }

    // a slot drawn at frame x raw, raw being the rigid pose its driver read, gives the frame back. false when the slot
    // pose cant be one, a collapsed or skewed basis
    public static bool TryOwnFrame(in Transform3D drawnSlot, in Transform3D raw, out Transform3D frame)
    {
        frame = drawnSlot * raw.AffineInverse();
        var b = frame.Basis;
        float x = b.Column0.Length(), y = b.Column1.Length(), z = b.Column2.Length();
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || !float.IsFinite(frame.Origin.LengthSquared()) || x < 1e-5f)
            return false;
        // a uniform size, the frame of a tracker is never squashed
        return System.MathF.Abs(y - x) <= 1e-3f * x && System.MathF.Abs(z - x) <= 1e-3f * x;
    }

    // world space move of everything the tracker carries, from the pose the world frame used to the latest one
    public static Transform3D Move(in Transform3D frame, in Transform3D used, in Transform3D latest)
        => frame * (latest * used.AffineInverse()) * frame.AffineInverse();

    public static Transform3D Rigid(in Quaternion rotation, in Vector3 position)
        => new(new Basis(rotation.Normalized()), position);
}
