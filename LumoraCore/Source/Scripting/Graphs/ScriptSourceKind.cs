// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

public enum ScriptSourceKind : byte
{
    HoverEnter,
    HoverExit,
    Click,
    EditStart,
    EditChange,
    EditEnd,
    EditSubmit,
    Received,
    ToolPrimaryDown,
    ToolPrimaryUp,
    ToolSecondaryDown,
    ToolSecondaryUp,
    PressBegin,
    PressHold,
    PressEnd
}
