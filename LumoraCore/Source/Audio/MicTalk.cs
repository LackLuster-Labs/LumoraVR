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

    // stopwatch time of the last input pass, written after the state it set, 0 before the first. own audio captured
    // after it waits for a frame that has read a newer one, see EncodedAudioStream.GateAt -xlinka
    private static long _inputAt;

    public static long InputAt => Volatile.Read(ref _inputAt);

    // two usual input passes, 25 to 60 ms, so audio a normal frame captures between its input pass and its send never
    // waits. a stalled pass doesnt count toward it
    private static double _usualPassSeconds = 1.0 / 60;
    private static long _graceTicks = (long)(0.025 * System.Diagnostics.Stopwatch.Frequency);

    public static long SendGraceTicks => Volatile.Read(ref _graceTicks);

    // input pass, right after the map evaluates
    internal static void Step(InputBindingMap? map)
    {
        try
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
        finally
        {
            Stamp();
        }
    }

    private static void Stamp()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        long was = Volatile.Read(ref _inputAt);
        if (was > 0)
        {
            double gap = (now - was) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (gap < 0.1)
            {
                _usualPassSeconds += (gap - _usualPassSeconds) * 0.05;
                double grace = System.Math.Clamp(2 * _usualPassSeconds, 0.025, 0.060);
                Volatile.Write(ref _graceTicks, (long)(grace * System.Diagnostics.Stopwatch.Frequency));
            }
        }
        Volatile.Write(ref _inputAt, now);
    }
}
