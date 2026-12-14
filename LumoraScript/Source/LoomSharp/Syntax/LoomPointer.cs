// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// &x, the id of the node x names, how a write or a call points at its variable or Function
public sealed class LoomPointer : LoomExpression
{
    public string Name { get; set; } = string.Empty;
}
