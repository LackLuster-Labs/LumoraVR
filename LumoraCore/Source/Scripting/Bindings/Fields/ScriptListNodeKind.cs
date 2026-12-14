// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

public enum ScriptListNodeKind : byte
{
    Write,
    Read,
    Add,
    InsertAt,
    SetAt,
    RemoveAt,
    Remove,
    RemoveAll,
    Clear,
    GetAt,
    IndexOf,
    Contains,
    Count,
    IsEmpty,
    Reference
}
