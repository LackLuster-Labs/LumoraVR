// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

public sealed class CurveTrackInfo
{
    // node a clip track animates, or the component owning a curve field
    public string Group = "";
    public string Name = "";
    public string[] Channels = System.Array.Empty<string>();

    public bool Editable = true;
    // shown as Euler degrees, held as a quaternion
    public bool Rotation;
    // whole numbers only, an int, a long, a bool as 0 or 1
    public bool Whole;
    // no midpoint, every key holds until the next
    public bool HoldOnly;
    public bool AllowHold = true;
    public bool AllowSmooth = true;
    // shown when Editable is false
    public Lumora.Core.Localization.LocaleText ReadOnlyReason;

    public string Label => string.IsNullOrEmpty(Group) ? Name : $"{Group} · {Name}";
}
