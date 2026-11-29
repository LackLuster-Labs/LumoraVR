// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// x = v, x += v, x -= v, x++ and x-- on a stored or local value
public sealed class LoomAssignStatement : LoomStatement
{
    public string Name { get; set; } = string.Empty;
    public LoomAssignKind Kind { get; set; }
    public LoomExpression? Value { get; set; }
}
