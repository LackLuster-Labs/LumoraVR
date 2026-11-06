// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.ArtNet;

// universes are full Port-Addresses either direction. Protocol is the port's low six bits, 0 for DMX512
// status bytes raw as sent
public readonly record struct ArtNetPort(bool Outputs, bool Inputs, int Protocol, int OutputUniverse, int InputUniverse, int GoodOutput, int GoodInput, int GoodOutputB)
{
    public bool IsOutputting => (GoodOutput & 0x80) != 0;

    public bool IsMerging => (GoodOutput & 0x08) != 0;

    // clear = highest takes precedence, default
    public bool MergesLatest => (GoodOutput & 0x02) != 0;

    public bool UsesSacn => (GoodOutput & 0x01) != 0;

    public bool InputHasData => (GoodInput & 0x80) != 0;

    public bool InputDisabled => (GoodInput & 0x08) != 0;
}
