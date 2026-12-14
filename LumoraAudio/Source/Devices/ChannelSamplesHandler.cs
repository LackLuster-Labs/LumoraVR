// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// every channel of a capture as it came, interleaved, at the device's own rate. channels can be more than eight
public delegate void ChannelSamplesHandler(ReadOnlySpan<float> interleaved, int channels);
