// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

public interface IPointGenerator : IWorldElement
{
    // null space = world root
    float3 GeneratePoint(Slot? space = null);
}
