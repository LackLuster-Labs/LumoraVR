// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Physics;

// Other = null if not a slot of this world. Point, Normal = world space, normal from Other into Self
// Impulse = newton seconds, zero when the touch ends
public readonly record struct PhysicsContact(Slot Self, Slot? Other, float3 Point, float3 Normal, float Impulse);
