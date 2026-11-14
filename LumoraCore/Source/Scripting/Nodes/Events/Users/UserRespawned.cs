// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// NewBody is a fresh body from Respawn, false is the same body put back at the spawn
public readonly record struct UserRespawned(User? User, bool NewBody);
