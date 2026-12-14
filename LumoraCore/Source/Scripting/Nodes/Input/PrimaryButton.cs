// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// right hand unless right is off, on desktop the right hand is mouse and keyboard. jump has no hand, right does nothing there
// held, plus whether it went down or up this frame
[Node("Input/Actions/Action", Capability.Input, Description = "An action as its bindings have it, held, plus whether it went down or up this frame. Primary, Grab and Secondary belong to a hand: Primary is the trigger or the left mouse button, Grab the grip or the right mouse button. Jump belongs to no hand.",
    Keywords = "action, binding, primary input, use button, secondary input, grab input, grip, jump input")]
[FormerName("SecondaryButton", Values = "action=\"Secondary\"")]
[FormerName("GrabButton", Values = "action=\"Grab\"")]
[FormerName("JumpButton", Values = "action=\"Jump\"")]
public sealed class PrimaryButton : ReadNode
{
    [return: Port("held")]
    public static bool Run(ScriptContext ctx, out bool pressed, out bool released, bool right = true, ActionButton action = ActionButton.Primary)
    {
        pressed = false;
        released = false;
        var actions = ScriptInput.Of(ctx)?.Actions;
        var side = right ? Chirality.Right : Chirality.Left;
        var bound = action switch
        {
            ActionButton.Primary => actions?.Interaction(side).Primary,
            ActionButton.Secondary => actions?.Interaction(side).Secondary,
            ActionButton.Grab => actions?.Interaction(side).Grab,
            ActionButton.Jump => actions?.Locomotion.Jump,
            _ => null,
        };
        if (bound == null)
            return false;
        pressed = bound.Pressed;
        released = bound.Released;
        return bound.Held;
    }
}
