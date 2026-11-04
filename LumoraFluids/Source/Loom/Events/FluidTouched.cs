// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Fluids;

public readonly record struct FluidTouched(User? User, Slot? Slot, BodyNode Part, float3 Point, float Litres, User? From, Slot? System);
