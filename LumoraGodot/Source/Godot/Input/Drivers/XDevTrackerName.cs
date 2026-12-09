// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;

namespace Lumora.Source.Godot.Input.Drivers;

// trackers a runtime lists as its own devices come with a name and no role, so the name is all there is to go on.
// SlimeVR through SolarXR names them after the body part ("Computed left knee"), most others carry no part at all and
// stay None for the calibrator to place by distance. the role is a tie-break there, never a mapping - xlinka
public static class XDevTrackerName
{
    public const string Prefix = "/user/xdev/";

    public static bool IsXDev(string trackerName) => trackerName.StartsWith(Prefix, StringComparison.Ordinal);

    // the headset already owns the head, a tracker standing in for it would only fight it
    public static bool IsHead(string? deviceName) => Words(deviceName).Contains(" head ", StringComparison.Ordinal);

    public static TrackerRole Role(string? deviceName)
    {
        string text = Words(deviceName);
        bool left = text.Contains(" left ", StringComparison.Ordinal);
        bool right = text.Contains(" right ", StringComparison.Ordinal);
        if (left == right)
        {
            if (Has(text, " hip ", " hips ", " waist ", " pelvis "))
                return TrackerRole.Waist;
            if (Has(text, " chest ", " upper chest "))
                return TrackerRole.Chest;
            return TrackerRole.None;
        }
        if (Has(text, " foot ", " feet "))
            return left ? TrackerRole.LeftFoot : TrackerRole.RightFoot;
        if (Has(text, " ankle "))
            return left ? TrackerRole.LeftAnkle : TrackerRole.RightAnkle;
        if (Has(text, " knee ", " upper leg ", " lower leg ", " thigh ", " shin "))
            return left ? TrackerRole.LeftKnee : TrackerRole.RightKnee;
        if (Has(text, " elbow ", " upper arm ", " lower arm ", " forearm "))
            return left ? TrackerRole.LeftElbow : TrackerRole.RightElbow;
        if (Has(text, " hand ", " wrist "))
            return left ? TrackerRole.LeftWrist : TrackerRole.RightWrist;
        if (Has(text, " shoulder "))
            return left ? TrackerRole.LeftShoulder : TrackerRole.RightShoulder;
        return TrackerRole.None;
    }

    // lower case words with a space either side, so "LEFT_UPPER_LEG" and "Computed left knee" read the same way
    private static string Words(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return " ";
        Span<char> buffer = name.Length <= 256 ? stackalloc char[name.Length + 2] : new char[name.Length + 2];
        buffer[0] = ' ';
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            buffer[i + 1] = char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ';
        }
        buffer[^1] = ' ';
        return new string(buffer);
    }

    private static bool Has(string text, params string[] words)
    {
        foreach (var word in words)
        {
            if (text.Contains(word, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
