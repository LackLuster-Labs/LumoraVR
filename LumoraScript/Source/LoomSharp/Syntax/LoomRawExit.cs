// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

public sealed class LoomRawExit : LoomSyntax
{
    public string Exit { get; set; } = string.Empty;
    public LoomTarget Target { get; set; } = null!;
}
