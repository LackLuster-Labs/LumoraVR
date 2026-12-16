// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.UI.Boards;

public abstract partial class WritingSurface
{
    private const double KeepEvery = 2.0;

    private double _nextKeep;

    // entries made by a guest sit in the guests byte. once the guest leaves nobody in a visit only world could
    // change them, so the host makes them again as the boards own with the same key. skipped when the maker of the
    // board itself is gone - xlinka
    private void Keep()
    {
        if (World is not { IsAuthority: true } world || Store.Target is not { IsDestroyed: false } store)
            return;
        double now = world.Time.TotalTime;
        if (now < _nextKeep)
            return;
        _nextKeep = now + KeepEvery;

        if (!HasLeft(store) && !HasLeft(this))
        {
            List<BoardEntry>? left = null;
            foreach (var entry in _entries.Values)
            {
                if (!entry.IsDestroyed && HasLeft(entry))
                    (left ??= new List<BoardEntry>()).Add(entry);
            }
            if (left != null)
            {
                using (world.DataModelPermissions.EnterSystemBypass())
                {
                    foreach (var entry in left)
                        TakeOver(store, entry);
                }
            }
        }

        if (_twins.Count > 0)
        {
            using (world.DataModelPermissions.EnterSystemBypass())
            {
                foreach (var twin in _twins.ToArray())
                {
                    if (!twin.IsDestroyed && Find(twin.Key.Value) is { } other && !ReferenceEquals(other, twin))
                        twin.Key.Value = NewKey();
                }
                _twins.Clear();
            }
        }
    }

    private bool HasLeft(IWorldElement element)
    {
        byte maker = element.ReferenceID.GetUserByte();
        return RefIDConstants.IsValidUserByte(maker) && World!.UserHoldingByte(maker) == null && World.LocalUser?.HoldsByte(maker) != true;
    }

    private static void TakeOver(Slot store, BoardEntry entry)
    {
        var fields = Read(entry.Fields());
        var stamps = Read(entry.Stamps());
        string key = entry.Key.Value;
        var made = Add(store, entry.GetType(), key);
        Put(made.Fields(), fields);
        Put(made.Stamps(), stamps);
        var surface = entry.Surface;
        entry.Slot.Destroy();
        if (surface != null)
            made.Join(surface);
    }
}
