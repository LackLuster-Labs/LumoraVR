// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// wearer only, an avatar held or standing in the world also hangs under a user root -xlinka
[ComponentCategory("Users/Avatar")]
public class AvatarMenu : ContextMenuOffer
{
    public readonly Sync<string> Label;

    private static readonly float[] WedgeFill = { 0.18f, 0.20f, 0.32f, 0.92f };
    private static readonly float[] FolderFill = { 0.16f, 0.17f, 0.27f, 0.92f };
    private static readonly float[] OffFill = { 0.14f, 0.14f, 0.20f, 0.92f };
    private static readonly float[] OnFill = { 0.24f, 0.46f, 0.36f, 0.95f };

    public AvatarMenu()
    {
        Label = new Sync<string>(this, "Avatar");
    }

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        var form = OwnParts.Above<AvatarForm>(Slot);
        var wearer = form?.Wearer;
        if (wearer == null || World?.LocalUser == null || !ReferenceEquals(wearer.ActiveUser, World.LocalUser))
            return;

        var controls = OwnParts.Components<Component>(form!.Slot)
            .Where(c => c is AvatarToggle or AvatarSlider or AvatarPad && c.Enabled.Value && AvatarToggle.BelongsTo(c, form)).ToList();
        if (controls.Count == 0)
            return;

        var label = string.IsNullOrEmpty(Label.Value) ? "Avatar" : Label.Value;
        var menu = new ContextMenuPage(label);
        foreach (var control in controls)
        {
            if (control is AvatarSlider slider)
            {
                AddSlider(menu, slider);
                continue;
            }
            if (control is AvatarPad pad)
            {
                AddPad(menu, pad);
                continue;
            }
            var toggle = (AvatarToggle)control;
            var target = menu;
            foreach (var folder in toggle.Folders)
                target = target.GetOrAddSubPage(folder, FolderFill, personal: true);
            bool on = toggle.Holder.State.Value;
            var picked = toggle;
            var plate = new ContextMenuItem
            {
                Label = toggle.Label,
                Personal = true,
                FillColor = on ? OnFill : OffFill,
                IconAsset = toggle.Icon.Target,
                IsToggle = true,
                IsToggled = on,
                KeepsOpen = true,
                OnPressed = _ => { if (!picked.IsDestroyed) picked.Set(!picked.Holder.State.Value); },
                Refresh = item =>
                {
                    if (picked.IsDestroyed || item.IsToggled == picked.Holder.State.Value)
                        return false;
                    item.IsToggled = picked.Holder.State.Value;
                    item.FillColor = item.IsToggled ? OnFill : OffFill;
                    return true;
                },
            };
            // momentary = on while the plate is held
            if (toggle.Momentary.Value)
                plate.OnButton = (_, button, _) => { if (!picked.IsDestroyed) picked.Press(button); };
            target.AddItem(plate);
        }
        Hues(menu);

        page.AddItem(new ContextMenuItem
        {
            Colour = RingColour.Avatar,
            IconPath = "avatar",
            Label = label,
            Hint = RingHints.Avatar.Resolve(),
            FillColor = WedgeFill,
            SubPage = menu,
            Group = ContextMenuGroup.Self,
        });
    }

    // a name hashes to a colour and two plates on one page can land on the same. the first keeps it and the later
    // ones take the next colour nobody on the page has, so a plate that never clashed keeps its own -xlinka
    private static void Hues(ContextMenuPage page)
    {
        var used = new HashSet<int>();
        var clashed = new List<(ContextMenuItem Item, int Hue)>();
        foreach (var item in page.Items)
        {
            int hue = item.Colour ?? ActionColour.FromName(item.Label.Split(':')[0].Trim());
            if (used.Add(hue))
                item.Colour = hue;
            else
                clashed.Add((item, hue));
            if (item.SubPage != null)
                Hues(item.SubPage);
        }
        foreach (var (item, first) in clashed)
        {
            int hue = first;
            for (int step = 0; step < ActionColour.Count && used.Contains(hue); step++)
                hue = (hue + 1) % ActionColour.Count;
            used.Add(hue);
            item.Colour = hue;
        }
    }

    private static void AddSlider(ContextMenuPage menu, AvatarSlider slider)
    {
        var target = menu;
        foreach (var folder in slider.Folders)
            target = target.GetOrAddSubPage(folder, FolderFill, personal: true);
        target.AddItem(new ContextMenuItem
        {
            Label = slider.Label,
            Personal = true,
            FillColor = OffFill,
            IconAsset = slider.Icon.Target,
            ReadValue = () => slider.IsDestroyed ? 0f : slider.Current,
            WriteValue = value => { if (!slider.IsDestroyed) slider.Set(value); },
            DialOpen = open => { if (!slider.IsDestroyed && slider.Open.Value != open) slider.Open.Value = open; },
            DefaultValue = slider.Holder.Default.Value,
            Refresh = item =>
            {
                bool usable = !slider.IsDestroyed && slider.Enabled.Value;
                if (item.IsEnabled == usable)
                    return false;
                item.IsEnabled = usable;
                return true;
            },
        });
    }

    private static void AddPad(ContextMenuPage menu, AvatarPad pad)
    {
        var target = menu;
        foreach (var folder in pad.Folders)
            target = target.GetOrAddSubPage(folder, FolderFill, personal: true);
        target.AddItem(new ContextMenuItem
        {
            Label = pad.Label,
            Personal = true,
            FillColor = OffFill,
            IconAsset = pad.Icon.Target,
            Pad = new ContextMenuPad
            {
                Read = () => pad.IsDestroyed ? float2.Zero : pad.Position,
                Write = at => { if (!pad.IsDestroyed) pad.Set(at); },
                FourWay = pad.FourWay.Value,
                Labels = pad.Labels,
                Min = pad.Min,
                Max = pad.Max,
            },
            DialOpen = open => { if (!pad.IsDestroyed && pad.Open.Value != open) pad.Open.Value = open; },
            Refresh = item =>
            {
                bool usable = !pad.IsDestroyed && pad.Enabled.Value;
                if (item.IsEnabled == usable)
                    return false;
                item.IsEnabled = usable;
                return true;
            },
        });
    }
}
