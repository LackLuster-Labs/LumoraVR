// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Touch;

// Runtime maps named haptics to device pulse parameters.
public enum TouchHaptics
{
    None,

    // tick, hover
    Light,

    // bump, contact
    Medium,

    // thump, something committed
    Strong,

    // short sharp snap, a switch throwing over
    Click,
}

public static class Haptics
{
    private static bool _loggedMissingDriver;

    // no-op unless user is local and the side resolves to a headset controller, or on a screen the pad in use
    public static void Pulse(User? user, Chirality hand, TouchHaptics preset)
    {
        if (preset == TouchHaptics.None || user == null || hand == Chirality.None)
            return;

        var world = user.World;
        if (world == null || world.LocalUser != user)
            return;

        Pulse(hand, preset);
    }

    public static void Pulse(Chirality hand, TouchHaptics preset)
    {
        if (preset == TouchHaptics.None)
            return;
        var (amplitude, duration) = Describe(preset);
        Pulse(Engine.Current?.InputInterface, hand, amplitude, duration);
    }

    // amplitude 0..1 for duration seconds on that side, a graph's Haptic Pulse comes through here too. true when
    // something was pulsed
    public static bool Pulse(InputInterface? input, Chirality hand, float amplitude, float duration)
    {
        if (hand == Chirality.None || !(amplitude > 0f) || !(duration > 0f))
            return false;

        // 0 = off in settings. above zero the controller scales every pulse by it, this one too
        if (EngineSettings.HapticsStrength <= 0f)
            return false;

        if (input == null)
            return false;
        if (!input.IsVRActive)
        {
            // on a screen the pad in use drives the desktop hand, so it feels whichever side asked. a pad sat idle
            // while the mouse is in use stays still
            if (input.Actions?.HintDevice == Lumora.Core.Input.Actions.InputDeviceKind.Gamepad && input.Gamepad is { IsConnected: true } pad)
            {
                pad.Pulse(amplitude, duration);
                return true;
            }
            return false;
        }

        var controller = hand == Chirality.Left ? input.LeftController : input.RightController;
        if (controller == null)
        {
            if (!_loggedMissingDriver)
            {
                _loggedMissingDriver = true;
                LumoraLogger.Log("Haptics: VR is active but no controller device is registered on that side; touch feedback is silent.");
            }
            return false;
        }

        // frequency 0 = XR runtime picks. pass a real one and any controller that cant do it goes dead silent
        // and no two fucking controllers agree on whats usable -xlinka
        controller.TriggerHaptic(amplitude, duration, 0f);
        return true;
    }

    // amplitude 0..1, duration in seconds
    public static (float amplitude, float duration) Describe(TouchHaptics preset)
        => preset switch
        {
            TouchHaptics.Light => (0.20f, 0.015f),
            TouchHaptics.Medium => (0.45f, 0.030f),
            TouchHaptics.Strong => (0.85f, 0.060f),
            TouchHaptics.Click => (0.70f, 0.008f),
            _ => (0f, 0f),
        };
}
