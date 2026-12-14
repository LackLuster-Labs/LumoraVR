// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// Name<sig>(args): a node by its saved class name, a Function by its name, or display
public sealed class LoomCall : LoomExpression
{
    public string Name { get; set; } = string.Empty;
    public string? Signature { get; set; }
    public List<LoomArgument> Arguments { get; } = new();
}
