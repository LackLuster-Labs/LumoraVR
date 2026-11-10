// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;

namespace Lumora.Audio;

// held inline so a whole EQ stays one plain value, no array behind it
[InlineArray(EqualizerSettings.MaxBands)]
public struct EqualizerBands
{
    private EqualizerBandSettings _band;
}
