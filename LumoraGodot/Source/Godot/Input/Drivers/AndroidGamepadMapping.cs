// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Source.Godot.Bootstrap;

namespace Lumora.Source.Godot.Input.Drivers;

internal static class AndroidGamepadMapping
{
    // keeps the Godot Android layout because of course its fallback drops Guide and the button only L2 and R2 - xlinka
    private const string Bindings = "leftx:a0,lefty:a1,dpdown:h0.4,rightstick:b8,rightshoulder:b10,rightx:a2,start:b6,righty:a3,dpleft:h0.8,lefttrigger:a4,x:b2,dpup:h0.1,back:b4,leftstick:b7,leftshoulder:b9,y:b3,a:b0,dpright:h0.2,righttrigger:a5,b:b1,dpup:b11,dpdown:b12,dpleft:b13,dpright:b14,guide:b5,misc1:b15,paddle1:b16,platform:Android,";

    private static readonly HashSet<string> OwnedGuids = new(StringComparer.Ordinal);

    internal static void EnsureMapping(int slot)
    {
        if (!AndroidDeviceMode.IsPhone || global::Godot.Input.IsJoyKnown(slot))
            return;
        string guid = global::Godot.Input.GetJoyGuid(slot);
        if (string.IsNullOrWhiteSpace(guid) || guid.Contains(',') || guid.Contains('\r') || guid.Contains('\n') || OwnedGuids.Contains(guid))
            return;

        string name = global::Godot.Input.GetJoyName(slot).Replace(',', ' ').Replace('\r', ' ').Replace('\n', ' ');
        if (string.IsNullOrWhiteSpace(name))
            name = "Android controller";
        global::Godot.Input.AddJoyMapping($"{guid},{name},{Bindings}", true);
        // AddJoyMapping leaves already connected pads marked unknown, dont install it every frame - xlinka
        OwnedGuids.Add(guid);
    }

    internal static float WithDigitalTrigger(int slot, JoyAxis axis, float value)
    {
        if (!AndroidDeviceMode.IsPhone || OwnedGuids.Count == 0 || !OwnedGuids.Contains(global::Godot.Input.GetJoyGuid(slot)))
            return value;

        // both mode triggers send buttons too and a held button must not flatten their analog pressure - xlinka
        if (float.IsFinite(value) && value > 0f)
            return value;
        JoyButton button = axis == JoyAxis.TriggerLeft ? JoyButton.Misc1 : JoyButton.Paddle1;
        return global::Godot.Input.IsJoyButtonPressed(slot, button) ? 1f : 0f;
    }
}
