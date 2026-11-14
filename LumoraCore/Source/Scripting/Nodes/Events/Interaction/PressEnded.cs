// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// last press position, same three spaces as PressBegan
public readonly record struct PressEnded(User? Presser, float3 Point, float2 LocalPoint, float2 NormalizedPoint);
