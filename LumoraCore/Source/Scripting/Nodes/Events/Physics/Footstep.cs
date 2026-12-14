// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// speed in metres a second
public readonly record struct Footstep(User? User, Chirality Side, float3 Position, floatQ Rotation, float Speed, bool Landing, Slot? Ground);
