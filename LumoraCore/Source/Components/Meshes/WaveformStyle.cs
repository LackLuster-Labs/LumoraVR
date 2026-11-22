// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Audio;
using Lumora.Core.Components.Audio;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

public enum WaveformStyle
{
    // signal over time, oscilloscope style
    Waveform,

    // left against right, mono draws a line, out of phase stereo a circle, anything else a shape in between
    Stereo,

    // energy per band, low frequencies on the left
    Spectrum,
}
