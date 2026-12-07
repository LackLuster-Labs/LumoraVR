// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// stops the parent chain grab search at this slot, descendants can still be grabbable
[ComponentCategory("Interaction")]
[SingleInstancePerSlot]
public sealed class GrabGuard : Component
{
}
