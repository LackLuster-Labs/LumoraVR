// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

// latch ordinary press near half travel with narrow hysteresis
// deep uses the physical click or a high-travel latch so a resting held trigger can squeeze again
// arm a fresh deep edge only after easing off deep or settling; ordinary press must stay held across the update - xlinka
public struct TriggerLatch
{
    public const float PressAt = 0.5f;
    public const float ReleaseAt = 0.42f;
    public const float DeepPressAt = 0.9f;
    public const float DeepReleaseAt = 0.75f;

    // within RestBand of where it settled for RestSeconds = a rest, arms the next deep squeeze
    // any shorter and a squeeze that pauses on the way in fires twice
    public const float RestBand = 0.05f;
    public const float RestSeconds = 0.4f;

    // a hitch counts as one normal frame toward the rest, so a stall right after a press that opened something heavy
    // cant read as a finger holding still
    private const float RestStepLimit = 0.05f;

    public bool Held { get; private set; }
    public bool Deep { get; private set; }

    // true for exactly one update
    public bool DeepPressed { get; private set; }
    public bool DeepReleased { get; private set; }

    private PressLatch _press;
    private PressLatch _deepByValue;
    private bool _armed;
    private float _restValue;
    private float _restSeconds;

    // useClick reads deep off the click, not the value. hasDeep is off for a pinch, no second level
    public void Update(float value, bool click, bool useClick, bool hasDeep, float deltaTime)
    {
        DeepPressed = false;
        DeepReleased = false;

        bool wasHeld = Held;
        bool wasDeep = Deep;
        Held = _press.Update(value, PressAt, ReleaseAt);
        bool deepByValue = _deepByValue.Update(value, DeepPressAt, DeepReleaseAt);
        Deep = Held && hasDeep && (useClick ? click : deepByValue);

        // no deep on a released trigger or a pinch, and the press edge keeps its squeeze however deep it went
        if (!Held || !wasHeld || !hasDeep)
        {
            _armed = false;
            _restValue = value;
            _restSeconds = 0f;
            return;
        }

        if (Deep && !wasDeep)
        {
            DeepPressed = _armed;
            _armed = false;
        }
        else if (!Deep && wasDeep)
        {
            DeepReleased = true;
            _armed = true;
        }

        if (Deep || MathF.Abs(value - _restValue) > RestBand)
        {
            _restValue = value;
            _restSeconds = 0f;
            return;
        }

        _restSeconds += MathF.Min(deltaTime, RestStepLimit);
        if (_restSeconds >= RestSeconds)
            _armed = true;
    }

    public void Reset()
    {
        _press.Reset();
        _deepByValue.Reset();
        Held = false;
        Deep = false;
        DeepPressed = false;
        DeepReleased = false;
        _armed = false;
        _restValue = 0f;
        _restSeconds = 0f;
    }
}
