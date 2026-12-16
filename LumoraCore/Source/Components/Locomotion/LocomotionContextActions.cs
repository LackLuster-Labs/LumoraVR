// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Localization;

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
            var look = LookOf(module);
            subPage.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Self,
                Label = look.Name,
                Detail = look.Detail,
                IconPath = look.Icon,
                Colour = look.Colour,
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
            Colour = RingColour.Locomotion,
            IconPath = "walk",
            Label = LocomotionLocale.Menu.Resolve(),
            Detail = LocomotionLocale.MenuDetail.Resolve(),
            FillColor = new[] { 0.13f, 0.16f, 0.24f, 0.92f },
            SubPage = subPage,
        });
    }

    // built in modes get a translated name and a description. ones from a world or
    // avatar, or renamed ones, keep their own
    internal static string NameOf(LocomotionModule module) => LookOf(module).Name;

    private static (string Name, string? Detail, string? Icon, int? Colour) LookOf(LocomotionModule module) => module.DisplayName switch
    {
        "Walk" => Ours("Session.Perm.Feature.Walk", "Walk", "Menu.Self.Locomotion.Walk.Detail", "on your feet", "walk", RingColour.Walk),
        "Fly" => Ours("Session.Perm.Feature.Fly", "Fly", "Menu.Self.Locomotion.Fly.Detail", "up, down, anywhere", "flight-stick", RingColour.Fly),
        "Blink" => Ours("Menu.Self.Locomotion.Blink", "Blink", "Menu.Self.Locomotion.Blink.Detail", "jump to where you point", "compass", RingColour.Blink),
        "Noclip" => Ours("Session.Perm.Feature.Noclip", "Noclip", "Menu.Self.Locomotion.Noclip.Detail", "fly, even through walls", "move", RingColour.Noclip),
        "Drag World" => Ours("Menu.Self.Locomotion.DragWorld", "Drag World", "Menu.Self.Locomotion.DragWorld.Detail", "pull yourself along", "worlds", RingColour.DragWorld),
        var other => (other, null, null, null),
    };

    private static (string, string?, string?, int?) Ours(string key, string name, string detailKey, string detail, string icon, int colour)
        => (LocaleText.Keyed(key, name).Resolve(), LocaleText.Keyed(detailKey, detail).Resolve(), icon, colour);
}
