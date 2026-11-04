// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Input;

namespace Lumora.Fluids;

// foot or hand got stuck or came free. Strength 0..1, Stuck = which way
public readonly record struct FluidStuck(User? User, BodyNode Part, float Strength, bool Stuck);
