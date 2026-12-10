// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.WorldBrowsing;

// why a press on join would fail, known before pressing -xlinka
public enum JoinBlock
{
    None,
    AlreadyHere,
    Full,
    DifferentVersion,
    NeedsAge,
    NoAddress,
}
