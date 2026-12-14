// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Security;
using Lumora.Warden;

namespace Lumora.Core.Components;

// a host already holds every byte, a marker cant stop it
// nearest marker wins, a DISABLED marker low down shadows an enabled one above
// attaching to unowned content is refused -xlinka
[ComponentCategory("Utility")]
[SingleInstancePerSlot]
public class ItemProtection : Component, IDataModelCopyProtection, ICustomInspectorUI
{
    public readonly Sync<bool> BlockSaveCopy;

    public readonly Sync<bool> BlockExport;

    // owner key as PermissionEngine.OwnerKeyOf writes it. copies keep it so whoever made a copy isnt its
    // owner and cant switch the copys marker off
    // declared LAST on bloody purpose, duplicate copies fields in declaration order, once this lands the copys
    // maker is locked out of the marker -xlinka
    [HideInInspector] public readonly Sync<string> Owner;

    public ItemProtection()
    {
        BlockSaveCopy = new Sync<bool>(this, true);
        BlockExport = new Sync<bool>(this, true);
        Owner = new Sync<string>(this, string.Empty);
    }

    public bool BlocksSaveCopy => IsActive && BlockSaveCopy.Value;

    public bool BlocksExport => IsActive && BlockExport.Value;

    public string? OwnerKey => string.IsNullOrEmpty(Owner.Value) ? null : Owner.Value;

    private bool IsActive => !IsDestroyed && Enabled.Value;

    public override void OnAwake()
    {
        base.OnAwake();
        Enabled.MarkNonDrivable();
        BlockSaveCopy.MarkNonDrivable();
        BlockExport.MarkNonDrivable();
        Owner.MarkNonDrivable();
    }

    // only on the attaching machine, never on a copy, paste or load
    public override void OnAttach()
    {
        base.OnAttach();
        Name();
    }

    // markers from older saves have no owner so the authority sets it to the user whose byte the object is in
    public override void OnStart()
    {
        base.OnStart();
        if (World?.IsAuthority == true)
            Name();
    }

    private void Name()
    {
        if (!string.IsNullOrEmpty(Owner.Value) || Slot == null || World == null)
            return;
        var key = OwnerKeyFor(Slot);
        if (key == null)
            return;
        try
        {
            Owner.Value = key;
        }
        catch (UnauthorizedAccessException ex)
        {
            Logging.Logger.Log($"ItemProtection: couldn't name the owner on '{Slot.Name.Value}' yet: {ex.Message}");
        }
    }

    public static string? OwnerKeyFor(Slot slot)
    {
        byte owner = slot.ReferenceID.GetUserByte();
        if (owner == RefIDConstants.AUTHORITY_BYTE)
            return PermissionEngine.WorldOwnerKey;
        var world = slot.World;
        if (world == null)
            return null;
        foreach (var user in world.GetAllUsers())
        {
            if (user.HoldsByte(owner))
                return PermissionEngine.OwnerKeyOf(user);
        }
        return PermissionEngine.OwnerKeyOf(world.LocalUser);
    }

    // no gate or world = allowed, solo
    // null actor = local user, resolved HERE cos a registered rule gets the request before the gate resolves the actor
    public static bool AllowsSaveCopy(Slot? slot, User? actor, out string? reason)
        => !PublishedWorldCopies.RefusesObject(slot, actor, out reason) && AllowsSealed(slot, actor, SealRule.SaveCopy, out reason)
            && Allows(slot, actor, DataModelPermissionAction.SaveCopy, out reason) && !RefusedInside(slot, actor, export: false, out reason);

    public static bool AllowsExport(Slot? slot, User? actor, out string? reason)
        => !PublishedWorldCopies.RefusesObject(slot, actor, out reason) && AllowsSealed(slot, actor, SealRule.Export, out reason)
            && Allows(slot, actor, DataModelPermissionAction.Export, out reason) && !RefusedInside(slot, actor, export: true, out reason);

