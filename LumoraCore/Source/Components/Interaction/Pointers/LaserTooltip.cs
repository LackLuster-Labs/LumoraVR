// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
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
    // a tool's readout sits on node cards full of words of their own, so it gets a dark plate behind it - xlinka
    private static readonly color BackingColor = DashTheme.Backdrop.WithAlpha(0.94f);
    // a hairline round the plate so it still reads as its own thing on a dark card - xlinka
    private static readonly color BackingRim = new(1f, 1f, 1f, 0.14f);
    private const float RimEm = 0.05f;
    // plate edge round the words in ems - xlinka
    private const float PadX = 0.45f;
    private const float PadY = 0.3f;
    private const float Round = 0.35f;

    private Slot? _slot;
    private TextRenderer? _text;
    private MeshRenderer? _renderer;
    private Slot? _backSlot;
    private RoundedQuadMesh? _backMesh;
    private RoundedQuadRingMesh? _rimMesh;
    private MeshRenderer? _backRenderer;
    private MeshRenderer? _rimRenderer;
    private bool _backed;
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
        _backed = about != null;
        Back(size);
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

    // sized off what the text drew last, one frame behind a new line which nobody sees at a tenth of a second rest - xlinka
    private void Back(float em)
    {
        if (_slot == null || _text == null)
            return;
        if (!_backed)
        {
            if (_backSlot != null && !_backSlot.IsDestroyed && _backSlot.ActiveSelf.Value)
                _backSlot.ActiveSelf.Value = false;
            return;
        }
        if (_backSlot == null || _backSlot.IsDestroyed)
        {
            _backSlot = _slot.AddLocalSlot("Backing");
            _backSlot.Persistent.Value = false;
            _backMesh = _backSlot.AttachComponent<RoundedQuadMesh>();
            var look = _backSlot.AttachComponent<UIUnlitMaterial>();
            look.BaseColor.Value = new colorHDR(BackingColor.r, BackingColor.g, BackingColor.b, BackingColor.a);
            look.BlendMode.Value = BlendMode.Alpha;
            look.DepthTest.Value = ZTest.Always;
            look.DepthWrite.Value = ZWrite.Off;
            look.Culling.Value = Culling.None;
            look.RenderQueue.Value = RenderQueue;
            _backRenderer = _backSlot.AttachComponent<MeshRenderer>();
            _backRenderer.Mesh.Target = _backMesh;
            _backRenderer.Materials.Add(look);
            _backRenderer.SortingOrder.Value = Band - RenderQueue - 1;
            var rimSlot = _backSlot.AddLocalSlot("Rim");
            _rimMesh = rimSlot.AttachComponent<RoundedQuadRingMesh>();
            var line = rimSlot.AttachComponent<UIUnlitMaterial>();
            line.BaseColor.Value = new colorHDR(BackingRim.r, BackingRim.g, BackingRim.b, BackingRim.a);
            line.BlendMode.Value = BlendMode.Alpha;
            line.DepthTest.Value = ZTest.Always;
            line.DepthWrite.Value = ZWrite.Off;
            line.Culling.Value = Culling.None;
            line.RenderQueue.Value = RenderQueue;
            _rimRenderer = rimSlot.AttachComponent<MeshRenderer>();
            _rimRenderer.Mesh.Target = _rimMesh;
            _rimRenderer.Materials.Add(line);
            _rimRenderer.SortingOrder.Value = Band - RenderQueue - 1;
        }
        var drawn = _text.RenderedSize;
        var plate = new float2(drawn.x + em * PadX * 2f, drawn.y + em * PadY * 2f);
        if (_backMesh!.Size.Value != plate)
            _backMesh.Size.Value = plate;
        if (_backMesh.CornerRadius.Value != em * Round)
            _backMesh.CornerRadius.Value = em * Round;
        if (_rimMesh!.Size.Value != plate)
            _rimMesh.Size.Value = plate;
        if (_rimMesh.CornerRadius.Value != em * Round)
            _rimMesh.CornerRadius.Value = em * Round;
        if (_rimMesh.RimWidth.Value != em * RimEm)
            _rimMesh.RimWidth.Value = em * RimEm;
        // left aligned and middle, so the words run right from the slot and sit on its middle - xlinka
        var middle = new float3(drawn.x * 0.5f, 0f, 0.0005f);
        if (_backSlot.LocalPosition.Value != middle)
            _backSlot.LocalPosition.Value = middle;
        if (!_backSlot.ActiveSelf.Value)
            _backSlot.ActiveSelf.Value = true;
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
        foreach (var back in new[] { _backRenderer, _rimRenderer })
        {
            if (back == null || back.IsDestroyed)
                continue;
            if (lift)
                back.SetOverlayOrder(Band - 1, depthTest: false);
            else
                back.ClearOverlayOrder();
        }
    }
}
