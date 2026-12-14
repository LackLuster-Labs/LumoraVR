// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

// while Holds is true a write landing on the target goes to RefSetHook instead, same as HoldingFieldDrive for values
public class HoldingDriveRef<T> : DriveRef<T> where T : class, IWorldElement
{
    public HoldingDriveRef()
    {
    }

    public HoldingDriveRef(IWorldElement? owner) : base(owner)
    {
    }

    public Func<bool>? Holds { get; set; }

    public override bool IsModificationAllowed => Holds?.Invoke() != true;
}