    // user files are handed user to user so the roles compiled Export mask doesnt apply. every other refusal still
    // does, copies-off world, seal, marker, a role the host switched off. other objects use AllowsExport
    public static bool AllowsFileTake(Slot? slot, User? actor, out string? reason)
        => !PublishedWorldCopies.RefusesObject(slot, actor, out reason) && AllowsSealed(slot, actor, SealRule.Export, out reason) && AllowsHanded(slot, actor, out reason);

    private static bool AllowsHanded(Slot? slot, User? actor, out string? reason)
    {
        reason = null;
        var world = slot?.World;
        var permissions = world?.DataModelPermissions;
        return slot == null || slot.IsDestroyed || permissions == null || permissions.AllowsHandedFile(actor ?? world!.LocalUser, slot, out reason);
    }

    // a seal still being checked refuses, nothing on these paths can wait
    private static bool AllowsSealed(Slot? slot, User? actor, SealRule rule, out string? reason)
    {
        reason = null;
        if (slot?.World == null || ItemSeals.CountIn(slot.World) == 0)
            return true;
        var account = actor != null ? actor.AccountId.Value : ItemSeals.ActingAccount(slot.World);
        return ItemSeals.Judge(slot, account, rule, out reason) == SealVerdict.Allowed;
    }

    private static bool Allows(Slot? slot, User? actor, DataModelPermissionAction action, out string? reason)
    {
        reason = null;
        if (slot == null || slot.IsDestroyed)
        {
            reason = "ItemProtection.Refused.NoObject".AsLocale("no object").Resolve();
            return false;
        }

        if (slot.IsRootSlot)
        {
            reason = "ItemProtection.Refused.WorldRoot".AsLocale("the world root is not an object you can take").Resolve();
            return false;
        }

        var world = slot.World;
        var permissions = world?.DataModelPermissions;
        if (world == null || permissions == null)
            return true;

        // held, a thing hangs off the holders hand and the hand is the holders, so as the parent it would read as
        // owning
        // the thing. holding never grants a copy -xlinka
        var who = actor ?? world.LocalUser;
        var parent = who != null && ((IPermissionTarget)slot).IsCarriedBy(who) ? slot : slot.Parent;
        var request = new DataModelPermissionRequest(
            world, who, slot, parent, slot,
            DataModelPermissionSurface.Slot, action, isNetwork: false);
        return permissions.Authorize(request, out reason);
    }

    // a marked thing inside an object still isn't the outer owner's, saving the outer object would carry it along.
    // the gate only checks the slot and up -xlinka
    private static bool RefusedInside(Slot? slot, User? actor, bool export, out string? reason)
    {
        reason = null;
        var world = slot?.World;
        var who = actor ?? world?.LocalUser;
        if (slot == null || world?.DataModelPermissions == null || who == null || who.IsHost)
            return false;
        foreach (var marker in OwnParts.Components<ItemProtection>(slot))
        {
            if (ReferenceEquals(marker.Slot, slot) || !(export ? marker.BlocksExport : marker.BlocksSaveCopy))
                continue;
            bool owns = marker.OwnerKey is { } key
                ? PermissionEngine.IsKeyOf(who, key)
                : who.HoldsByte(marker.Slot.ReferenceID.GetUserByte());
            if (owns)
                continue;
            reason = (export
                ? "ItemProtection.Refused.NotExportable".AsLocale("this object is marked as not exportable")
                : "ItemProtection.Refused.NotCopyable".AsLocale("this object is marked as not copyable")).Resolve();
            return true;
        }
        return false;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var blocked = "Inspector.ItemProtection.Blocked".AsLocale("blocked");
        var allowed = "Inspector.ItemProtection.Allowed".AsLocale("allowed");
        InspectorStats.AddRow(ui, "Inspector.ItemProtection.SaveCopy".AsLocale("Save copy"), BlocksSaveCopy ? blocked : allowed);
        InspectorStats.AddRow(ui, "Inspector.ItemProtection.Export".AsLocale("Export"), BlocksExport ? blocked : allowed);
        InspectorStats.AddRow(ui, "Protection.Inspector.Owner".AsLocale("Owner"),
            "Inspector.ItemProtection.Exempt".AsLocale("always exempt"));
    }
}
