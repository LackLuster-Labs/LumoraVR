// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// icons for windows that live in a world. a provider has to sit in the same world as the image using it, so each
// window keeps its own under one slot, one per glyph however many buttons show it - xlinka
internal static class PaneIcons
{
    public const string HolderName = "PaneIcons";
    public const float Size = 20f;
    public const float Inset = 16f;
    public const float Gap = 10f;

    public static ImageProvider Provider(Slot window, string icon)
    {
        var holder = window.FindChild(HolderName, recursive: false) ?? window.AddSlot(HolderName);
        var slot = holder.FindChild(icon, recursive: false);
        var provider = slot?.GetComponent<ImageProvider>();
        if (provider != null)
            return provider;
        slot ??= holder.AddSlot(icon);
        provider = slot.AttachComponent<ImageProvider>();
        provider.URL.Value = new Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        return provider;
    }

    // the window a control belongs to, the closest panel shell above it
    public static Slot? WindowOf(Slot slot)
    {
        var shell = slot.GetComponentInParents<PanelShell>();
        return shell?.Slot;
    }

    public static PaneScrollWatch? ScrollsOf(Slot slot)
    {
        var window = WindowOf(slot);
        if (window == null)
            return null;
        foreach (var component in window.Components)
        {
            if (component is IPaneScrolls owner)
                return owner.Scrolls;
        }
        return null;
    }

    // a glyph at a fixed spot from the left edge, so every row in a column starts its icon at the same x
    public static Image Glyph(Slot host, ImageProvider provider, in color tint, float left = Inset, float size = Size)
    {
        var slot = SettingsUI.Child(host, "Icon", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(left, -size * 0.5f), new float2(left + size, size * 0.5f));
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = provider;
        image.Tint.Value = tint;
        image.PreserveAspect.Value = true;
        return image;
    }

    // same but centred in its host, for an icon on its own
    public static Image Centred(Slot host, ImageProvider provider, in color tint, float size = Size)
    {
        var slot = SettingsUI.Child(host, "Icon", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-size * 0.5f, -size * 0.5f), new float2(size * 0.5f, size * 0.5f));
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = provider;
        image.Tint.Value = tint;
        image.PreserveAspect.Value = true;
        return image;
    }
}
