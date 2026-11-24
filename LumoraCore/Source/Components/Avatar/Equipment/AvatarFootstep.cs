// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// world space sole position/rotation, Speed = body speed in m/s, Landing = touchdown after being airborne, not a step
public readonly record struct AvatarFootstep(Chirality Side, float3 Position, floatQ Rotation, float Speed, bool Landing);
