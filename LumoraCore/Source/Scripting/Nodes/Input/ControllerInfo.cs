// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Controllers/Controller Info", Capability.Input,
    Description = "A VR controller's availability, tracking, device profile, battery and supported controls. Controller is the profile's own name for it, like index_controller or frame_controller_valve, with its maker in vendor, and buttons lists the names Controller Button takes for it, comma separated. A controller that came out after this build still gives its name, its buttons stay empty. User unwired reads this machine's, so in a flow on the host, the host's. Wire User to read that person's from any machine.",
    Keywords = "controller type, which controller, controller model, interaction profile, button names, layout")]
public sealed class ControllerInfo : ReadNode
{
    [return: Port("present")]
    public static bool Run(ScriptContext ctx, out bool tracked, out string profile, out float battery, out bool faceButtons,
        out bool forceSensor, out string controller, out string vendor, out string buttons, bool right = true, [TellsUnwired] User? user = null)
    {
        var seen = ScriptControllers.Read(ctx, user, right);
        bool present = seen.Has(ControllerSample.Present);
        tracked = seen.Has(ControllerSample.Tracked);
        profile = present ? ScriptControllers.Profile(ctx, user, right) : string.Empty;
        battery = seen.Battery;
        faceButtons = seen.Has(ControllerSample.FaceButtons);
        forceSensor = seen.Has(ControllerSample.ForceSensor);
        (vendor, controller) = ControllerLayouts.Split(profile);
        buttons = ControllerLayouts.Names(profile, right);
        return present;
    }
}
