// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal readonly record struct InventoryRoot(InventoryPlace Place, string Tag, string? IconHash, color Tint, color Ink, string Note,
    bool IsGroup, bool CanSave, string? Refusal, int Requests = 0, bool Warns = false);
