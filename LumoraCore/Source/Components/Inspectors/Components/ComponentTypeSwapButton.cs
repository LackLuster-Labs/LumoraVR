// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class ComponentTypeSwapButton : Component
{
    public readonly SyncRef<Component> Target;

    public ComponentTypeSwapButton()
    {
        Target = new SyncRef<Component>(this);
    }

    [SyncMethod]
    public void OnPressed(Button button, UIInteractionContext context)
    {
        var target = Target.Target;
        if (target == null || target.IsDestroyed || target.Slot == null)
            return;

        // anchor on the panels slot not the buttons, a buttons canvas space scale means something else entirely
        var anchor = Slot.GetComponentInParents<UI.PanelShell>()?.Slot ?? target.Slot;
        var owner = Slot.GetComponentInParents<SceneInspectorPanel>();
        ComponentSelectorPanel.SpawnForSwap(anchor, target, owner);
    }
}
