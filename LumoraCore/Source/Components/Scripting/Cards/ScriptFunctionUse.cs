// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

internal enum ScriptFunctionUse
{
    // the call itself, the picked Function becomes its target
    Card,
    // the function input named in ScriptDrawerState.Port
    Port,
    // copies only its inputs and outputs
    Shape,
}
