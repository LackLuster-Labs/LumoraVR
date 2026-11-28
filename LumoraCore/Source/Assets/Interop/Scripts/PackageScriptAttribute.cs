// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptAttribute
{
    public string Name { get; set; } = string.Empty;
    public List<PackageScriptArgument> Arguments { get; } = new();
}
