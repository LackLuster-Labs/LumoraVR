// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// duplicate templates to remap internal references rather than loading the original graph
// keep copies out of their own template subtree - xlinka
public abstract class GrabSpawnerBase : Component
{
    // can be an inactive child of the dispenser
    public readonly SyncRef<Slot> Template;

    // empty = world root
    public readonly SyncRef<Slot> SpawnParent;

    // 0 for no limit.
    public readonly Sync<int> MaxInstances;

    // activates the copy, for templates kept inactive on the shelf
    public readonly Sync<bool> ActivateInstance;

    // enables the copy's grabbable, for templates with grab off on the shelf
    public readonly Sync<bool> EnableGrabbable;

    // copy at the dispenser's pose, not the template's
    public readonly Sync<bool> ResetTemplateTransform;

    public readonly Sync<bool> PersistInstances;

    // copy persists as the template does, PersistInstances is ignored
    public readonly Sync<bool> KeepTemplatePersistence;

    // a copy released within ReturnRadius of the dispenser is destroyed
    public readonly Sync<bool> DestroyOnReturn;

    // in world units
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ReturnRadius;

    private readonly List<GrabSpawnMark> _live = new();

    protected GrabSpawnerBase()
    {
        Template = new SyncRef<Slot>(this);
        SpawnParent = new SyncRef<Slot>(this);
        MaxInstances = new Sync<int>(this, 0);
        ActivateInstance = new Sync<bool>(this, true);
        EnableGrabbable = new Sync<bool>(this, true);
        ResetTemplateTransform = new Sync<bool>(this, true);
        PersistInstances = new Sync<bool>(this, false);
        KeepTemplatePersistence = new Sync<bool>(this, false);
        DestroyOnReturn = new Sync<bool>(this, true);
        ReturnRadius = new Sync<float>(this, 0.25f);
    }

    public int LiveInstances
    {
        get { Prune(); return _live.Count; }
    }

    public bool CanSpawn => DescribeBlock() == null;

    // null when spawning would work
    public Lumora.Core.Localization.LocaleText? DescribeBlock()
    {
        if (IsDestroyed || !Enabled.Value)
            return GrabLocale.Disabled;

        var world = World;
        if (world == null)
            return GrabLocale.NoWorld;

        // mode ceiling binds even with the gate off (local world), so it stays here, not in the domain query
        // neither check applies to the world making its own things on the authority -xlinka
        if (!MakesAsWorld && !AsksWorld)
        {
            if (!world.AllowsItemSpawning)
                return GrabLocale.SpawningOff;
            if (world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false)
                return GrabLocale.MayNotSpawn;
        }

        var template = Template.Target;
        if (template == null || template.IsDestroyed)
            return GrabLocale.NoTemplate;

        if (template.GetComponentInChildren<Grabbable>() == null)
            return GrabLocale.NoGrabbable;

        int max = MaxInstances.Value;
        if (max > 0 && LiveInstances >= max)
            return GrabLocale.LimitReached(max);

        return null;
    }

    // world-owned dispenser, on the authority
    protected bool MakesAsWorld => ReferenceID.IsAuthorityID && World?.IsAuthority == true;

    protected bool AsksWorld => ReferenceID.IsAuthorityID && World is { IsAuthority: false, AllowsWorldEditing: true } world
        && (!world.AllowsItemSpawning || world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false);

    // null when refused. position/rotation only apply with overridePose, false keeps the template's world pose
    protected Grabbable? Spawn(in float3 position, in floatQ rotation, bool overridePose)
    {
        string? blocked = DescribeBlock() is { } line ? Lumora.Core.Localization.LocaleManager.ResolveEnglish(in line)
            : AsksWorld ? "only the authority makes these for you" : null;
        if (blocked != null)
        {
            Logging.Logger.Warn($"GrabSpawner on {ParentHierarchyToString()} refused: {blocked}");
            return null;
        }

        var template = Template.Target;
        var world = World!;
        var parent = SpawnParent.Target;
        // a parent inside the template's subtree would put the copy inside what it copies
        if (parent == null || parent.IsDestroyed || ReferenceEquals(parent, template)
            || parent.IsDescendantOf(template))
            parent = world.RootSlot;
        if (parent == null)
            return null;

        Slot? copy;
        try
        {
            // locked world freezes authority writes too, except authored logic on authored content which this is
            // any other dispenser makes the copy as its user, host included
            using (MakesAsWorld ? world.DataModelPermissions?.EnterAuthoredContentScope(this) : world.EnterSpawnAllocation())
                copy = Stamp(template, parent, position, rotation, overridePose);
        }
        catch (Exception ex)
        {
            // denied write is normal in a world this user can't build in, report it, don't throw into the grip handler
            Logging.Logger.Warn($"GrabSpawner on {ParentHierarchyToString()} could not duplicate: {ex.Message}");
            return null;
        }
        if (copy == null || copy.IsDestroyed)
            return null;

        var grabbable = copy.GetComponentInChildren<Grabbable>();
        if (grabbable == null)
        {
            // template changed since the check. an ungrabbable copy would just get dropped in the world at the hand
            copy.Destroy();
            return null;
        }

        InspectorUndo.Record(this, SlotExistenceUndoBatch.Created(world, new[] { copy }, UndoLocale.Spawn));
        return grabbable;
    }

    private Slot? Stamp(Slot template, Slot parent, in float3 position, in floatQ rotation, bool overridePose)
    {
        var copy = template.Duplicate(parent, preserveGlobalTransform: true);
        if (copy == null || copy.IsDestroyed)
            return copy;

        if (ActivateInstance.Value)
            copy.ActiveSelf.Value = true;
        if (!KeepTemplatePersistence.Value)
            copy.Persistent.Value = PersistInstances.Value;

        if (overridePose || ResetTemplateTransform.Value)
        {
            copy.GlobalPosition = position;
            copy.GlobalRotation = rotation;
        }

        // first grabbable in the copy is the one handed out, enabled on the shelf or not
        var grabbable = copy.GetComponentInChildren<Grabbable>();
        if (grabbable == null)
            return copy;
        if (EnableGrabbable.Value)
            grabbable.Enabled.Value = true;

        var markSlot = grabbable.Slot;
        var mark = markSlot.GetComponent<GrabSpawnMark>() ?? markSlot.AttachComponent<GrabSpawnMark>();
        mark.Source.Target = this;
        mark.Instance.Target = copy;
        return copy;
    }

    internal void RegisterInstance(GrabSpawnMark mark)
    {
        if (mark == null || _live.Contains(mark))
            return;
        _live.Add(mark);
    }

    internal void UnregisterInstance(GrabSpawnMark mark)
    {
        if (mark != null)
            _live.Remove(mark);
    }

    private void Prune()
    {
        for (int i = _live.Count - 1; i >= 0; i--)
        {
            var mark = _live[i];
            if (mark == null || mark.IsDestroyed || mark.Slot == null || mark.Slot.IsDestroyed)
                _live.RemoveAt(i);
        }
    }
}
