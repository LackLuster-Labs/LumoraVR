// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Utility;

// Panel presses run on the pressing peer. World-made saved panels edit world content for users allowed to touch it;
// user-made saved panels use the maker context via EnterControlUse. Physical presses run on authority as the control author.
public abstract class ButtonAction : Component, IPressReceiver
{
    public void OnPressed(in PressEvent press)
    {
        try
        {
            Pressed(press.Actor);
        }
        catch (System.UnauthorizedAccessException)
        {
            // the gate logged it and the presser gets told, a refused press is no fault of this component
        }
    }

    protected abstract void Pressed(User? actor);
}
