// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// an icon and its words centred together on a button. laid again once the glyphs land, widths before that are guesses
internal sealed class MediaPaneCaption
{
    private const float Gap = 7f;

    public readonly Text Text;
    public readonly Image Icon;

    private readonly BoardParts _parts;
    private readonly float _size;
    private readonly float _side;
    private readonly float _room;
    private int _laid;

    public MediaPaneCaption(BoardParts parts, Slot button, string icon, float side, float size, in color ink, float room)
    {
        _parts = parts;
        _size = size;
        _side = side;
        _room = room;
        Icon = parts.Icon(button, icon, ink, side);
        Icon.HitTarget.Value = false;
        SettingsUI.SetAnchors(SettingsUI.Rect(Icon.Slot), new float2(0.5f, 0.5f), new float2(0.5f, 0.5f));
        Text = SettingsUI.Label(button, "Text", parts.Strong, size, ink, TextHorizontalAlignment.Left,
            new float2(0.5f, 0f), new float2(0.5f, 1f), float2.Zero, float2.Zero, shrinkToFit: true);
        Text.HitTarget.Value = false;
    }

    public void Say(string words, string? icon = null)
    {
        if (icon != null)
            _parts.Draw(Icon, icon);
        if (Text.Content.Value != words)
            Text.Content.Value = words;
        int shape = HashCode.Combine(words, _parts.Generation);
        if (shape == _laid)
            return;
        _laid = shape;
        float most = _room - _side - Gap;
        float wide = MathF.Min(MathF.Ceiling(_parts.Width(words, _size, strong: true)) + 2f, most);
        float left = -(_side + Gap + wide) * 0.5f;
        SettingsUI.SetOffsets(SettingsUI.Rect(Icon.Slot), new float2(left, -_side * 0.5f), new float2(left + _side, _side * 0.5f));
        SettingsUI.SetOffsets(SettingsUI.Rect(Text.Slot), new float2(left + _side + Gap, 0f), new float2(left + _side + Gap + wide, 0f));
    }

    public void Ink(in color ink)
    {
        if (!Text.Color.Value.Equals(ink))
            Text.Color.Value = ink;
        SettingsUI.SetTint(Icon, ink);
    }
}
