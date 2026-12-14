// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Audio;

// push to talk gates the voice stream without closing a mic other readers share
// mute is what closes the device, reopening it on every press clips the start of speech - xlinka
public static class MicTalk
{
    private static volatile bool _held;
    private static int _keyFlips;

    public static bool Held => _held;

    // false only in push to talk with the talk control up
    public static bool Sending => EngineSettings.MicMode != MicMode.PushToTalk || _held;

    // how many times the mute key has flipped the mic, the cue plays when this moves. buttons on the dash show
    // their own state so they leave it alone -xlinka
    public static int KeyFlips => Volatile.Read(ref _keyFlips);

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
        {
            EngineSettings.MicrophoneMuted = !EngineSettings.MicrophoneMuted;
            Interlocked.Increment(ref _keyFlips);
        }
    }
}
