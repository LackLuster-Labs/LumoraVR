// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// Name null is positional, Value null is _ (left unset)
public sealed class LoomArgument : LoomSyntax
{
    public string? Name { get; set; }
    public LoomExpression? Value { get; set; }
}
