// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// Point is world space, LocalPoint the pressed element's layout space, NormalizedPoint across its rect from (0, 0)
// lower left to (1, 1) upper right
public readonly record struct PressBegan(User? Presser, float3 Point, float2 LocalPoint, float2 NormalizedPoint);
