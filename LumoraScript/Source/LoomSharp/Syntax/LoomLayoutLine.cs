// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Script.LoomSharp;

// id type at x y z rot x y z w. words past those are kept for whoever places nodes in a world
public sealed class LoomLayoutLine : LoomSyntax
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public float3? Position { get; set; }
    public floatQ? Rotation { get; set; }
    public List<string> Extras { get; } = new();
}
