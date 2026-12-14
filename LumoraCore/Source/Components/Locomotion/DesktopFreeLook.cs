// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

public sealed class DesktopFreeLook
{
    // the desktop head's own reach round its body, so the avatar's neck is never asked for more
    public const float YawLimit = DesktopHeadSimulation.HeadYawLimit;

    // seconds back to the body, a small turn takes the short end
    private const float ReturnShortest = 0.15f;
    private const float ReturnLongest = 0.35f;

    private bool _latched;
    private bool _waitForUp;
    private float _fromYaw;
    private float _fromPitch;
    private float _returnSeconds;
    private float _returned;

    public bool Engaged { get; private set; }

    // radians on top of the look, yaw positive turns left, pitch positive looks up
    public float Yaw { get; private set; }
    public float Pitch { get; private set; }

    public bool Holds => Engaged || Yaw != 0f || Pitch != 0f;

    // allowed is false in a headset, the free camera or a world out of focus. losing the window, the dash or allowed
    // all end it, and the key has to come up before it starts again so an alt that went down for alt tab never sticks -xlinka
    public void Step(InputInterface? input, bool allowed, bool returns, float dt)
    {
        var action = input?.Actions?.Locomotion.FreeLook;
        bool down = action?.Held == true;
        bool ends = !allowed || input == null || input.IsVRActive || !input.IsWindowFocused || input.IsDashboardOpen;
        if (ends)
        {
            _latched = false;
            _waitForUp = true;
        }
        if (_waitForUp && !down)
            _waitForUp = false;

        bool want = false;
        if (!ends && !_waitForUp)
        {
            if (EngineSettings.FreeLookToggles)
            {
                if (action?.Pressed == true)
                    _latched = !_latched;
                want = _latched;
            }
            else
            {
                _latched = false;
                want = down;
            }
        }

        if (want != Engaged)
        {
            Engaged = want;
            if (!want)
                BeginReturn();
        }

        if (!Engaged && returns && (Yaw != 0f || Pitch != 0f))
            StepReturn(dt);
    }

    // a world out of focus, the key starts over but the turn waits to ease back where it shows
    public void Lapse()
    {
        _latched = false;
        _waitForUp = true;
        if (Engaged)
        {
            Engaged = false;
            BeginReturn();
        }
    }

    // mouse or stick look while engaged, the same units and signs the body's look takes
    public void Turn(float2 look, float bodyPitch, float maxPitch)
    {
        Yaw = System.Math.Clamp(Yaw - look.x, -YawLimit, YawLimit);
        float pitch = System.Math.Clamp(bodyPitch + Pitch - look.y, -maxPitch, maxPitch);
        Pitch = pitch - bodyPitch;
    }

    // the head turned off the body by something else, a third person head coming back to first person, becomes the
    // turn and eases back from there unless the key is still down
    public void Take(float yaw, float pitch)
    {
        Yaw = System.Math.Clamp(DesktopHeadSimulation.Wrap(yaw), -YawLimit, YawLimit);
        Pitch = float.IsFinite(pitch) ? pitch : 0f;
        if (!Engaged)
            BeginReturn();
    }

    // third person has its own head, the turn goes and the mode's blend carries the head across
    public void Drop()
    {
        Yaw = 0f;
        Pitch = 0f;
    }

    private void BeginReturn()
    {
        _fromYaw = Yaw;
        _fromPitch = Pitch;
        _returned = 0f;
        float far = MathF.Max(MathF.Abs(Yaw), MathF.Abs(Pitch)) / YawLimit;
        _returnSeconds = ReturnShortest + (ReturnLongest - ReturnShortest) * System.Math.Clamp(far, 0f, 1f);
    }

    private void StepReturn(float dt)
    {
        _returned += MathF.Max(dt, 0f);
        float t = _returnSeconds > 0f ? _returned / _returnSeconds : 1f;
        if (t >= 1f)
        {
            Yaw = 0f;
            Pitch = 0f;
            return;
        }
        float fade = 1f - DesktopHeadSimulation.SmootherStep(t);
        Yaw = _fromYaw * fade;
        Pitch = _fromPitch * fade;
    }
}
