// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

public enum ScriptFlowOutcome : byte
{
    // an exit that means neither success nor failure, a branch or an event
    Passed,
    Worked,
    Failed
}
