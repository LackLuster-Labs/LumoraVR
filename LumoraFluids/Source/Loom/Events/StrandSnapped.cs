// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Input;

namespace Lumora.Fluids;

// user null for a strand between props. length in metres at snap, prop set when it didn't run off a user
public readonly record struct StrandSnapped(User? User, BodyNode Part, float Length, Slot? Slot, Slot? System);
