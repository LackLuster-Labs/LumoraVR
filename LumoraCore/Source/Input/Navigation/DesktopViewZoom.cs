// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;

namespace Lumora.Core.Input;

// zoom key on a screen, narrows the screen camera's lens and look slows by the same amount. the wheel picks how far
// while it is on and nothing else gets the wheel meanwhile. eased in log space so 2x to 4x takes as long as 1x to 2x,
// settles in under a fifth of a second - xlinka
public sealed class DesktopViewZoom
{
    private const float Ease = 0.06f;
    // a notch arrives as a press and a release and the mouse counts both, so this is half a notch and four notches
    // double it - xlinka
    private static readonly float NotchLog = MathF.Log(2f) / 8f;
    private const float SettleLog = 1e-4f;
    // a hitch eases on over the next frames instead of jumping there in one - xlinka
    private const float MaxStep = 0.05f;

    private bool _latched;
    private float _amount = 1f;
    private float _targetLog;
    private float _shownLog;
    private long _advancedAt;

    public bool Engaged { get; private set; }

    public float LookScale => MathF.Exp(-_shownLog);

    // zoomed out past 1x the lens stops short of a flat half sphere, the picture stretches to nothing beyond it - xlinka
    private const float WidestFov = 170f;

    public float Narrow(float fovY) => MathF.Min(Through(fovY, -_shownLog), MathF.Max(fovY, WidestFov));

    // the unzoomed view, for framing that has to ignore the lens - xlinka
    public float Widen(float fovY) => Through(fovY, _shownLog);

    private static float Through(float fovY, float logScale)
    {
        if (logScale == 0f || !(fovY > 0f) || fovY >= 180f)
            return fovY;
        float half = MathF.Tan(fovY * 0.5f * (MathF.PI / 180f)) * MathF.Exp(logScale);
        return 2f * MathF.Atan(half) * (180f / MathF.PI);
    }

    public void Step(InputInterface input)
    {
        var map = input.Actions;
        var camera = map?.Camera;
        if (map == null || camera == null)
            return;

        bool screen = !input.IsVRActive;
        // the dash, a focused panel and a headset end a toggled zoom, a menu or the chat box only holds it back - xlinka
        bool ends = !screen || input.IsDashboardOpen || input.DesktopViewOnPanel;
        bool held = UserInputState.FocusedViewHeld;
        bool toggles = EngineSettings.ViewZoomToggles;
        if (ends || !toggles)
            _latched = false;
        else if (camera.ZoomView.Pressed && !held)
            _latched = !_latched;
        bool want = !ends && !held && (toggles ? _latched : camera.ZoomView.Held);

        bool was = Engaged;
        // every press starts at the Zoom setting, what the wheel did lasts till the zoom ends. keeping it is a setting
        // of its own - xlinka
        if (want && !was)
            _amount = System.Math.Clamp(EngineSettings.ViewZoom, EngineSettings.ViewZoomMin, EngineSettings.ViewZoomMax);
        else if (!want && was && EngineSettings.ViewZoomKeeps && MathF.Abs(_amount - EngineSettings.ViewZoom) > 1e-3f)
            EngineSettings.ViewZoom = _amount;
        Engaged = want;
        map.Claim(camera.ZoomAmount, want);

        // runs after the action pass, so the claim only takes the wheel from the next one. the first frame's notch stays
        // with whoever had it and never does two jobs - xlinka
        if (want && was)
        {
            float notches = camera.ZoomAmount.Value;
            if (notches != 0f && float.IsFinite(notches))
                _amount = System.Math.Clamp(_amount * MathF.Exp(notches * NotchLog), EngineSettings.ViewZoomMin, EngineSettings.ViewZoomMax);
        }

        // a new target starts the ease's clock, the camera may not have landed a frame for a while before it - xlinka
        float target = want ? MathF.Log(_amount) : 0f;
        if (target != _targetLog)
        {
            _targetLog = target;
            _advancedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        if (!screen)
            _shownLog = 0f;
    }

    // from the screen camera as it lands each frame, timed on the wall clock. the input pass and the camera both run
    // when a world frame does, easing on those deltas jumped most of the way in one go - xlinka
    public void Advance()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        float dt = _advancedAt == 0 ? 0f : (float)((now - _advancedAt) / (double)System.Diagnostics.Stopwatch.Frequency);
        _advancedAt = now;
        dt = System.Math.Clamp(dt, 0f, MaxStep);
        float target = _targetLog;
        _shownLog += (target - _shownLog) * (1f - MathF.Exp(-dt / Ease));
        if (MathF.Abs(_shownLog - target) < SettleLog)
            _shownLog = target;
    }
}
