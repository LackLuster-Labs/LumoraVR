// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Networking.Sync;
using Lumora.Warden;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public static class WorldConfigEdit
{
    [ThreadStatic]
    private static int _depth;

    public static bool IsOpen => _depth > 0;

    public static IDisposable Enter()
    {
        _depth++;
        return Scope.Instance;
    }

    private sealed class Scope : IDisposable
    {
        internal static readonly Scope Instance = new();

        public void Dispose()
        {
            if (_depth > 0)
                _depth--;
        }
    }
}

public static class WorldConfigLock
{
    public static bool IsConfigComponentType(Type? type)
        => type != null && (type == typeof(WorldSettings) || type == typeof(WorldPermissionConfig));

    public static bool IsConfigComponent(object? candidate)
        => candidate is WorldSettings or WorldPermissionConfig;

    public static bool IsRootConfigComponent(object? candidate)
    {
        if (candidate is not Component component || !IsConfigComponent(component))
            return false;
        var world = component.World;
        var slot = component.Slot;
        return world != null && slot != null && ReferenceEquals(slot, world.RootSlot);
    }

    // removing, destroying or detaching the root pair is refused. teardown is exempt, the world takes its root down
    // with it
    // so is an instance the single-instance guard already invalidated, it's a duplicate that never counted
    public static bool RefusesRemoval(object? candidate)
    {
        if (!IsRootConfigComponent(candidate))
            return false;
        if (WorldConfigEdit.IsOpen)
            return false;
        var component = (Component)candidate!;
        if (!component.IsValid)
            return false;
        var world = component.World;
        if (world == null || world.IsDestroyed || world.IsDisposed)
            return false;
        return true;
    }

    // a config component off the world root came from a copied item, pasted graph or crafted save
    // it removes itself, no throw, so the load or duplicate carrying it still completes
    public static bool IsMisplaced(Component? component)
    {
        if (component == null || component.IsDestroyed || !IsConfigComponent(component))
            return false;
        var world = component.World;
        if (world == null || world.IsDestroyed || world.RootSlot == null)
            return false;
        return !ReferenceEquals(component.Slot, world.RootSlot);
    }

    public static bool IsLocked(IWorldElement? element)
    {
        if (element is SyncElement { IsConfigLocked: true })
            return true;

        for (int depth = 0; element != null && depth < 8; depth++)
        {
            if (IsConfigComponent(element))
                return true;
            element = (element as Component)?.Slot
                ?? (element as SyncElement)?.Parent
                ?? (element as Worker)?.Parent;
            if (element is Slot)
                return false;
        }
        return false;
    }

    public static bool IsLocked(ISyncMember? member) => IsLocked(member as IWorldElement);
}

internal sealed class WorldConfigProtectionRule : IDataModelPermissionRule
{
    private readonly World _world;

    public WorldConfigProtectionRule(World world) => _world = world;

    public DataModelPermissionResult Evaluate(
        in DataModelPermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;

        if (!request.IsNetwork)
            return DataModelPermissionResult.Abstain;

        if (!TouchesConfig(request))
            return DataModelPermissionResult.Abstain;

        reason = "world configuration is host-authored and cannot be changed by a remote peer";
        return DataModelPermissionResult.Deny;
    }

    private bool TouchesConfig(in DataModelPermissionRequest request)
    {
        if (Names(request.Member) || Names(request.Target) || Names(request.Parent))
            return true;

        // component add/remove is a write on the slots component collection keyed by component id
        // so the key is the whole subject
        if (request.Key is RefID key && !key.IsNull)
            return WorldConfigLock.IsConfigComponent(_world.ReferenceController?.GetObjectOrNull(key));

        return false;
    }

    private static bool Names(IPermissionTarget? target)
        => target is IWorldElement element && WorldConfigLock.IsLocked(element);
}

internal sealed class WorldRootProtectionRule : IDataModelPermissionRule
{
    private readonly World _world;

    public WorldRootProtectionRule(World world) => _world = world;

    public DataModelPermissionResult Evaluate(
        in DataModelPermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;

        if (!request.IsNetwork)
            return DataModelPermissionResult.Abstain;

        var root = _world.RootSlot;
        if (root == null)
            return DataModelPermissionResult.Abstain;

        if (!AimsAtRoot(request, root))
            return DataModelPermissionResult.Abstain;

        reason = "the world root is fixed for the session and cannot be changed by a remote peer";
        return DataModelPermissionResult.Deny;
    }

    private bool AimsAtRoot(in DataModelPermissionRequest request, Slot root)
    {
        const DataModelPermissionAction structural =
            DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove;

        // write aimed at the root slot itself, its destruction included, not at something inside it
        if (ReferenceEquals(request.Target, root))
        {
            if ((request.Action & structural) != 0)
                return true;
            if (ReferenceEquals(request.Member, root.ParentSlotRef))
                return true;
        }

        // removal from the replicated slot collection arrives keyed by RefID so the key is the whole subject
        if ((request.Action & structural) != 0 && request.Key is RefID key && !key.IsNull
            && key == root.ReferenceID)
        {
            return true;
        }

        return false;
    }
}
