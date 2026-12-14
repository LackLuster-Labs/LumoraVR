// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// normal points into the watched object, impulse in newton seconds
public readonly record struct CollisionEntered(Slot? Other, User? User, float3 Point, float3 Normal, float Impulse);
