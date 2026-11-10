// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input.Actions;

namespace Lumora.Core.Audio;

// push-to-talk gates the voice stream without closing a mic shared by other readers
// mute controls device closure; reopening on each press clips speech onset - xlinka
public static class MicTalk
{
    private static volatile bool _held;

    public static bool Held => _held;

    // false only in push to talk with the talk control up
    public static bool Sending => EngineSettings.MicMode != MicMode.PushToTalk || _held;

    // input pass, right after the map evaluates
    internal static void Step(InputBindingMap? map)
    {
        if (map == null)
        {
            _held = false;
            return;
        }
        var voice = map.Voice;
        _held = voice.Talk.Held;
        if (voice.ToggleMute.Pressed)
            EngineSettings.MicrophoneMuted = !EngineSettings.MicrophoneMuted;
    }
}
