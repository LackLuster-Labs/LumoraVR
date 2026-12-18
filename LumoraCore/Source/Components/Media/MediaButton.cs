// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// stays pressable when the user isnt allowed, a switched off button takes no pointer and couldnt show its tip
internal sealed class MediaButton
{
    public const float Side = 40f;

    public readonly Slot Slot;
    public readonly Button Button;

    private readonly BoardParts _parts;
    private readonly MediaPaint _paint;
    private readonly RoundedPanel _plate;
    private readonly Image _icon;
    private readonly bool _solid;
    private color _hue = DashTheme.Accent;
    private bool _on;
    private bool _can = true;
    private bool _over;

    public MediaButton(BoardParts parts, MediaPaint paint, Slot slot, string icon, float size, float radius, Action press, bool solid = false)
    {
        Slot = slot;
        _parts = parts;
        _paint = paint;
        _solid = solid;
        _plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, radius);
        Button = slot.AttachComponent<Button>();
        Button.UnfocusOnPress.Value = true;
        Button.Clicked += (_, _) => press();
        Button.HoverEntered += _ => Over(true);
        Button.HoverExited += _ => Over(false);
        _icon = parts.Icon(slot, icon, MediaLook.Text, size);
        _icon.HitTarget.Value = false;
        Repaint();
    }

    public void Draw(string icon) => _parts.Draw(_icon, icon);

    public void Tip(string words)
    {
        if (Button.Tip.Value != words)
            Button.Tip.Value = words;
    }

    public void Show(bool on, bool can = true) => Show(on, can, _hue);

    public void Show(bool on, bool can, in color hue)
    {
        if (on == _on && can == _can && hue.Equals(_hue))
            return;
        _on = on;
        _can = can;
        _hue = hue;
        Repaint();
    }

    private void Over(bool over)
    {
        _over = over;
        Repaint();
    }

    private void Repaint()
    {
        bool lit = _over && _can;
        color fill = _solid ? (lit ? DashTheme.AccentHover : DashTheme.Accent)
            : _on ? _hue.WithAlpha(lit ? 0.34f : 0.24f) : lit ? MediaLook.Hover : color.Transparent;
        if (_solid && !_can)
            fill = DashTheme.SurfacePressed;
        float ring = _on && !_solid ? 1.5f : 0f;
        if (_plate.OutlineThickness.Value != ring)
            _plate.OutlineThickness.Value = ring;
        _paint.Ink(_plate.Color, fill);
        _paint.Ink(_plate.OutlineColor, _on && !_solid ? _hue.WithAlpha(_can ? 1f : 0.4f) : color.Transparent);
        _paint.Ink(_icon.Tint, (_solid ? color.White : _on && !_hue.Equals(DashTheme.Accent) ? _hue : MediaLook.Text).WithAlpha(_can ? 1f : 0.3f));
    }
}
