// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

// Modifier is out, ref, in or null. out var x and out T x come as a Declaration expression
public sealed class PackageScriptArgument
{
    public string? Name { get; set; }
    public string? Modifier { get; set; }
    public PackageScriptExpression Value { get; set; } = null!;
}
