// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Variables;

public enum VariableWriteResult
{
    Success,

    // no scope resolved, or nothing readable under that name and type
    NotFound,

    // that NAME exists in the scope but with a different value type
    TypeMismatch,

    // exists and is readable but nothing registered takes a write, every backing field is read-only or driven
    NotWritable,

    // path or value rejected before any write was tried
    Invalid,
}
