// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.UI;

public static class ContextMenuDial
{
    public const float Start = 120f;
    public const float Sweep = 300f;
    // within this of an end the value snaps to the end
    public const float SnapReach = 0.03f;
    // a pointer stopped at an end releases once it's back within this
    public const float ReleaseReach = 0.12f;
    // an idle input takes control back from another after moving this far
    public const float TakeOver = 0.02f;
    // more than this in one step = a swing over the gap
    private const float Jump = 0.5f;

    public static float Clamp01(float value) => float.IsNaN(value) ? 0f : System.Math.Clamp(value, 0f, 1f);

    public static float AngleOf(float value) => AngleOf(value, Start, Sweep);

    public static float AngleOf(float value, float start, float sweep, bool clockwise = true)
        => start + (clockwise ? sweep : -sweep) * Clamp01(value);

    // in the gap, the nearer end
    public static float ValueAt(float angle) => ValueAt(angle, Start, Sweep);

    public static float ValueAt(float angle, float start, float sweep, bool clockwise = true)
    {
        sweep = float.IsFinite(sweep) ? System.Math.Clamp(sweep, 1f, 360f) : Sweep;
        float along = Wrap((angle - start) * (clockwise ? 1f : -1f));
        if (along <= sweep)
            return along / sweep;
        return along - sweep < (360f - sweep) * 0.5f ? 1f : 0f;
    }

    public static float Snap(float value) => Snap(value, SnapReach);

    public static float Snap(float value, float reach)
    {
        value = Clamp01(value);
        reach = float.IsFinite(reach) ? System.Math.Clamp(reach, 0f, 0.25f) : SnapReach;
        if (value <= reach)
            return 0f;
        if (value >= 1f - reach)
            return 1f;
        return value;
    }

    // x right, y up, canvas or stick
    public static float AngleAt(float x, float y) => Wrap(MathF.Atan2(-y, x) * (180f / MathF.PI));

    public static float Wrap(float degrees) => degrees - MathF.Floor(degrees / 360f) * 360f;

    public static string Percent(float value) => $"{MathF.Round(Clamp01(value) * 100f):0}%";

    // counted from a zero somewhere in the range, the longer side of it is a hundred
    public static string Percent(float value, float zero)
    {
        zero = Clamp01(zero);
        if (zero <= 0f)
            return Percent(value);
        float percent = MathF.Round((Clamp01(value) - zero) / MathF.Max(zero, 1f - zero) * 100f);
        // a rounded -0 prints its sign
        return $"{(percent == 0f ? 0f : percent):0}%";
    }

    public sealed class Follower
    {
        private bool _armed;
        private float? _last;
        private float? _stop;
        private bool _owns = true;
        private float _anchor;

        public bool IsArmed => _armed;

        // held at an end after a swing over the gap
        public bool IsStopped => _stop != null;

        // in the middle, armed, no previous angle
        public void Centre()
        {
            _armed = true;
            _last = null;
            _stop = null;
            _owns = true;
        }

        // value to write for this angle, null = leave it
        public float? Point(float angle) => Point(angle, Start, Sweep);

        public float? Point(float angle, float start, float sweep, bool clockwise = true,
            float snapReach = SnapReach, bool stopAtEnds = true)
        {
            if (!_armed)
                return null;
            if (!stopAtEnds)
                _stop = null;
            float raw = ValueAt(angle, start, sweep, clockwise);
            float wanted;
            if (_last is not float last)
            {
                wanted = raw;
                _owns = true;
            }
            else if (_stop is float end)
            {
                if (MathF.Abs(raw - end) <= ReleaseReach)
                {
                    _stop = null;
                    wanted = raw;
                }
                else
                {
                    wanted = end;
                }
            }
            else if (stopAtEnds && MathF.Abs(raw - last) > Jump)
            {
                _stop = last >= 0.5f ? 1f : 0f;
                wanted = _stop.Value;
            }
            else
            {
                wanted = raw;
            }
            _last = raw;
            if (!_owns)
            {
                if (MathF.Abs(raw - _anchor) < TakeOver)
                    return null;
                _owns = true;
            }
            return Snap(wanted, snapReach);
        }

        // another input wrote, this one stays out until it moves a step itself
        public void Yield()
        {
            if (!_owns)
                return;
            _owns = false;
            _anchor = _last ?? 0f;
        }
    }
}
