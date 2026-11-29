// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// x.port, one output of the node x names
public sealed class LoomMemberExpression : LoomExpression
{
    public LoomExpression Target { get; set; } = null!;
    public string Port { get; set; } = string.Empty;
}
