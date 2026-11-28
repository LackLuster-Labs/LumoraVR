// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop.Shaders;

public sealed class ShaderConversionException : Exception
{
    public ShaderConversionException(string reason) : base(reason)
    {
    }
}
