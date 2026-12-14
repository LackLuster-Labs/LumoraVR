// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Audio;

public enum AudioInputType
{
    Unknown,

    // real mic or line input
    Capture,

    Loopback,

    VirtualCable,
}

public static class AudioInputTypes
{
    public static AudioInputType Classify(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return AudioInputType.Unknown;

        string lower = name!.ToLowerInvariant();

        if (lower.Contains("cable output") || lower.Contains("vb-audio") || lower.Contains("vb-cable")
            || lower.Contains("voicemeeter") || lower.Contains("virtual cable")
            || lower.Contains("blackhole") || lower.Contains("soundflower")
            || lower.Contains("loopback audio"))
            return AudioInputType.VirtualCable;

        // system capture of its own output
        if (lower.StartsWith("monitor of ") || lower.Contains("(monitor)")
            || lower.Contains("stereo mix") || lower.Contains("stereomix")
            || lower.Contains("what u hear") || lower.Contains("what you hear")
            || lower.Contains("loopback") || lower.Contains("wave out mix"))
            return AudioInputType.Loopback;

        if (lower.Contains("microphone") || lower.Contains("mic ") || lower.EndsWith(" mic")
            || lower.Contains("headset") || lower.Contains("line in") || lower.Contains("capture")
            || lower.Contains("webcam") || lower.Contains("array"))
            return AudioInputType.Capture;

        return AudioInputType.Unknown;
    }

    // true for anything carrying what the machine plays
    public static bool IsLoopback(AudioInputType type)
        => type == AudioInputType.Loopback || type == AudioInputType.VirtualCable;

    public static string Describe(AudioInputType type) => type switch
    {
        AudioInputType.Capture => "Microphone",
        AudioInputType.Loopback => "System audio",
        AudioInputType.VirtualCable => "Virtual cable",
        _ => "Device",
    };

    public static int StreamOrder(AudioInputType type) => type switch
    {
        AudioInputType.Loopback => 0,
        AudioInputType.VirtualCable => 1,
        AudioInputType.Capture => 2,
        _ => 3,
    };

    // for a mic picker it's the other way round
    public static int CaptureOrder(AudioInputType type) => type switch
    {
        AudioInputType.Capture => 0,
        AudioInputType.Unknown => 1,
        AudioInputType.VirtualCable => 2,
        _ => 3,
    };
}
