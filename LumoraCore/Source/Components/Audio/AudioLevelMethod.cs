// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Audio;

// Magnitude = wave amplitude, Change = sample-to-sample delta, leans to the high end and ignores a deep hum
public enum AudioLevelMethod
{
    Magnitude,
    Change,
}
