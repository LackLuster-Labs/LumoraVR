// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

// null OwnerId means the current account and non-null identifies a group or shared-folder owner - xlinka
public readonly record struct InventoryPlace(string? OwnerId, string FolderId, string Name, string OwnerName = "")
{
    private static readonly LocaleText OwnName = "Dash.Screen.Inventory".AsLocale("Inventory");

    public static InventoryPlace OwnRoot => new(null, Inventory.Root, OwnName.Resolve());

    public bool IsOwn => string.IsNullOrEmpty(OwnerId);

    public bool IsGroup => OwnerId != null && OwnerId.StartsWith("G-", System.StringComparison.Ordinal);

    // in the game's library, a group to the services but never a root of the side tree
    public bool IsLibrary => OwnerId == Inventory.LibraryId;

    public bool IsRoot => FolderId == Inventory.Root;
}
