// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Lumora.Core.Math;

namespace Lumora.Audio;

// what a source gave this block, for every output reading it
internal sealed class SharedPull
{
    public bool Pulled;
    public bool Wide;
    public StereoSample[] Stereo = Array.Empty<StereoSample>();
    public WideSample[] WideFrames = Array.Empty<WideSample>();
}
