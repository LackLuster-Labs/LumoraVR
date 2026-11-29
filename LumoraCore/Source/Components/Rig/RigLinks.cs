// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.Rig;

// World position depends on ancestor translations and rotations; world rotation depends only on rotations. Stop at slots written by the same rig step.
public sealed class RigLinks
{
    internal readonly List<(Slot Slot, bool Position, bool Rotation, bool World)> Reads = new();
    internal readonly List<(Slot Slot, bool Position, bool Rotation, bool World)> Writes = new();

    public void Read(Slot? slot) => AddRead(slot, true, true, true);

    public void ReadPosition(Slot? slot) => AddRead(slot, true, false, true);

    public void ReadRotation(Slot? slot) => AddRead(slot, false, true, true);

    public void ReadLocal(Slot? slot) => AddRead(slot, true, true, false);

    public void Write(Slot? slot) => AddWrite(slot, true, true, true);

    public void WritePosition(Slot? slot) => AddWrite(slot, true, false, true);

    public void WriteRotation(Slot? slot) => AddWrite(slot, false, true, true);

    public void WriteLocal(Slot? slot) => AddWrite(slot, true, true, false);

    private void AddRead(Slot? slot, bool position, bool rotation, bool world)
    {
        if (slot is { IsDestroyed: false })
            Reads.Add((slot, position, rotation, world));
    }

    private void AddWrite(Slot? slot, bool position, bool rotation, bool world)
    {
        if (slot is { IsDestroyed: false })
            Writes.Add((slot, position, rotation, world));
    }

    internal void Clear()
    {
        Reads.Clear();
        Writes.Clear();
    }
}
