// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Utility;

// Preserves the original presser. Relay cycles stop after the first visit.
[ComponentCategory("Utility/Buttons")]
public sealed class PressRelay : Component, IPressReceiver, IButtonPressReceiver
{
    public readonly SyncRef<Slot> Target;

    private bool _relaying;

    public PressRelay()
    {
        Target = new SyncRef<Slot>(this);
    }

    public void OnPressed(in PressEvent press)
    {
        var target = Target.Target;
        if (_relaying || target == null || target.IsDestroyed || ReferenceEquals(target, Slot))
            return;
        _relaying = true;
        try
        {
            // a physical controls press runs in its authors scope so it reaches only that authors receivers there too
            new PressEvent(press.Source, press.Actor, press.Point).Send(target, sameAuthor: press.Source is Touch.TouchControl);
        }
        finally
        {
            _relaying = false;
        }
    }

    public void OnButtonPressed(Button button, in UIInteractionContext context)
    {
        var target = Target.Target;
        if (_relaying || target == null || target.IsDestroyed || ReferenceEquals(target, Slot))
            return;
        _relaying = true;
        try
        {
            foreach (var component in target.GetComponents<Component>())
            {
                if (component is not IButtonPressReceiver receiver || component.IsDestroyed || !component.Enabled.Value)
                    continue;
                try
                {
                    using (PressEvent.SameMaker(button, component) ? default : Lumora.Warden.PermissionEngine.PauseControlUse())
                        receiver.OnButtonPressed(button, in context);
                }
                catch (System.Exception ex)
                {
                    Logging.Logger.Error($"PressRelay: a press receiver on '{target.Name.Value}' threw: {ex.Message}");
                }
            }
        }
        finally
        {
            _relaying = false;
        }
    }
}
