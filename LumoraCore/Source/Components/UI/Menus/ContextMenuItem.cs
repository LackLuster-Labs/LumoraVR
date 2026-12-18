// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// polar layout, AngleStart + ArcLength in degrees = arc position
// RadiusStart + Thickness in pixels = inner and outer radius
public class ContextMenuItem
{
    public string Label { get; set; } = "";

    public string? Detail { get; set; }

    // res:// path to an icon Texture2D. null = no icon
    public string? IconPath { get; set; }

    // world texture for the icon, wins over IconPath
    public IAssetProvider<TextureAsset>? IconAsset { get; set; }

    // label already went through ContextMenuEntry.Sanitize, its colour and emphasis tags are honoured
    public bool SafeMarkup { get; set; }

    // RGBA 0-1
    public float[] FillColor { get; set; } = { 0.12f, 0.12f, 0.12f, 0.9f };

    // slice painted in FillColor (sRGB), for colour pickers. every other one takes its colour from Colour
    public bool Swatch { get; set; }

    // slice colour set by content, linear and used exactly as is. words go dark or light to read on it
    // null = ours from Colour, or a steady one from the label
    public color? Paint { get; set; }

    // colour for words and icon set by content, null = picked to read on the slice
    public color? Ink { get; set; }

    // what the slice says when the whole Label is more than it needs, a toggle whose label repeats its state or an undo
    // that names the step. the hub still says all of Label
    public string? Word { get; set; }

    // with Word, a values number on a smaller line under it
    public string? Reading { get; set; }

    // one short line for the hub saying what it does, plain words, up to about 40 letters, no full stop. Detail is about
    // what its on right now and goes first
    public string? Hint { get; set; }

    // comes from content, so we never guess one of our icons for its label
    public bool Personal { get; set; }

    // root ring position, see ContextMenuGroup
    public ContextMenuGroup Group { get; set; } = ContextMenuGroup.Content;

    // RingColour index, the same wherever this action shows. null = a steady one from the label
    public int? Colour { get; set; }

    // destroys, removes or leaves, the only items drawn red
    public bool Destructive { get; set; }

    public bool IsEnabled { get; set; } = true;

    public bool IsToggle { get; set; } = false;

    // only meaningful when IsToggle is true
    public bool IsToggled { get; set; } = false;

    // with IsToggle, one of a set where only one is in use, a dot instead of the switch
    public bool IsChoice { get; set; }

    // key of the page a press goes to, a content entry's Opens slot. how the ring spots content bringing its own back
    public object? OpensKey { get; set; }

    // 0..1 value turned, not pressed. with both set, pressing opens a dial that writes live as the pointer or stick goes round
    public Func<float>? ReadValue { get; set; }

    public Action<float>? WriteValue { get; set; }

    // dial mark for the default value, null = no mark
    public float? DefaultValue { get; set; }

    // share of the range a value counts from, 0.5 for one that runs both ways from the middle. null = the low end
    public float? ZeroAt { get; set; }

    // what the dial has at either end, null = 0 and 100
    public (string Low, string High)? Ends { get; set; }

    // true when this item's dial or pad opens, false when it closes, however it closes
    public Action<bool>? DialOpen { get; set; }

    public bool IsValue => ReadValue != null && WriteValue != null;

    // 2D position on a square, set by dragging a dot. with Read and Write set, pressing opens the pad and writes
    // while the dot moves
    public ContextMenuPad? Pad { get; set; }

    public bool IsPad => Pad is { Read: not null, Write: not null };

    // null for label only items that do nothing
    public Action<ContextMenuItem>? OnPressed { get; set; }

    // if set, pressing opens this sub-page and OnPressed doesn't fire
    public ContextMenuPage? SubPage { get; set; }

    // press as a real ring button press, for items whose slot has press listeners. wins over OnPressed
    public Action<ContextMenuSystem, Button, UIInteractionContext>? OnButton { get; set; }

    public bool KeepsOpen { get; set; }

    // press opens a page built only on press, so there's no SubPage to show
    public bool OpensPage { get; set; }

    // every frame while shown, true when label, colour, icon or state changed
    public Func<ContextMenuItem, bool>? Refresh { get; set; }

    // polar coordinate layout, set by ContextMenuPage.LayoutItems

    // degrees, 0 = right, increases clockwise
    public float AngleStart { get; internal set; }

    // degrees
    public float ArcLength { get; internal set; }

    // pixels, distance from center to the inner arc edge
    public float RadiusStart { get; set; } = 42.5f;

    // pixels, inner-to-outer arc width
    public float Thickness { get; set; } = 42.5f;

    public float AngleEnd     => AngleStart + ArcLength;
    public float AngleMiddle  => AngleStart + ArcLength * 0.5f;
    public float RadiusEnd    => RadiusStart + Thickness;
    public float RadiusMiddle => RadiusStart + Thickness * 0.5f;
}

public class ContextMenuPage
{
    // shown in the center circle
    public string Title { get; set; } = "";

    // what the page lists from the world. opening a page with the same key as one further back goes back to it
    public object? Key { get; set; }

    public List<ContextMenuItem> Items { get; } = new();

    // set when the page is this item's dial or pad, not a ring
    public ContextMenuItem? Dial { get; set; }

    // the first ring, opened by a press on nothing. entries keep their places on it
    internal bool IsRoot { get; set; }

    // ring puts its own Back on a page it went into, off for a page whose own item already goes back
    public bool ShowsBack { get; set; } = true;

    // degrees, gap between adjacent items
    public float SeparationAngle { get; set; } = 6f;

    public ContextMenuPage(string title = "") => Title = title;

    public ContextMenuPage AddItem(ContextMenuItem item)
    {
        Items.Add(item);
        return this;
    }

    // created on first use so sources adding to one topic share the entry
    public ContextMenuPage GetOrAddSubPage(string label, float[] fillColor, bool personal = false, int? colour = null, string? hint = null)
    {
        foreach (var existing in Items)
        {
            if (existing.SubPage != null && existing.Label == label)
                return existing.SubPage;
        }
        var subPage = new ContextMenuPage(label);
        Items.Add(new ContextMenuItem
        {
            Label = label,
            FillColor = fillColor,
            Personal = personal,
            Colour = colour,
            Hint = hint,
            SubPage = subPage,
        });
        return subPage;
    }

    public ContextMenuPage AddItem(string label, Action<ContextMenuItem> onPressed,
                                   string? iconPath = null)
    {
        Items.Add(new ContextMenuItem
        {
            Label     = label,
            OnPressed = onPressed,
            IconPath  = iconPath,
        });
        return this;
    }

    // even split round 360 with SeparationAngle gaps. call before passing the page to ContextMenuView
    public void LayoutItems()
    {
        if (Items.Count == 0) return;

        // one item = the whole ring
        float separation = Items.Count > 1 ? SeparationAngle : 0f;
        float totalGap  = separation * Items.Count;
        float available = 360f - totalGap;
        float slice     = available / Items.Count;

        // from nine oclock clockwise = left, top, right, bottom
        float angle = 180f;
        foreach (var item in Items)
        {
            item.AngleStart = angle + separation * 0.5f;
            item.ArcLength  = slice;
            angle += slice + separation;
        }
    }
}
