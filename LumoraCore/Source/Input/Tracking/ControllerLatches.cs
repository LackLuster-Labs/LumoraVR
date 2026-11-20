// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

// separate press and release thresholds retain state inside the band to suppress analog jitter - xlinka
public struct PressLatch
{
    public bool Held { get; private set; }

    public bool Update(float value, float pressAt, float releaseAt)
    {
        if (Held)
        {
            if (value <= releaseAt)
                Held = false;
        }
        else if (value >= pressAt)
        {
            Held = true;
        }
        return Held;
    }

    public void Reset() => Held = false;
}

public struct MenuChargeLatch
{
    // charge per second held, full at 0.5 s
    public const float ChargeRate = 2f;

    // a release at or below this charge is a tap
    public const float TapLimit = 0.75f;

    public float Charge { get; private set; }

    // each set for exactly one update
    public bool HoldFired { get; private set; }
    public bool TapFired { get; private set; }

    private bool _wasHeld;
    private bool _fired;
    private bool _blockTap;

    public void Update(bool held, float deltaTime, bool otherHandCharging)
    {
        HoldFired = false;
        TapFired = false;

        if (held)
        {
            if (!_fired)
            {
                Charge += deltaTime * ChargeRate;
                if (Charge >= 1f)
                {
                    _fired = true;
                    _blockTap = true;
                    // other hand charging too so this one parks at full instead of firing, the other sees it and
                    // holds back and a two-hand hold pops nothing
                    if (otherHandCharging)
                    {
                        Charge = 1f;
                    }
                    else
                    {
                        HoldFired = true;
                        Charge = 0f;
                    }
                }
            }
        }
        else if (_wasHeld)
        {
            TapFired = !_blockTap && Charge <= TapLimit;
            Charge = 0f;
            _fired = false;
            _blockTap = false;
        }

        _wasHeld = held;
    }

    public void Reset()
    {
        Charge = 0f;
        HoldFired = false;
        TapFired = false;
        _wasHeld = false;
        _fired = false;
        _blockTap = false;
    }
}
