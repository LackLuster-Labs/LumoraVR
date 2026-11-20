// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Input;

// sample once per gesture because GPU readback stalls and may be unavailable headless - xlinka
public interface IViewColorSampler
{
    bool TrySample(float3 worldPoint, out colorHDR color);
}
