// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Drive holds the field; Write sets it on a pulse; Reference exposes the field handle - xlinka
public enum ScriptFieldNodeKind : byte
{
    Drive,
    Write,
    Read,
    Reference
}
