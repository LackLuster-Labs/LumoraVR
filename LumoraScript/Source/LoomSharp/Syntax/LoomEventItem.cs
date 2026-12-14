// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

public sealed class LoomEventItem : LoomItem
{
    public LoomCall Call { get; set; } = null!;
    public string? Alias { get; set; }
    public LoomBlock Body { get; set; } = new();
}
