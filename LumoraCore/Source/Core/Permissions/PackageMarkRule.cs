// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Security;
using Lumora.Warden;

namespace Lumora.Core;

// the mark a locked package leaves is written and removed by its maker alone, the host included. destroying the whole
// thing it sits on is fine
internal sealed class PackageMarkRule : IDataModelPermissionRule
{
    public DataModelPermissionResult Evaluate(in DataModelPermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;
        if ((request.Action & PermissionAction.Mutation) == 0 || Touched(in request) is not { } mark || string.IsNullOrEmpty(mark.Maker.Value))
            return DataModelPermissionResult.Abstain;
        if (mark.IsMadeBy(actor is User user ? ItemSeals.AccountOf(user) : actor.AccountKey))
            return DataModelPermissionResult.Abstain;
        reason = "only whoever made the package can change or remove its mark";
        return DataModelPermissionResult.Deny;
    }

    private static PackageMark? Touched(in DataModelPermissionRequest request)
    {
        if ((request.Parent as PackageMark ?? request.Target as PackageMark) is { } mark)
            return mark;
        if ((request.Action & (PermissionAction.Destroy | PermissionAction.CollectionRemove)) != 0 && request.Key is RefID id
            && request.World is World world)
            return world.ReferenceController?.GetObjectOrNull(in id) as PackageMark;
        return null;
    }
}
