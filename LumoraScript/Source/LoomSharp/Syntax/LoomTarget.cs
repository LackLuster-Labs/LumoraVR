// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// label, label.port or @id.port
public sealed class LoomTarget : LoomSyntax
{
    public string Name { get; set; } = string.Empty;
    public bool IsNodeId { get; set; }
    public string? Port { get; set; }
}
