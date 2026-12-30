// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Input;

namespace Lumora.Core.Components.Interaction;

// Create New stays available with any tool equipped, whatever the selection -xlinka
[ComponentCategory("Interaction")]
public class ToolContextActions : ContextMenuOffer
{
    private CreateNewPanel? _createPanel;
    private string _createCategory = "";

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        var side = context?.Side;
        if (side == null)
            return;

        HandTool? hand = null;
        foreach (var tool in OwnParts.Components<HandTool>(Slot!.ActiveUserRoot!.Slot))
        {
            if (tool.Side.Value == side)
            {
                hand = tool;
                break;
            }
        }

        if (hand == null)
            return;

        var item = hand.ActiveToolItem.Target;
        var grabber = hand.Grabber;
        bool holdingSomething = grabber != null && grabber.IsHoldingObjects;
        if ((item == null || item.IsDestroyed) && !holdingSomething)
            return;

        if (item != null && !item.IsDestroyed)
        {
            if (World?.AllowsWorldEditing == true)
            {
                // only drawn as a switch while the panel is open, an off switch on a create button reads like creating is disabled
                bool open = _createPanel is { IsDestroyed: false };
                page.AddItem(new ContextMenuItem
                {
                    Group = ContextMenuGroup.Equip,
                    Colour = RingColour.CreateNew,
                    IconPath = "plus",
                    Label = InteractionLocale.CreateNew.Resolve(),
                    Hint = open ? null : InteractionLocale.CreateNewDetail.Resolve(),
                    FillColor = new[] { 0.35f, 0.28f, 0.62f, 0.95f },
                    IsToggle = open,
                    IsToggled = open,
                    OnPressed = _ => ToggleCreateNew(),
                });
            }
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Equip,
                Colour = RingColour.UnequipTool,
                IconPath = "eject",
                Label = InteractionLocale.UnequipTool.Resolve(),
                Hint = InteractionLocale.UnequipDetail.Resolve(),
                FillColor = new[] { 0.30f, 0.22f, 0.12f, 0.92f },
                OnPressed = _ => hand.EquipToolItem(null),
            });
        }

        // holding a tool, offer to equip it. allowed with a tool already equipped (equip swaps), the hand always
        // carries a default tool so a held-only gate hides the item
        // release the grab first or the grabber keeps a ref to a docked slot -xlinka
        if (grabber == null || !grabber.IsHoldingObjects)
            return;

        foreach (var grabbable in grabber.GrabbedObjects)
        {
            var slot = (grabbable as Component)?.Slot;
            var heldItem = slot?.GetComponent<ToolItem>();
            if (heldItem == null || heldItem.IsDestroyed || heldItem.IsEquipped || ReferenceEquals(heldItem, item))
                continue;

            var equipTarget = heldItem;
            var heldGrabbable = grabbable;
            // shown with the reason not left out, the radial closes before an action runs so the refusal has to be on the item
            bool mayEquip = heldItem.AllowsEquip(World?.LocalUser);
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Equip,
                Colour = RingColour.EquipTool,
                IconPath = "wrench",
                Label = InteractionLocale.EquipTool.Resolve(),
                Hint = RingHints.EquipTool.Resolve(),
                Detail = mayEquip ? null : (World?.AllowsWorldEditing == false ? InteractionLocale.ToolsOffHere : InteractionLocale.NotForRole).Resolve(),
                IsEnabled = mayEquip,
                FillColor = mayEquip ? new[] { 0.14f, 0.30f, 0.18f, 0.92f } : new[] { 0.22f, 0.16f, 0.16f, 0.92f },
                OnPressed = mayEquip
                    ? _ =>
                    {
                        grabber.Release(heldGrabbable);
                        hand.EquipToolItem(equipTarget);
                    }
                    : null,
            });
            break; // one equip item even if several tools are held
        }
    }

    private void ToggleCreateNew()
    {
        // panel closes itself after making something, the next one opens on the last category. a closed panel still
        // holds the path
        if (_createPanel != null)
            _createCategory = _createPanel.CategoryPath.Value ?? "";
        if (_createPanel is { IsDestroyed: false })
        {
            _createPanel.Slot.Destroy();
            _createPanel = null;
            return;
        }
        if (World?.RootSlot == null)
            return;
        _createPanel = CreateNewPanel.Spawn(World);
        if (_createPanel != null && _createCategory.Length > 0)
            _createPanel.CategoryPath.Value = _createCategory;
    }
}
