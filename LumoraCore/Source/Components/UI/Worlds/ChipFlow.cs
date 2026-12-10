// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

// a line of chips each sized to its word, left to right, repinned only when the words change
internal sealed class ChipFlow
{
    private const float ChipGap = 6f;

    public readonly Slot Root;
    private readonly BrowserParts _parts;
    private readonly List<Chip> _chips = new();
    private readonly List<string> _words = new();
    private string _key = string.Empty;

    public ChipFlow(BrowserParts parts, Slot parent, string name)
    {
        _parts = parts;
        Root = parent.AddSlot(name);
        Root.AttachComponent<RectTransform>();
        BrowserParts.Height(Root, DashTheme.ChipHeight);
    }

    public IReadOnlyList<string> Words => _words;

    public void Apply(IReadOnlyList<(string Text, color Fill, color Ink)> chips)
    {
        var key = new StringBuilder();
        foreach (var (text, fill, ink) in chips)
            key.Append(text).Append('|').Append(fill.ToString()).Append(ink.ToString()).Append(';');
        if (key.ToString() == _key)
            return;
        _key = key.ToString();
        _words.Clear();
        while (_chips.Count < chips.Count)
            _chips.Add(_parts.AddChip(Root, string.Empty, DashTheme.Field, DashTheme.TextDim, 60f));
        float x = 0f;
        for (int i = 0; i < _chips.Count; i++)
        {
            bool on = i < chips.Count;
            BrowserParts.SetActive(_chips[i].Root, on);
            if (!on)
                continue;
            var (text, fill, ink) = chips[i];
            _words.Add(text);
            _chips[i].Set(text, fill, ink);
            float width = MathF.Max(40f, text.Length * 6.6f + 20f);
            var rect = _chips[i].Root.GetComponent<RectTransform>()!;
            rect.AnchorMin.Value = new float2(0f, 0f);
            rect.AnchorMax.Value = new float2(0f, 1f);
            rect.OffsetMin.Value = new float2(x, 0f);
            rect.OffsetMax.Value = new float2(x + width, 0f);
            x += width + ChipGap;
        }
        BrowserParts.SetActive(Root, chips.Count > 0);
    }
}
