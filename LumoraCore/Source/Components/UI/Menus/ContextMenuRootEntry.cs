// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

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

    // plate colour and word colour, white = none like on ContextMenuEntry
    public readonly Sync<colorHDR> Tint     = new();
    public readonly Sync<colorHDR> TextTint = new();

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
        Tint.Value      = colorHDR.White;
        TextTint.Value  = colorHDR.White;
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
            Personal  = true,
        };
        // without this a tint changed while the ring is open doesnt show
        item.Refresh = Paint;
        Paint(item);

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

    private bool Paint(ContextMenuItem item)
    {
        if (IsDestroyed)
            return false;
        var paint = ContextMenuPaint.Chosen(Tint.Value);
        var ink = ContextMenuPaint.Chosen(TextTint.Value);
        if (item.Paint == paint && item.Ink == ink)
            return false;
        item.Paint = paint;
        item.Ink = ink;
        return true;
    }

    public void Invoke()
    {
        if (!IsEnabled.Value) return;
        if (IsToggle.Value) IsToggled.Value = !IsToggled.Value;
        Pressed?.Invoke(ToMenuItem());
    }
}
