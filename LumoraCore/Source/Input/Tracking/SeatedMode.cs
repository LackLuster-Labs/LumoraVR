// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

public static class SeatedMode
{
    // metres, below this isn't a seated head and the measurement is refused
    private const float LowestHead = 0.2f;

    public static bool Enabled => EngineSettings.SeatedMode;

    public static bool InHeadset => Engine.Current?.InputInterface?.IsVRActive == true;

    // standing eye height for the calibrated height, same rule as the screen head
    public static float StandingEyeHeight
    {
        get
        {
            float height = Engine.Current?.InputInterface?.UserHeight ?? InputInterface.DEFAULT_USER_HEIGHT;
            return MathF.Max(height - InputInterface.EYE_HEAD_OFFSET, LowestHead);
        }
    }

    // metres. derived each read from the stored measurement and current height, never added to itself
    public static float Lift => EngineSettings.SeatedMode && InHeadset ? LiftFor(EngineSettings.SeatedHeadHeight) : 0f;

    public static float LiftFor(float seatedHead)
        => seatedHead < LowestHead || !float.IsFinite(seatedHead) ? 0f : MathF.Max(StandingEyeHeight - seatedHead, 0f);

    // headset height over the play-space floor, before lift or user scale
    public static bool TryMeasureHead(out float height)
    {
        height = 0f;
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsVRActive)
            return false;
        if (input.GetBodyNode(BodyNode.Head) is { IsTracking: true } head)
            height = head.RawPosition.y;
        else if (input.HeadDevice is { IsTracked: true } device)
            height = device.Position.Y;
        else
            return false;
        return float.IsFinite(height) && height >= LowestHead;
    }

    public static bool SetEnabled(bool on)
    {
        if (!on)
        {
            EngineSettings.SeatedMode = false;
            return true;
        }
        if (!TryMeasureHead(out float head))
            return false;
        EngineSettings.SeatedHeadHeight = head;
        EngineSettings.SeatedMode = true;
        return true;
    }
}
