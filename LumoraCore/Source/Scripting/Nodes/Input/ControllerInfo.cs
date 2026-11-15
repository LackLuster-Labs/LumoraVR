// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Controllers/Controller Info", Capability.Input,
    Description = "A VR controller's availability, tracking, device profile, battery and supported controls. User unwired reads this machine's, so in a flow on the host, the host's. Wire User to read that person's from any machine.")]
public sealed class ControllerInfo : ReadNode
{
    [return: Port("present")]
    public static bool Run(ScriptContext ctx, out bool tracked, out string profile, out float battery, out bool faceButtons,
        out bool forceSensor, bool right = true, [TellsUnwired] User? user = null)
    {
        var seen = ScriptControllers.Read(ctx, user, right);
        bool present = seen.Has(ControllerSample.Present);
        tracked = seen.Has(ControllerSample.Tracked);
        profile = present ? ScriptControllers.Profile(ctx, user, right) : string.Empty;
        battery = seen.Battery;
        faceButtons = seen.Has(ControllerSample.FaceButtons);
        forceSensor = seen.Has(ControllerSample.ForceSensor);
        return present;
    }
}
