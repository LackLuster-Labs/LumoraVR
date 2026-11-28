// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageProgramSlot
{
    public uint Address { get; init; }
    public string? Name { get; set; }
    public string Type { get; set; } = string.Empty;
    public PackageProgramValue Value { get; set; } = PackageProgramValue.Null;
    public bool Exported { get; set; }

    // 0 none, 1 linear, 2 smooth when the field is synced, -1 when it is not
    public int Sync { get; set; } = -1;

    public override string ToString() => (Name ?? "#" + Address) + ": " + Type + " = " + Value;
}
