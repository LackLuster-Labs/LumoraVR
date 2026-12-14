// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

// Modifier is out, ref, in, params, this or null
public sealed class PackageScriptParameter
{
    public PackageScriptTypeName Type { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? Modifier { get; set; }
    public PackageScriptExpression? Default { get; set; }
}
