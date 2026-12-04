// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.UI;

// has to sit under UserRoot, scanned and sorted by Priority every time the menu opens
[ComponentCategory("UI/Context Menu")]
public class ContextMenuRootEntry : Component
{

    public readonly Sync<string> Label     = new();
    public readonly Sync<string> IconPath  = new();
    public readonly Sync<bool>   IsEnabled = new();
    public readonly Sync<bool>   IsToggle  = new();
    public readonly Sync<bool>   IsToggled = new();

    public readonly Sync<int>    Priority  = new();

    // when set, pressing navigates into SubPage instead of firing Pressed
    public ContextMenuPage? SubPage { get; set; }

    public event Action<ContextMenuItem>? Pressed;

    public override void OnInit()
    {
        base.OnInit();
        // null and empty label mean the same
        Label.Value     = "";
        IconPath.Value  = "";
        IsEnabled.Value = true;
    }

    public ContextMenuItem ToMenuItem()
    {
        var item = new ContextMenuItem
        {
            Label     = Label.Value,
            IconPath  = string.IsNullOrEmpty(IconPath.Value) ? null : IconPath.Value,
            IsEnabled = IsEnabled.Value,
            IsToggle  = IsToggle.Value,
            IsToggled = IsToggled.Value,
            SubPage   = SubPage,
        };

        if (SubPage == null)
        {
            item.OnPressed = pressedItem =>
            {
                if (IsToggle.Value)
                    IsToggled.Value = !IsToggled.Value;
                Pressed?.Invoke(pressedItem);
            };
        }

        return item;
    }

    public void Invoke()
    {
        if (!IsEnabled.Value) return;
        if (IsToggle.Value) IsToggled.Value = !IsToggled.Value;
        Pressed?.Invoke(ToMenuItem());
    }
}
