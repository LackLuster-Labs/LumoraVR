// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

public sealed record InventoryOpenRequest(string OwnerId, string OwnerName, string TargetKind, string TargetId, string Name,
    InventoryEntry? Item = null);
