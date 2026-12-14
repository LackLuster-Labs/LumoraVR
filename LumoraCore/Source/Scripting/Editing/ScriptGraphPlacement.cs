// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

public static class ScriptGraphPlacement
{
    // metres at the opener's scale
    private const float Reach = 4f;
    private const float NearestView = 0.8f;
    private const float FarthestView = 2.2f;
    private const float ViewMargin = 0.15f;
    private const float BelowEyes = 0.1f;
    private const float FloorGap = 0.25f;
    private const float Lift = 0.35f;

    private static readonly float HalfView = 32f * MathF.PI / 180f;
    private static readonly float InFront = MathF.Cos(60f * MathF.PI / 180f);

    public readonly record struct Frame(float3 Position, floatQ Rotation, float Scale)
    {
        public void Apply(Slot slot)
        {
            slot.GlobalPosition = Position;
            slot.GlobalRotation = Rotation;
            slot.GlobalScale = float3.One * Scale;
        }
    }

    public static Frame InFrontOf(UserRoot opener, ShaderGraphBuilder.Bounds block, float2? focus = null)
    {
        float scale = SizeOf(opener);
        var head = opener.HeadPosition;
        var look = Flat(opener.HeadRotation * float3.Backward, float3.Backward);
        float width = MathF.Max(block.Width, 0.3f) * scale;
        float distance = System.Math.Clamp(width * 0.5f / MathF.Tan(HalfView) + ViewMargin * scale, NearestView * scale, FarthestView * scale);
        var aim = focus is float2 point ? new float3(point.x, point.y, 0f) : Middle(block);
        var at = head + look * distance;
        float floor = opener.Slot.GlobalPosition.y;
        at.y = MathF.Max(head.y - BelowEyes * scale, floor + (FloorGap + aim.y - block.Bottom) * scale);
        var rotation = Facing(-look);
        return new Frame(at - rotation * (aim * scale), rotation, scale);
    }

    // a whole block of graphs at once, size in the frame's metres, centred
    public static Frame InFrontOf(UserRoot opener, float width, float height)
        => InFrontOf(opener, new ShaderGraphBuilder.Bounds(-width * 0.5f, width * 0.5f, height * 0.5f, -height * 0.5f));

    public static bool InReach(UserRoot opener, Slot space, ShaderGraphBuilder.Bounds block)
    {
        float scale = space.GlobalScale.x;
        return InReach(opener, space.LocalPointToGlobal(Middle(block)), space.GlobalRotation, scale > 1e-3f ? scale : 1f);
    }

    public static bool InReach(UserRoot opener, float3 centre, floatQ rotation, float scale)
    {
        var head = opener.HeadPosition;
        var to = centre - head;
        if (to.Length > Reach * scale)
            return false;
        var look = Flat(opener.HeadRotation * float3.Backward, float3.Backward);
        if (float3.Dot(Flat(to, look), look) < InFront)
            return false;
        return float3.Dot(Flat(rotation * float3.Forward, -look), Flat(-to, -look)) > 0.25f;
    }

    // use the item's heading only; graphs must stand upright even over tilted or flat objects - xlinka
    public static Frame Above(Slot item, ShaderGraphBuilder.Bounds block, float3? facing = null)
    {
        var at = item.GlobalPosition + new float3(0f, Lift, 0f);
        var turned = item.GlobalRotation;
        var rotation = Facing(Flat(turned * float3.Forward, Flat(turned * float3.Up, float3.Forward)));
        if (facing is float3 point)
        {
            var toward = Flat(point - at, float3.Zero);
            if (toward.LengthSquared > 0.5f)
                rotation = Facing(toward);
        }
        // bottom centre of the block on the point
        var bottom = new float3((block.Left + block.Right) * 0.5f, block.Bottom, 0f);
        return new Frame(at - rotation * bottom, rotation, 1f);
    }

    // yaw that turns the readable front (+Z) toward the direction
    private static floatQ Facing(float3 toward) => floatQ.AxisAngle(float3.Up, MathF.Atan2(toward.x, toward.z));

    private static float3 Middle(ShaderGraphBuilder.Bounds block)
        => new((block.Left + block.Right) * 0.5f, (block.Top + block.Bottom) * 0.5f, 0f);

    private static float3 Flat(float3 v, float3 fallback)
    {
        v.y = 0f;
        return v.LengthSquared > 1e-6f ? v.Normalized : fallback;
    }

    public static float SizeOf(UserRoot opener)
    {
        float scale = opener.GlobalScale;
        return scale > 1e-3f && float.IsFinite(scale) ? scale : 1f;
    }
}
