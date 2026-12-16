// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

internal sealed class LaserTooltip
{
    private const string FallbackFontPath = "res://Assets/Fonts/FiraCode/FiraCode-SemiBold.ttf";

    // sizes in cursor units, the laser scales the cursor with distance and the label rides that scale
    // em 0.024 is about 1.4 cm at a metre
    private const float Em = 0.024f;
    // cursor units like Em, about a degree tall at any distance so its readable with a whole graph in view
    private const float ReadoutEm = 0.03f;
    private const float GapRight = 0.016f;
    private const float RaiseUp = 0.004f;

    // just above the cursor in the same band scheme (UserspaceRenderBands), at top priority like the cursor
    private const int RenderQueue = UserspaceRenderBands.TopQueue;
    private const int Band = UserspaceRenderBands.Cursor + 1;

    private static readonly color TextColor = new(0.96f, 0.98f, 1f, 1f);

    private Slot? _slot;
    private TextRenderer? _text;
    private MeshRenderer? _renderer;
    private bool _shown;

    private IInteractionTarget? _target;
    private object? _key;
    private float _rested;
    private bool _dismissed;

    // seconds over a tool's own readout before it shows, one that's already up follows the beam to the next at once
    private const float ReadoutDelay = 0.12f;

    // once per cast. null text = nothing to show, busy = press or load, hidden = beam not drawn this frame
    // about = what a tool's readout is on, so a value moving on under the beam isn't a new thing to rest on
    public void Update(Slot? pointSlot, IInteractionTarget? target, string? text, bool busy, bool hidden, float delta, object? about = null)
    {
        if (!EngineSettings.Tooltips || target == null || string.IsNullOrEmpty(text) || pointSlot == null || pointSlot.IsDestroyed)
        {
            Forget();
            Hide();
            return;
        }

        object what = about ?? text;
        if (!ReferenceEquals(target, _target) || !Equals(what, _key))
        {
            bool follows = about != null && _shown;
            _target = target;
            _key = what;
            _rested = follows ? ReadoutDelay : 0f;
            _dismissed = false;
        }

        if (busy)
            _dismissed = true;
        if (hidden)
            _rested = 0f;
        else
            _rested += MathF.Max(delta, 0f);

        if (_dismissed || hidden || _rested < (about != null ? ReadoutDelay : EngineSettings.TooltipDelay))
        {
            Hide();
            return;
        }

        if (!EnsureBuilt(pointSlot))
            return;
        if (!string.Equals(_text!.Text.Value, text, StringComparison.Ordinal))
            _text.Text.Value = text;
        float size = about != null ? ReadoutEm : Em;
        if (_text.Size.Value != size)
            _text.Size.Value = size;
        Show();
    }

    // call after the laser has placed and sized the cursor this frame
    public void Place(float3 point, floatQ viewRotation, float cursorScale, bool lift)
    {
        if (!_shown || _slot == null || _slot.IsDestroyed)
            return;

        float3 right = viewRotation * float3.Right;
        float3 up = viewRotation * float3.Up;
        _slot.GlobalPosition = point + (right * GapRight + up * RaiseUp) * cursorScale;
        _slot.GlobalRotation = viewRotation;
        _slot.GlobalScale = float3.One * cursorScale;
        ApplyBand(lift);
    }

    public void Hide()
    {
        if (!_shown)
            return;
        _shown = false;
        if (_slot != null && !_slot.IsDestroyed)
            _slot.ActiveSelf.Value = false;
    }

    private void Show()
    {
        if (_shown || _slot == null)
            return;
        _shown = true;
        _slot.ActiveSelf.Value = true;
    }

    private void Forget()
    {
        _target = null;
        _key = null;
        _rested = 0f;
        _dismissed = false;
    }

    private bool EnsureBuilt(Slot pointSlot)
    {
        if (_slot != null && !_slot.IsDestroyed && _text != null && !_text.IsDestroyed)
            return true;

        _slot = pointSlot.FindChild("Tooltip") ?? pointSlot.AddLocalSlot("Tooltip");
        _slot.Persistent.Value = false;
        _slot.ActiveSelf.Value = false;
        _shown = false;
        _renderer = null;

        _text = _slot.GetComponent<TextRenderer>();
        if (_text != null)
            return true;

        // Text with no font renders fuck all so the label gets its own provider
        var font = _slot.AttachComponent<FontProvider>();
        font.URL.Value = ImportPanel.ResolveFontUrl(_slot.World) ?? new Uri(FallbackFontPath);

        // drawn over everything like the cursor, or it sinks into the panel it labels
        var style = _slot.AttachComponent<TextMaterial>();
        style.DepthTest.Value = ZTest.Always;
        style.DepthWrite.Value = ZWrite.Off;
        style.BlendMode.Value = BlendMode.Alpha;
        style.Culling.Value = Culling.None;
        style.RenderQueue.Value = RenderQueue;
        style.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 0.92f);
        style.OutlineWidth.Value = 1.1f;

        _text = _slot.AttachComponent<TextRenderer>();
        _text.Font.Target = font;
        _text.Style.Target = style;
        _text.Size.Value = Em;
        _text.Color.Value = TextColor;
        _text.HorizontalAlign.Value = Helio.UI.TextHorizontalAlignment.Left;
        _text.VerticalAlign.Value = Helio.UI.TextVerticalAlignment.Middle;
        return true;
    }

    // text renderer builds its renderer slot on start, keep looking it up until it exists
    private void ApplyBand(bool lift)
    {
        if (_renderer == null || _renderer.IsDestroyed)
        {
            _renderer = _slot?.FindChild("TextRenderer")?.GetComponent<MeshRenderer>();
            if (_renderer == null)
                return;
            _renderer.SortingOrder.Value = Band - RenderQueue;
        }

        if (lift)
            _renderer.SetOverlayOrder(Band, depthTest: false);
        else
            _renderer.ClearOverlayOrder();
    }
}
