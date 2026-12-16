// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input.Worn;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the odd order of Trackers keeps neighbours in the list on colours far apart
internal static class WornColours
{
    private static readonly int[] Trackers = { 3, 1, 0, 11, 7, 4, 9, 2 };

    public static readonly color IdleDot = BigPaint.Mix(DashTheme.Panel, color.White, 0.14f);
    public static readonly color IdleMark = DashTheme.TextDim;

    public static color Of(WornDevice device) => device.Kind switch
    {
        WornKind.Headset => ActionColour.Of(ActionColour.Settings),
        WornKind.LeftController or WornKind.RightController => ActionColour.Of(6),
        _ => ActionColour.Of(Trackers[(System.Math.Max(device.Number, 1) - 1) % Trackers.Length]),
    };
}
