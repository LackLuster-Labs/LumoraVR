// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;

namespace Lumora.Godot.Hooks;

// distance band a renderer is visible in, metres from the camera. zero on either end = unbounded that way, same as
// the renderer reads it
// a level starting at the camera has Begin 0, the last level of a non-culling group has End 0
public readonly struct LodVisibilityRange : IEquatable<LodVisibilityRange>
{
    public readonly float Begin;
    public readonly float BeginMargin;
    public readonly float End;
    public readonly float EndMargin;
    public readonly bool Fade;

    public LodVisibilityRange(float begin, float beginMargin, float end, float endMargin, bool fade)
    {
        Begin = begin;
        BeginMargin = beginMargin;
        End = end;
        EndMargin = endMargin;
        Fade = fade;
    }

    // visible at every distance, what a renderer that left a LOD group goes back to
    public static readonly LodVisibilityRange Unbounded = default;

    // band from the camera out to distance, 0 = unbounded
    public static LodVisibilityRange To(float distance, float fadeMargin)
    {
        if (distance <= 0f)
            return Unbounded;
        float margin = System.Math.Max(0f, fadeMargin);
        return new LodVisibilityRange(0f, 0f, distance, margin, margin > 0f);
    }

    public static LodVisibilityRange Tightest(in LodVisibilityRange a, in LodVisibilityRange b)
    {
        float begin = a.Begin;
        float beginMargin = a.BeginMargin;
        if (b.Begin > begin)
        {
            begin = b.Begin;
            beginMargin = b.BeginMargin;
        }

        float end = a.End;
        float endMargin = a.EndMargin;
        if (end <= 0f || (b.End > 0f && b.End < end))
        {
            end = b.End;
            endMargin = b.EndMargin;
        }

        return new LodVisibilityRange(begin, beginMargin, end, endMargin, a.Fade || b.Fade);
    }

    public bool Equals(LodVisibilityRange other) =>
        Begin.Equals(other.Begin) && BeginMargin.Equals(other.BeginMargin)
        && End.Equals(other.End) && EndMargin.Equals(other.EndMargin) && Fade == other.Fade;

    public override bool Equals(object? obj) => obj is LodVisibilityRange other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Begin, BeginMargin, End, EndMargin, Fade);

    // share of the distance a hard cut gets as give
    public const float HardCutGive = 0.05f;

    // godot treats the margin as hysteresis when fading is off. a hard cut with no margin flips every frame your head
    // wobbles over the line and in a headset it never stops wobbling so hard cuts always get some -xlinka
    public static float MarginFor(float distance, float margin, bool fade)
        => fade || margin > 0f || !(distance > 0f) ? margin : distance * HardCutGive;

    public void ApplyTo(GeometryInstance3D instance)
    {
        if (instance == null || !GodotObject.IsInstanceValid(instance))
            return;

        instance.VisibilityRangeBegin = Begin;
        instance.VisibilityRangeBeginMargin = MarginFor(Begin, BeginMargin, Fade);
        instance.VisibilityRangeEnd = End;
        instance.VisibilityRangeEndMargin = MarginFor(End, EndMargin, Fade);

        // Self dissolves this instance over its margins, Dependencies fades the CHILDREN of a visibility parent, a
        // different bloody feature to what a LOD group needs
        instance.VisibilityRangeFadeMode = Fade
            ? GeometryInstance3D.VisibilityRangeFadeModeEnum.Self
            : GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
    }
}

public interface ILodRangeTarget
{
    void SetLodVisibilityRange(in LodVisibilityRange range);

    // false = unmeasurable, exempt, keeps drawing
    bool TryGetLargestDimension(out float size)
    {
        size = 0f;
        return false;
    }
}
