// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;

namespace Lumora.Core.Components;

[ComponentCategory("Users/Locomotion")]
public class LocomotionContextActions : ContextMenuOffer
{
    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        // local user only
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        // VR hand with a tool shows the tool's actions instead. desktop has one pointer so it keeps these
        if (Engine.Current?.InputInterface?.IsVRActive == true && context?.HandHasTool(Slot?.ActiveUserRoot?.Slot) == true)
            return;

        var locomotion = Slot?.ActiveUserRoot?.GetRegisteredComponent<LocomotionController>()
                         ?? Slot?.ActiveUserRoot?.Slot?.GetComponent<LocomotionController>();
        if (locomotion == null || locomotion.Modules.Count == 0)
            return;

        // modules go one level down, root has one "Locomotion" entry that opens the picker
        var subPage = new ContextMenuPage(LocomotionLocale.Menu.Resolve());
        foreach (var module in locomotion.Modules)
        {
            if (module == null || module.IsDestroyed)
                continue;
            if (string.IsNullOrEmpty(module.DisplayName) || module.DisplayName == "None")
                continue;

            bool isActive = ReferenceEquals(locomotion.ActiveModule, module);
            var captured = module;
            subPage.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Self,
                Label = module.DisplayName,
                IsToggle = true,
                IsChoice = true,
                IsToggled = isActive,
                KeepsOpen = true,
                FillColor = new[] { 0.13f, 0.16f, 0.24f, 0.92f },
                OnPressed = _ => locomotion.ActivateModule(captured),
                Refresh = item =>
                {
                    bool active = !locomotion.IsDestroyed && ReferenceEquals(locomotion.ActiveModule, captured);
                    if (item.IsToggled == active)
                        return false;
                    item.IsToggled = active;
                    return true;
                },
            });
        }

        if (subPage.Items.Count == 0)
            return;

        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Self,
            Colour = ActionColour.Locomotion,
            Label = LocomotionLocale.Menu.Resolve(),
            FillColor = new[] { 0.13f, 0.16f, 0.24f, 0.92f },
            SubPage = subPage,
        });
    }
}
