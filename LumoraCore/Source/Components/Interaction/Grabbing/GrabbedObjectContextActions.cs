// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Scripting;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction")]
public class GrabbedObjectContextActions : ContextMenuOffer
{
    public static readonly LocaleText SaveRefusedTitle = "Inventory.Refused.Title".AsLocale("You can't save this");

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        var grabber = context?.Grabber ?? FindHandGrabber(context?.Side);
        if (grabber == null || grabber.IsDestroyed || !grabber.IsHoldingObjects)
            return;

        // destroy also needs the right to destroy, holding isnt owning
        bool canDestroy = AnyGrabbed(grabber, slot => !DestroyGuard.Blocks(slot) && slot.MayDestroy());
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Held,
            Destructive = true,
            IconPath = "trash",
            Label = InteractionLocale.Destroy.Resolve(),
            Hint = RingHints.Destroy.Resolve(),
            IsEnabled = canDestroy,
            FillColor = new[] { 0.32f, 0.10f, 0.10f, 0.92f },
            OnPressed = canDestroy ? _ => DestroyGrabbed(grabber) : null,
        });

        bool canDuplicate = AnyGrabbed(grabber, slot => !DuplicateGuard.Blocks(slot) && MayDuplicate(slot));
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Held,
            Colour = RingColour.Duplicate,
            IconPath = "copy",
            Label = InteractionLocale.Duplicate.Resolve(),
            Hint = RingHints.Duplicate.Resolve(),
            Detail = canDuplicate ? null : SealRefusal(grabber, SealRule.SaveCopy),
            IsEnabled = canDuplicate,
            FillColor = new[] { 0.10f, 0.28f, 0.14f, 0.92f },
            OnPressed = canDuplicate ? _ => DuplicateGrabbed(grabber) : null,
        });

        // checked here too, the radial menu is shut by the time an action runs so a refusal there is invisible
        // a protection refusal keeps the item pressable like the picture items, the press puts the reason on a notice
        bool canSave = AnySaveableGrabbed(grabber, out var saveRefusal, out var refusedSlot);
        bool saveRefused = !canSave && refusedSlot != null && World != null;
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Held,
            Colour = RingColour.Keep,
            IconPath = "save",
            Label = canSave || saveRefused ? InteractionLocale.SaveToInventory.Resolve() : saveRefusal ?? InteractionLocale.SaveBlocked.Resolve(),
            Detail = canSave ? SaveDetail()
                : saveRefused ? HeldPictureActions.ShortRefusal(refusedSlot!, World!)
                : CopyRefusal(grabber) ?? SealRefusal(grabber, SealRule.SaveCopy),
            IsEnabled = canSave || saveRefused,
            FillColor = canSave
                ? new[] { 0.12f, 0.18f, 0.30f, 0.92f }
                : new[] { 0.22f, 0.16f, 0.16f, 0.92f },
            OnPressed = canSave || saveRefused ? _ => SaveGrabbedToInventory(grabber) : null,
        });

        // whether it may leave is judged on the press, walking a whole avatar on every open is wasted on most of them
        if (OnlySavedSlot(grabber) is { } packed)
        {
            var package = new ContextMenuItem
            {
                Group = ContextMenuGroup.Held,
                Colour = RingColour.MakePackage,
                IconPath = "package",
                Label = InteractionLocale.MakePackage.Resolve(),
                Hint = RingHints.MakePackage.Resolve(),
                FillColor = new[] { 0.14f, 0.18f, 0.32f, 0.92f },
                OnPressed = _ => Files.PackagePanel.Open(packed),
            };
            var publish = new ContextMenuItem
            {
                Group = ContextMenuGroup.Held,
                Colour = RingColour.MarketPublish,
                IconPath = "market",
                Label = UI.Market.MarketWords.PublishToMarket.Resolve(),
                Hint = UI.Market.MarketWords.PublishHint.Resolve(),
                FillColor = new[] { 0.10f, 0.24f, 0.28f, 0.92f },
                OnPressed = _ => MarketScreen.InDash(market => market.OpenPublishForSlot(packed)),
            };
            // wearing it already fills an avatar's ring, so the two ways out share one slice there and it stays one page
            if (packed.GetComponent<AvatarForm>() != null)
            {
                var share = new ContextMenuPage(InteractionLocale.Share.Resolve());
                share.AddItem(package).AddItem(publish);
                page.AddItem(new ContextMenuItem
                {
                    Group = ContextMenuGroup.Held,
                    Colour = RingColour.Share,
                    IconPath = "pop-out",
                    Label = InteractionLocale.Share.Resolve(),
                    Hint = RingHints.Share.Resolve(),
                    FillColor = new[] { 0.14f, 0.18f, 0.32f, 0.92f },
                    SubPage = share,
                });
            }
            else
            {
                page.AddItem(package);
                page.AddItem(publish);
            }
        }

        if (World != null)
            HeldPictureActions.AddItems(page, grabber, World);

        foreach (var slot in CollectGrabbedSlots(grabber))
        {
            if (RagdollActions.Entry(slot, grabber) is not { } ragdoll)
                continue;
            ragdoll.Group = ContextMenuGroup.Held;
            page.AddItem(ragdoll);
            break;
        }

        // held unworn avatar, offer to wear it. releases the grab then goes through the body-node dispatch -xlinka
        var manager = Slot?.ActiveUserRoot?.GetRegisteredComponent<AvatarEquipManager>();
        if (manager != null)
        {
            foreach (var slot in CollectGrabbedSlots(grabber))
            {
                var avatarRoot = slot.GetComponent<AvatarForm>();
                if (avatarRoot == null || avatarRoot.IsEquipped || slot == manager.CurrentAvatar.Target)
                    continue;

                var targetSlot = slot;
                if (ItemSeals.Judge(slot, World?.LocalUser, SealRule.Equip, out var equipRefusal) == SealVerdict.Refused)
                {
                    page.AddItem(new ContextMenuItem
                    {
                        Group = ContextMenuGroup.Held,
                        Colour = RingColour.EquipAvatar,
                        IconPath = "lock",
                        Label = ProtectionLocale.MenuProtected.Resolve(),
                        Detail = equipRefusal,
                        IsEnabled = false,
                        FillColor = new[] { 0.22f, 0.16f, 0.16f, 0.92f },
                    });
                    break;
                }
                page.AddItem(new ContextMenuItem
                {
                    Group = ContextMenuGroup.Held,
                    Colour = RingColour.EquipAvatar,
                    IconPath = "avatar",
                    Label = InteractionLocale.EquipAvatar.Resolve(),
                    Hint = RingHints.WearAvatar.Resolve(),
                    FillColor = new[] { 0.14f, 0.30f, 0.18f, 0.92f },
                    OnPressed = _ =>
                    {
                        grabber.ReleaseAll();
                        manager.EquipAvatar(targetSlot, byHand: true);
                    },
                });
                break; // one equip item even if multiple avatars are held
            }
        }
    }

    private string? CopyRefusal(Grabber grabber)
    {
        foreach (var slot in CollectGrabbedSlots(grabber))
        {
            if (PublishedWorldCopies.RefusesObject(slot, World?.LocalUser, out var why))
                return why;
        }
        return null;
    }

    private string? SealRefusal(Grabber grabber, SealRule rule)
    {
        foreach (var slot in CollectGrabbedSlots(grabber))
        {
            if (ItemSeals.Refuses(slot, rule, out var reason))
                return reason;
        }
        return null;
    }

    private Grabber? FindHandGrabber(Input.Chirality? side)
    {
        if (side == null)
            return null;
        var userRoot = Slot?.ActiveUserRoot?.Slot;
        if (userRoot == null)
            return null;
        foreach (var tool in OwnParts.Components<HandTool>(userRoot))
        {
            if (tool.Side.Value == side)
                return tool.Grabber;
        }
        return null;
    }

    private void SaveGrabbedToInventory(Grabber grabber)
    {
        var actor = World?.LocalUser;
        // menu is gone by the time a save returns so email refusal shows in front of the eyes, once for the whole hand
        if (AccountEmail.SavesHeld)
        {
            ToolNotice.Say(World, AccountEmailLocale.SaveRefusedTitle.Resolve(), AccountEmailLocale.SaveRefusedHint.Resolve());
            return;
        }
        Slot? refusedSlot = null;
        string? refusal = null;
        bool sent = false;
        foreach (var slot in CollectSavedSlots(grabber, out _))
        {
            if (slot.IsDestroyed)
                continue;
            // game-mechanic props are for playing, not pocketing. not a security boundary, an inspector still copies
            // anything
            // nothing else in the save path relies on this -xlinka
            if (GrabSaveBlock.BlocksInventorySave(slot))
            {
                Logging.Logger.Log($"Save to Inventory refused for '{slot.Name}': marked not saveable.");
                continue;
            }
            if (IsGraphNode(slot))
            {
                Logging.Logger.Log($"Save to Inventory refused for '{slot.Name}': a graph node means nothing outside its graph.");
                continue;
            }
            // a grab parents the object under the hand which reads as ownership elsewhere, so check this gate not the
            // parent -xlinka
            if (!Inventory.MaySave(slot, actor, out var reason))
            {
                Logging.Logger.Log($"Save to Inventory refused for '{slot.Name}': {reason ?? "not allowed"}.");
                refusedSlot ??= slot;
                refusal ??= reason;
                continue;
            }
            sent = true;
            // packed on the world thread, uploaded off it. result only logged, the radial menu is gone by then -xlinka
            var name = slot.Name;
            _ = Inventory.SaveItemHereAsync(slot, name).ContinueWith(t =>
            {
                var result = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                    ? t.Result
                    : InventoryResult.Failure(t.Exception?.GetBaseException().Message ?? "upload failed");
                Logging.Logger.Log($"Save to Inventory '{name}': {result.Message}");
                if (result.Code == AccountEmail.NotVerifiedCode)
                    World?.RunSynchronously(() => ToolNotice.Say(World, AccountEmailLocale.SaveRefusedTitle.Resolve(), AccountEmailLocale.SaveRefusedHint.Resolve()));
            });
        }
        if (!sent && refusedSlot != null)
        {
            var title = Inventory.PictureOf(refusedSlot) != null ? HeldPictureActions.RefusedTitle : SaveRefusedTitle;
            ToolNotice.Say(World, title.Resolve(), refusal ?? string.Empty);
        }
    }

    private static string SaveDetail()
    {
        static string Short(string name) => name.Length > 16 ? name[..15].TrimEnd() + "…" : name;
        Inventory.SavePlace(out var notice);
        return notice != null
            ? InteractionLocale.IntoNotThere(Short(Inventory.OpenFolder?.Name ?? InteractionLocale.There.Resolve())).Resolve()
            : InteractionLocale.Into(Short(Inventory.SavePlaceLabel())).Resolve();
    }

    // true if anything in the hand can be saved, else a short reason
    // a mixed hand stays enabled and the handler skips what it can't take
    private static Slot? OnlySavedSlot(Grabber grabber)
    {
        var saved = CollectSavedSlots(grabber, out _);
        return saved.Count == 1 && !IsGraphNode(saved[0]) && !GrabSaveBlock.BlocksInventorySave(saved[0]) ? saved[0] : null;
    }

    private bool AnySaveableGrabbed(Grabber grabber, out string? refusal, out Slot? refusedSlot)
    {
        refusal = null;
        refusedSlot = null;
        var actor = World?.LocalUser;
        var saved = CollectSavedSlots(grabber, out bool marked);

        foreach (var slot in saved)
        {
            if (slot.IsDestroyed)
                continue;
            if (GrabSaveBlock.BlocksInventorySave(slot) || IsGraphNode(slot))
            {
                marked = true;
                continue;
            }
            if (!Inventory.MaySave(slot, actor, out _))
            {
                refusedSlot ??= slot;
                continue;
            }
            refusedSlot = null;
            return true;
        }

        refusal = refusedSlot != null ? InteractionLocale.Protected.Resolve() : marked ? InteractionLocale.NotSaveable.Resolve() : null;
        return false;
    }

    private void DestroyGrabbed(Grabber grabber) => DestroyGrabbed(grabber, FindUndoManager());

    // shared by the held-object menu and the desktop Delete shortcut
    internal static void DestroyGrabbed(Grabber grabber, UndoManager? manager)
    {
        var slots = CollectGrabbedSlots(grabber);
        slots.RemoveAll(DestroyGuard.Blocks);
        int offered = slots.Count;
        slots.RemoveAll(NotTheirsToDestroy);
        // the Delete key has no greyed item to read, a hand of nothing deletable says why - xlinka
        if (slots.Count == 0 && offered > 0)
        {
            foreach (var stays in CollectGrabbedSlots(grabber))
            {
                if (!DestroyGuard.Blocks(stays))
                {
                    DeleteRefusal.Tell(stays);
                    break;
                }
            }
        }
        if (slots.Count == 0)
            return;
        foreach (var slot in slots)
            DeleteRefusal.Watch(slot);
        // release only what's being deleted, protected items in a mixed hand stay held
        foreach (var held in new List<IGrabbable>(grabber.GrabbedObjects))
        {
            if (held is Component component && slots.Contains(component.Slot))
                grabber.Release(held);
        }

        // nodes go through their graph, which takes a group that loses every node. all one step
        var nodes = TakeGraphNodes(slots);
        using var step = manager != null && nodes.Count > 0 ? manager.BeginBatch(UndoLocale.Destroy) : default;
        if (nodes.Count > 0)
        {
            ScriptGraphEditing.DeleteNodes(nodes, out var refused);
            if (refused != null)
                Logging.Logger.Log($"Destroy: {refused}.");
        }
        if (slots.Count == 0)
            return;

        // destroyed for real either way, with an undo manager the batch keeps a snapshot to rebuild from
        var batch = manager != null ? SlotExistenceUndoBatch.DestroyThroughPen(grabber.World, slots) : null;
        if (batch != null)
        {
            manager!.Record(batch);
            return;
        }

        foreach (var slot in slots)
        {
            if (!slot.IsDestroyed)
                slot.Destroy();
        }
    }

    private static bool NotTheirsToDestroy(Slot slot)
    {
        if (slot.MayDestroy())
            return false;
        Logging.Logger.Log($"Destroy refused for '{slot.Name.Value}': not yours to destroy.");
        return true;
    }

    private void DuplicateGrabbed(Grabber grabber) => DuplicateGrabbed(grabber, FindUndoManager());

    // shared by the held-object menu and the desktop Ctrl + D shortcut
    internal static void DuplicateGrabbed(Grabber grabber, UndoManager? manager)
    {
        if (grabber.World is not { } world || world.RootSlot is not { } root)
            return;

        // a copy belongs to the copier, the host included
        using var own = world.EnterSpawnAllocation();

        // nodes copy into their own graphs together so a wire between two of them joins the copies
        var held = CollectGrabbedSlots(grabber);
        held.RemoveAll(slot => DuplicateGuard.Blocks(slot) || !MayDuplicate(world, slot));
        var nodes = TakeGraphNodes(held);
        var duplicates = nodes.Count > 0 ? ScriptGraphEditing.CopyNodes(nodes) : new List<Slot>();
        var copied = new HashSet<Slot>();
        foreach (var slot in held)
        {
            if (slot.IsDestroyed || ObjectOf(slot, grabber) is not { } original || !copied.Add(original))
                continue;
            if (!ReferenceEquals(original, slot) && (DuplicateGuard.Blocks(original) || !MayDuplicate(world, original)))
                continue;
            var copy = original.Duplicate(CopyParent(world, original, grabber, root), preserveGlobalTransform: true);
            if (copy != null)
                duplicates.Add(copy);
        }

        var batch = SlotExistenceUndoBatch.Created(world, duplicates, UndoLocale.Duplicate);
        if (batch != null)
            manager?.Record(batch);
    }

    // what a held slot copies, itself when the grab carries it else the object its part of like a hinge or handle
    // that stays on its object
    // null for part of a users body -xlinka
    private static Slot? ObjectOf(Slot slot, Grabber grabber)
    {
        var hand = grabber.Slot;
        for (var at = slot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (hand != null && (ReferenceEquals(at, hand) || hand.IsDescendantOf(at)))
                return slot;
            if (at.GetComponent<UserRoot>() != null || at.GetComponent<AvatarForm>() is { Wearer: not null })
                return null;
            if (ObjectBoundary.IsObjectRoot(at))
                return at;
        }
        return slot;
    }

    // where the original stood before the grab, as a release would put it back. world root when that's gone, refuses
    // it, or is the hand itself
    private static Slot CopyParent(World world, Slot original, Grabber grabber, Slot root)
    {
        var parent = original.GetComponent<Grabbable>() is { IsGrabbed: true } grab ? grab.LastParentRef.Target : original.Parent;
        var hand = grabber.Slot;
        if (parent == null || parent.IsDestroyed || ReferenceEquals(parent, original) || parent.IsDescendantOf(original)
            || (hand != null && (ReferenceEquals(parent, hand) || parent.IsDescendantOf(hand)))
            || ReleaseReturnGuard.Blocks(parent)
            || world.DataModelPermissions?.AllowsPlacingUnder(null, parent) == false)
            return root;
        return parent;
    }

    private bool MayDuplicate(Slot slot) => MayDuplicate(World, slot);

    private static bool MayDuplicate(World? world, Slot slot)
    {
        if (ItemSeals.Refuses(slot, SealRule.SaveCopy, out _))
            return false;
        // the copy is its makers own and an own object saves freely, this is where a copies-off worlds rule would leak
        if (PublishedWorldCopies.RefusesObject(slot, world?.LocalUser, out _))
            return false;
        var local = world?.LocalUser;
        var permissions = world?.DataModelPermissions;
        if (local == null || permissions == null || !permissions.Enabled)
            return true;
        if (!permissions.AllowsDomain(local, DataModelPermissionDomain.Spawn))
            return false;
        if (!permissions.SocialLock)
            return true;
        byte owner = slot.ReferenceID.GetUserByte();
        return RefIDConstants.IsValidUserByte(owner) && local.HoldsByte(owner);
    }

    private UndoManager? FindUndoManager()
    {
        return Slot?.GetComponent<UndoManager>()
               ?? OwnParts.Component<UndoManager>(Slot?.ActiveUserRoot?.Slot);
    }

    private static bool AnyGrabbed(Grabber grabber, System.Predicate<Slot> match)
    {
        foreach (var slot in CollectGrabbedSlots(grabber))
        {
            if (match(slot))
                return true;
        }
        return false;
    }

    private static List<Slot> CollectGrabbedSlots(Grabber grabber)
    {
        var slots = new List<Slot>();
        foreach (var grabbable in grabber.GrabbedObjects)
        {
            var slot = (grabbable as Component)?.Slot;
            if (slot != null && !slot.IsDestroyed)
                slots.Add(slot);
        }
        return slots;
    }

    // what a save keeps for each held thing, a card from the inspector gives the slot it names. skipped is set for a
    // card naming part of someone else's body - xlinka
    private static List<Slot> CollectSavedSlots(Grabber grabber, out bool skipped)
    {
        skipped = false;
        var slots = new List<Slot>();
        foreach (var held in CollectGrabbedSlots(grabber))
        {
            var saved = ReferenceGrip.SavedFor(held);
            if (saved == null)
                skipped = true;
            else if (!saved.IsDestroyed && !slots.Contains(saved))
                slots.Add(saved);
        }
        return slots;
    }

    // script and shader nodes only mean something in their graph, never saved on their own
    private static bool IsGraphNode(Slot slot) => slot.GetComponent<ScriptGraphNode>() is { IsDestroyed: false };

    // pulls graph nodes out of the held list, the graph deletes and copies those
    private static List<ScriptGraphNode> TakeGraphNodes(List<Slot> slots)
    {
        var nodes = new List<ScriptGraphNode>();
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].GetComponent<ScriptGraphNode>() is not { IsDestroyed: false, Board: not null } node)
                continue;
            nodes.Add(node);
            slots.RemoveAt(i--);
        }
        return nodes;
    }
}
