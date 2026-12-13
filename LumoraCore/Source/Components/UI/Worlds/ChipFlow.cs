// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class ChipFlow
{
    private const float ChipGap = 6f;

    public readonly Slot Root;
    private readonly BrowserParts _parts;
    private readonly List<Chip> _chips = new();
    private int _count;

    public ChipFlow(BrowserParts parts, Slot parent, string name)
    {
        _parts = parts;
        Root = parent.AddSlot(name);
        Root.AttachComponent<RectTransform>();
        var wrap = Root.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = wrap.LineSpacing.Value = ChipGap;
    }

    public bool Apply(IReadOnlyList<(string Text, color Fill, color Ink)> chips)
    {
        bool resized = _count != chips.Count;
        while (_chips.Count < chips.Count)
            _chips.Add(_parts.AddChip(Root, string.Empty, DashTheme.Field, DashTheme.TextDim, 60f));
        for (int i = chips.Count; i < _count; i++)
            BrowserParts.SetActive(_chips[i].Root, false);
        for (int i = 0; i < chips.Count; i++)
        {
            var chip = _chips[i];
            BrowserParts.SetActive(chip.Root, true);
            var (text, fill, ink) = chips[i];
            bool changed = chip.Text.Content.Value != text;
            chip.Set(text, fill, ink);
            if (!changed)
                continue;
            float width = MathF.Max(40f, text.Length * 6.6f + 20f);
            var size = chip.Root.GetComponent<LayoutElement>()!;
            resized |= size.PreferredWidth.Value != width;
            BrowserParts.SetFloat(size.MinWidth, width);
            BrowserParts.SetFloat(size.PreferredWidth, width);
        }
        _count = chips.Count;
        BrowserParts.SetActive(Root, _count > 0);
        return resized;
    }
}
