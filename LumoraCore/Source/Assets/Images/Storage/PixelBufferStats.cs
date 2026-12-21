// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// counts since the pool last let go, read only - xlinka
public readonly record struct PixelBufferStats(long KeptBytes, long Reused, long ReusedBytes, long Made, long MadeBytes, long Returned);
