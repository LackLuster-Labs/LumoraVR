// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// inverse walks one level at a time so a skewed chain comes back exact
// a zero scale axis divides as one like the slot setters do, finite result, not identity or infinity -xlinka
internal static class ScriptSpaces
{
    public static Slot? Space(ScriptContext ctx, Slot? slot) => ScriptReads.Visible(ctx, slot) ? slot : null;

    // both spaces must be valid. no wire is world space
    // a wire that reads null lost its space and a world-space answer would pass as one in it, so fail
    public static bool Stand(ScriptContext ctx, Slot? from, Slot? to)
        => (from == null ? 1 : 0) + (to == null ? 1 : 0) == ctx.UnwiredInputs
            && (from == null || ScriptReads.Visible(ctx, from)) && (to == null || ScriptReads.Visible(ctx, to));

    public static float4x4 ToWorld(Slot? space) => space?.LocalToWorld ?? float4x4.Identity;

    // uses the slots cached inverse unless an ancestor is flattened or nearly, then undo each level in turn and leave
    // the flattened axis
    // the walk costs an inverse and three products a level on every conversion
    public static float4x4 FromWorld(Slot? space)
    {
        if (space == null)
            return float4x4.Identity;
        if (Unflattened(space.GlobalScale))
            return space.WorldToLocal;
        var matrix = float4x4.Identity;
        for (var level = space; level != null; level = level.Parent)
            matrix = matrix * Undo(level);
        return matrix;
    }

    private static bool Unflattened(float3 scale)
    {
        float x = System.MathF.Abs(scale.x), y = System.MathF.Abs(scale.y), z = System.MathF.Abs(scale.z);
        float least = System.MathF.Min(x, System.MathF.Min(y, z));
        float most = System.MathF.Max(x, System.MathF.Max(y, z));
        return float.IsFinite(most) && least > 1e-12f && least >= most * 1e-4f;
    }

    public static float4x4 Between(Slot? from, Slot? to) => FromWorld(to) * ToWorld(from);

    public static float3 Point(Slot? from, Slot? to, float3 point)
        => ReferenceEquals(from, to) ? point : Between(from, to).MultiplyPoint(point);

    public static float3 Vector(Slot? from, Slot? to, float3 vector)
        => ReferenceEquals(from, to) ? vector : Between(from, to).MultiplyVector(vector);

    // direction converted between spaces, length kept. where a flattened slot loses it the rotations alone carry it
    // non-finite direction comes back zero
    public static float3 Direction(Slot? from, Slot? to, float3 direction)
    {
        float length = direction.Length;
        if (!(length > 0f) || !float.IsFinite(length))
            return float3.Zero;
        if (ReferenceEquals(from, to))
            return direction;
        var carried = Between(from, to).MultiplyVector(direction);
        float reach = carried.Length;
        if (reach > 1e-20f && float.IsFinite(reach))
            return carried * (length / reach);
        return Rotation(from, to, floatQ.Identity) * direction;
    }

    public static floatQ Rotation(Slot? from, Slot? to, floatQ rotation)
    {
        if (ReferenceEquals(from, to))
            return rotation;
        var world = from == null ? rotation : from.GlobalRotation * rotation;
        return to == null ? world : to.GlobalRotation.Inverse * world;
    }

    // per axis, rotation ignored, a slots scale is its own times every parents
    public static float3 Scale(Slot? from, Slot? to, float3 scale)
    {
        if (ReferenceEquals(from, to))
            return scale;
        var world = from == null ? scale : scale * from.GlobalScale;
        if (to == null)
            return world;
        var by = to.GlobalScale;
        return new float3(Divide(world.x, by.x), Divide(world.y, by.y), Divide(world.z, by.z));
    }

    // box around the eight transformed corners, exact. empty stays empty
    public static BoundingBox Bounds(Slot? from, Slot? to, BoundingBox bounds)
        => ReferenceEquals(from, to) ? bounds : bounds.Transformed(Between(from, to));

    public static float3 Axis(SlotAxis axis) => axis switch
    {
        SlotAxis.Backward => float3.Backward,
        SlotAxis.Up => float3.Up,
        SlotAxis.Down => float3.Down,
        SlotAxis.Left => float3.Left,
        SlotAxis.Right => float3.Right,
        _ => float3.Forward,
    };

    // world rotation pointing the slots axis along a unit direction, keeping a second axis as close to current as it
    // can
    // thats up for forward/back, forward for the rest. if it lies along the direction the third axis is kept instead
    public static floatQ Aimed(floatQ current, SlotAxis axis, float3 direction)
    {
        var aimed = Axis(axis);
        var held = axis is SlotAxis.Forward or SlotAxis.Backward ? float3.Up : float3.Forward;
        var third = float3.Cross(aimed, held);
        var heldTo = Across(current * held, direction);
        if (heldTo.LengthSquared < 1e-12f)
            heldTo = float3.Cross(Across(current * third, direction), direction);
        if (heldTo.LengthSquared < 1e-12f)
            heldTo = Across(System.MathF.Abs(direction.y) < 0.9f ? float3.Up : float3.Forward, direction);
        var thirdTo = float3.Cross(direction, heldTo);
        var forward = float3.Dot(float3.Forward, aimed) * direction + float3.Dot(float3.Forward, held) * heldTo
            + float3.Dot(float3.Forward, third) * thirdTo;
        var up = float3.Dot(float3.Up, aimed) * direction + float3.Dot(float3.Up, held) * heldTo
            + float3.Dot(float3.Up, third) * thirdTo;
        return floatQ.LookRotation(forward, up).Inverse;
    }

    // component of value perpendicular to a unit direction, normalized. zero when there is none
    private static float3 Across(float3 value, float3 direction)
    {
        var across = value - float3.Dot(value, direction) * direction;
        float length = across.Length;
        return length > 1e-6f ? across / length : float3.Zero;
    }

    // inverse of one level's local position, rotation and scale
    private static float4x4 Undo(Slot level)
    {
        var scale = level.LocalScale.Value;
        var shrink = new float3(Divide(1f, scale.x), Divide(1f, scale.y), Divide(1f, scale.z));
        return float4x4.Scale(shrink) * float4x4.Rotate(level.LocalRotation.Value).Inverse * float4x4.Translate(-level.LocalPosition.Value);
    }

    private static float Divide(float value, float by) => by == 0f ? value : value / by;
}
