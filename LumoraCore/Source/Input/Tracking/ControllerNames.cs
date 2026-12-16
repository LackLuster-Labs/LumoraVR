// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Localization;

namespace Lumora.Core.Input;

public static class ControllerNames
{
    public static string Of(string? profile)
    {
        var (vendor, name) = ControllerLayouts.Split(profile);
        switch (name)
        {
            case "touch_controller": return "Quest Touch";
            case "touch_controller_plus": return "Quest Touch Plus";
            case "touch_controller_pro" or "touch_pro_controller": return "Quest Touch Pro";
            case "index_controller": return "Index";
            case "frame_controller_valve": return "Steam Frame";
            case "pico4_controller" or "pico4s_controller" or "pico4u_controller": return "Pico 4";
            case "pico_neo3_controller": return "Pico Neo 3";
            case "mixed_reality_controller": return "HP Reverb G2";
            case "vive_controller": return "Vive";
            case "vive_cosmos_controller": return "Vive Cosmos";
            case "vive_focus3_controller": return "Vive Focus 3";
            case "odyssey_controller": return "Samsung Odyssey";
            case "motion_controller": return "Windows Mixed Reality";
            case "hand_interaction_ext" or "hand_interaction": return "Settings.Controls.VR.BareHands".AsLocale("Your own hands").Resolve();
            case "" or "simple_controller": return "Settings.Controls.VR.Plain".AsLocale("VR controller").Resolve();
        }
        // an unknown profile still has to read as words
        string words = (name.EndsWith("_controller", StringComparison.Ordinal) ? name[..^"_controller".Length] : name).Replace('_', ' ');
        if (words == "controller")
            words = vendor;
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(words);
    }
}
