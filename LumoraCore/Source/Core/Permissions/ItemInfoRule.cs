// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Security;
using Lumora.Warden;

namespace Lumora.Core;

// on a sealed thing only the seal's owner edits or removes Item Info, the host, edit consent and licence holders
// included. destroying the whole thing still goes through. runs on every write, keep the cheap checks first -xlinka
internal sealed class ItemInfoRule : IDataModelPermissionRule
{
    private readonly World _world;

    public ItemInfoRule(World world) => _world = world;

    public DataModelPermissionResult Evaluate(in DataModelPermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;
        if ((request.Action & PermissionAction.Mutation) == 0)
            return DataModelPermissionResult.Abstain;
        var info = request.Parent as ItemInfo ?? request.Target as ItemInfo;
        if (info == null && (request.Action & (PermissionAction.Destroy | PermissionAction.CollectionRemove)) != 0 && request.Key is RefID id
            && ItemSeals.CountIn(_world) > 0)
            info = _world.ReferenceController?.GetObjectOrNull(in id) as ItemInfo;
        if (info == null || info.IsBeingMade || ItemSeals.CountIn(_world) == 0)
            return DataModelPermissionResult.Abstain;
        var seal = ItemSeals.SealOf(info.Slot);
        if (seal == null || seal.IsOwnedBy(actor is User user ? ItemSeals.AccountOf(user) : actor.AccountKey))
            return DataModelPermissionResult.Abstain;
        reason = ItemInfoLocale.SealedRefusal.Resolve();
        return DataModelPermissionResult.Deny;
    }
}
