// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// worn clears when the headset comes off or the runtime menu covers the view. battery -1 if unreported
[Node("Input/Headset/Headset", Capability.Input, Description = "Reads whether the person here is in VR rather than at a desktop, whether the headset is active, and its battery level when available.",
    Keywords = "vr mode, hmd, headset worn, desktop mode, headset, is vr")]
[FormerName("InVR")]
public sealed class HeadsetState : ReadNode
{
    [return: Port("vr")]
    public static bool Run(ScriptContext ctx, out bool worn, out float battery)
    {
        worn = false;
        battery = -1f;
        var input = ScriptInput.Of(ctx);
        if (input == null || !input.IsVRActive)
            return false;
        worn = input.IsHeadsetFocused;
        float level = input.HeadDevice?.BatteryLevel ?? -1f;
        battery = level >= 0f && float.IsFinite(level) ? System.Math.Min(level, 1f) : -1f;
        return true;
    }
}
