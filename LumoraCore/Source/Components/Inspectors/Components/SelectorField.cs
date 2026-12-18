// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// a text box in the attach window: muted placeholder, the accent ring while it has focus or text, the clear cross
// while it has text. focus is one person's, so every machine paints its own copy through local drives and nobody
// else sees my ring
[ComponentCategory("Utility/Inspectors")]
public sealed class SelectorField : Component
{
    private const float HaloWidth = 3f;

    private TextInput? _input;
    private FieldDrive<color>? _ink;
    private FieldDrive<color>? _glass;
    private FieldDrive<bool>? _clear;
    private Slot? _halo;

    public override void OnStart()
    {
        base.OnStart();
        if (_input != null || Slot == null)
            return;
        _input = Slot.GetComponent<TextInput>();
        if (_input == null)
            return;
        _input.EditingStarted += OnEditing;
        _input.FocusLost += OnLeft;
        _input.Text.OnChanged += OnTyped;

        if (Slot.FindChild("Text", recursive: false)?.GetComponent<Helio.UI.Text>() is { } words)
            _ink = Drive(words.Color);
        if (Slot.GetComponent<Image>() is { } glass)
            _glass = Drive(glass.Tint);
        if (Slot.FindChild("Clear", recursive: false) is { } clear)
            _clear = Drive(clear.ActiveSelf);
        Paint();
    }

    private FieldDrive<T> Drive<T>(Sync<T> field)
    {
        var drive = FieldDrive<T>.CreateLocal(this);
        drive.LocalValueOnly = true;
        drive.DriveTarget(field);
        return drive;
    }

    private void OnEditing(TextInput input) => Paint();
    private void OnLeft(TextInput input, string text) => Paint();
    private void OnTyped(string text) => Paint();

    private void Paint()
    {
        if (_input == null || _input.IsDestroyed || IsDestroyed)
            return;
        bool focused = _input.IsFocused;
        bool filled = !string.IsNullOrEmpty(_input.Text.Value);
        bool lit = focused || filled;
        // a refusal note paints the words red and puts its message in the box, leave both to it till it goes
        if (!FieldHint.IsShowing(_input))
            _ink?.SetValue(lit ? SelectorLook.Body : SelectorLook.Faint);
        _glass?.SetValue(lit ? SelectorLook.GlassLit : SelectorLook.Dim);
        _clear?.SetValue(filled);
        if (lit && _halo == null)
            _halo = Halo();
        if (_halo is { IsDestroyed: false } halo && halo.ActiveSelf.Value != lit)
            halo.ActiveSelf.Value = lit;
    }

    // drawn after the box's own text, outlines only so nothing in the box gets covered
    private Slot Halo()
    {
        float radius = Slot.GetComponent<RoundedPanel>()?.CornerRadius.Value ?? SelectorLook.RowRadius;
        var halo = Slot.AddLocalSlot("Halo");
        Ring(halo, -HaloWidth, SelectorLook.Halo, radius + HaloWidth, HaloWidth);
        Ring(halo.AddSlot("Edge"), HaloWidth, SelectorLook.Accent, radius, 1.2f);
        return halo;
    }

    private static void Ring(Slot slot, float outset, in color rim, float radius, float width)
    {
        var rect = slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(outset, outset);
        rect.OffsetMax.Value = new float2(-outset, -outset);
        SelectorLook.Plate(slot, color.Transparent, rim, radius, width);
    }

    public override void OnDestroy()
    {
        if (_input != null)
        {
            _input.EditingStarted -= OnEditing;
            _input.FocusLost -= OnLeft;
            _input.Text.OnChanged -= OnTyped;
        }
        _ink?.Dispose();
        _glass?.Dispose();
        _clear?.Dispose();
        _ink = null;
        _glass = null;
        _clear = null;
        if (_halo is { IsDestroyed: false } halo)
            halo.Destroy();
        _halo = null;
        base.OnDestroy();
    }
}
