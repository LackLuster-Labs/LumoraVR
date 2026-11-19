// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

// hands its field over the moment any other link wants it, see LinkManager.TryGrant
public interface IYieldingLink
{
}

// the field's own value while a link only shows something over it. saves and joiners get this one
public interface IKeepsStoredValue<T>
{
    T Stored { get; set; }
}

// yield local display control to any other driver while retaining the underlying saved value - xlinka
public sealed class YieldingDrive<T> : FieldDrive<T>, IYieldingLink, IKeepsStoredValue<T>
{
    public T Stored { get; set; } = default!;

    // null when something already holds the field or the grant did not come through
    public static YieldingDrive<T>? Over(SyncField<T>? field, IWorldElement owner, T stored)
    {
        var world = owner?.World;
        if (field == null || field.IsDestroyed || owner!.IsDestroyed || world?.ReferenceController == null || field.ActiveLink != null)
            return null;
        YieldingDrive<T> drive;
        using (world.ReferenceController.LocalAllocationScope())
        {
            drive = new YieldingDrive<T>();
            drive.LocalValueOnly = true;
            drive.MarkNonPersistent();
            drive.Initialize(world, owner);
            drive.EndInitPhase();
        }
        drive.Stored = stored;
        drive.DriveTarget(field);
        if (drive.IsLinkValid)
            return drive;
        drive.Dispose();
        return null;
    }

    // the field gets its own value back, unless another drive took it meanwhile
    public void LetGo()
    {
        if (IsLinkValid)
            SetValue(Stored);
        Dispose();
    }
}
