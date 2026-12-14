// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public class HoldingFieldDrive<T> : FieldDrive<T>
{
    public HoldingFieldDrive()
    {
    }

    public HoldingFieldDrive(IWorldElement? owner) : base(owner)
    {
    }

    public Func<bool>? Holds { get; set; }

    public override bool IsModificationAllowed => Holds?.Invoke() != true;
}
