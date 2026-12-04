// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.UI;

[ComponentCategory("UI/Context Menu")]
public class ContextMenuOffer : Component
{
    // higher priority sources run first so their items show first
    public readonly Sync<int> Priority = null!;

    public override void OnAwake()
    {
        base.OnAwake();
    }

    // source on items collects once per held item so five files would give five "Export" wedges
    // a shared non-null key collapses when several get collected, all go or first stays with KeepFirstSingleItem
    // null keys never collapse -xlinka
    public virtual string? SingleItemKey => null;
    public virtual bool KeepFirstSingleItem => false;

    // runs on every menu open before showing, higher priority sources items are already in page.Items
    // context has the pointer and the slot it aimed at
    public virtual void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context) { }
}
