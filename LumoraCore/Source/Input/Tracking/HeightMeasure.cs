// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Input;

public enum HeightMeasurePhase
{
    Idle,
    Settling,
    Reading,
    Done,
    Refused,
}

public enum HeightRefusal
{
    None,
    NoHeadset,
    SeatedMode,
    NoTracking,
    NoFloor,
    LooksSeated,
    Moved,
}

// measurement previews only and persists nothing until Save - xlinka
public sealed class HeightMeasure
{
    // seconds to look away from the button and straighten up
    public const float SettleSeconds = 1.5f;
    public const float ReadSeconds = 1.5f;
    // max height spread, breathing and balance fit inside, a step, nod or stoop doesn't
    public const float MaxSpread = 0.05f;
    // no chair puts eyes this low, means the headset has no real floor
    public const float LowestEyes = 0.8f;
    // seated eyes reach about here, a standing adult is above it. users actually this short type their height in
    public const float LowestStandingEyes = 1.3f;
    private const int FewestSamples = 3;

    private readonly List<float> _samples = new();
    private float _elapsed;

    public HeightMeasurePhase Phase { get; private set; }
    public HeightRefusal Refusal { get; private set; }
    public float Metres { get; private set; }

    public bool Running => Phase is HeightMeasurePhase.Settling or HeightMeasurePhase.Reading;

    public static float HighestEyes => SettingsCatalog.UserHeight.Max * BodyHeight.EyeShare;

    // VR and standing only, a seated reading would size the avatar to the chair
    public static bool CanOffer(InputInterface? input) => input is { IsVRActive: true } && !EngineSettings.SeatedMode;

    public void Begin(InputInterface? input)
    {
        _samples.Clear();
        _elapsed = 0f;
        Metres = 0f;
        Refusal = HeightRefusal.None;
        Phase = HeightMeasurePhase.Settling;
        Check(input);
    }

    public void Cancel()
    {
        _samples.Clear();
        Refusal = HeightRefusal.None;
        Phase = HeightMeasurePhase.Idle;
    }

    public void Step(float delta, InputInterface? input)
    {
        if (!Running || !Check(input))
            return;
        _elapsed += delta;
        if (Phase == HeightMeasurePhase.Settling)
        {
            if (_elapsed >= SettleSeconds)
            {
                _elapsed = 0f;
                Phase = HeightMeasurePhase.Reading;
            }
            return;
        }

        float y = input!.HeadDevice.Position.Y;
        if (!float.IsFinite(y))
        {
            Refuse(HeightRefusal.NoFloor);
            return;
        }
        _samples.Add(y);
        if (_elapsed >= ReadSeconds && _samples.Count >= FewestSamples)
            Finish();
    }

    private bool Check(InputInterface? input)
    {
        if (input == null || !input.IsVRActive)
            return Refuse(HeightRefusal.NoHeadset);
        if (EngineSettings.SeatedMode)
            return Refuse(HeightRefusal.SeatedMode);
        if (input.HeadDevice is not { IsTracked: true })
            return Refuse(HeightRefusal.NoTracking);
        return true;
    }

    private void Finish()
    {
        _samples.Sort();
        float low = _samples[0];
        float high = _samples[_samples.Count - 1];
        float eyes = _samples[_samples.Count / 2];
        _samples.Clear();
        if (high - low > MaxSpread)
            Refuse(HeightRefusal.Moved);
        else if (eyes < LowestEyes || eyes > HighestEyes)
            Refuse(HeightRefusal.NoFloor);
        else if (eyes < LowestStandingEyes)
            Refuse(HeightRefusal.LooksSeated);
        else
        {
            Metres = BodyHeight.FromEyes(eyes);
            Phase = HeightMeasurePhase.Done;
        }
    }

    private bool Refuse(HeightRefusal why)
    {
        Refusal = why;
        Phase = HeightMeasurePhase.Refused;
        return false;
    }
}
