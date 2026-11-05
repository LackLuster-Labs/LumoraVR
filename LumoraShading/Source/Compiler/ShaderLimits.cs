// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Shading;

// mirror of shader sandbox limits, never looser. sandbox still checks every source on every machine
public static class ShaderLimits
{
    public const int MaxNodes = 512;
    public const int MaxSourceBytes = 64 * 1024;
    public const int MaxUniforms = 64;
    public const int MaxTextureSamples = 32;
    public const int MaxLoops = 8;
}
