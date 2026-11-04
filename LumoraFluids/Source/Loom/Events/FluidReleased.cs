// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Fluids;

public readonly record struct FluidReleased(User? User, FluidReleaseKind Kind, float3 Point, float3 Velocity, float Litres);
