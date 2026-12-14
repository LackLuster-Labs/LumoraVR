// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Shaders;

public sealed class PackageShaderOutcome
{
    public string ShaderName = "";
    public bool Converted;
    public string Reason = "";
    public Uri? Source;
    // one per converted pass after the main one, same order
    public readonly List<Uri> PassSources = new();
    public ShaderConversion? Conversion;
}
