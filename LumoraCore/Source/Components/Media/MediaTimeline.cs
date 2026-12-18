// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Math;
using Lumora.Core.Media;

namespace Lumora.Core.Components.Media;

// seeks once when the drag ends, every seek restarts the decoder of everyone in the session
internal sealed class MediaTimeline
{
    public const float Reach = 26f;
    private const float Thin = 5f;
    private const float Thick = 8f;
    private const float Knob = 16f;

    public readonly Slot Slot;

    private readonly BoardParts _parts;
    private readonly MediaPaint _paint;
    private readonly Func<IPlayable?> _clip;
    private readonly Action<float> _seek;
    private readonly PointerElement _element;
    private readonly RectTransform _line;
    private readonly RectTransform _loaded;
    private readonly RectTransform _fill;
    private readonly RectTransform _knob;
    private readonly RoundedPanel[] _bars;
    private readonly RoundedPanel _knobPlate;
    private readonly Slot _bubble;
    private readonly Text _bubbleText;
    private float _dragged = -1f;
    private bool _may = true;

    public bool Held => _element.Pushed.Value;

    // 0 to 1, -1 when nobody drags
    public float Dragged => _dragged;

    public MediaTimeline(BoardParts parts, MediaPaint paint, Slot host, Func<IPlayable?> clip, Action<float> seek)
    {
        _parts = parts;
        _paint = paint;
        _clip = clip;
        _seek = seek;
        Slot = host;
        _element = host.AttachComponent<PointerElement>();

        var line = SettingsUI.Band(host, "Line", Thin, 0f, 0f);
        _line = SettingsUI.Rect(line);
        var track = SettingsUI.Panel(line, color.Transparent, color.Transparent, Thin * 0.5f);
        paint.Ink(track.Color, MediaLook.Track);
        var loaded = SettingsUI.Fill(line, "Loaded");
        _loaded = SettingsUI.Rect(loaded);
        var loadedBar = SettingsUI.Panel(loaded, color.Transparent, color.Transparent, Thin * 0.5f);
        paint.Ink(loadedBar.Color, MediaLook.Loaded);
        var fill = SettingsUI.Fill(line, "Fill");
        _fill = SettingsUI.Rect(fill);
        var fillBar = SettingsUI.Panel(fill, color.Transparent, color.Transparent, Thin * 0.5f);
        _bars = new[] { track, loadedBar, fillBar };
        var knob = SettingsUI.Child(host, "Knob", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(-Knob, -Knob) * 0.5f, new float2(Knob, Knob) * 0.5f);
        _knob = SettingsUI.Rect(knob);
        _knobPlate = SettingsUI.Panel(knob, color.Transparent, color.White, Knob * 0.5f);
        _knobPlate.OutlineThickness.Value = 4f;

        _bubble = SettingsUI.Child(host, "At", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var plate = SettingsUI.Panel(_bubble, color.Transparent, color.White, 7f);
        paint.Ink(plate.Color, MediaLook.Pill);
        paint.Ink(plate.OutlineColor, MediaLook.Rim);
        _bubbleText = SettingsUI.FillLabel(_bubble, "Text", parts.Strong, 12.5f, MediaLook.Text);
        _bubbleText.HitTarget.Value = false;
        paint.Ink(_bubbleText.Color, MediaLook.Text);
        _bubble.ActiveSelf.Value = false;

        _element.HoverEntered += context => Over(in context);
        _element.HoverMoved += context => Over(in context);
        _element.HoverExited += _ => Leave();
        _element.Pressed += context => Drag(in context);
        _element.Dragged += context => Drag(in context);
        _element.Released += _ => LetGo();
        Place(_loaded, 0f);
        Paint();
    }

    private float At(in UIInteractionContext context)
    {
        var rect = _element.RectTransform!.ArrangedRect;
        return rect.width <= 0f ? 0f : System.Math.Clamp((context.PointIn(Slot).x - rect.xMin) / rect.width, 0f, 1f);
    }

    private void Over(in UIInteractionContext context)
    {
        Thicken(true);
        Bubble(At(in context));
    }

    private void Leave()
    {
        if (Held)
            return;
        Thicken(false);
        Bubble(-1f);
    }

    private void Drag(in UIInteractionContext context)
    {
        if (!_may || _clip() is not { ClipLength: > 0.0 and < double.PositiveInfinity })
            return;
        _dragged = At(in context);
        Put(_dragged);
        Bubble(_dragged);
    }

    private void LetGo()
    {
        float at = _dragged;
        _dragged = -1f;
        if (at >= 0f)
            _seek(at);
        if (!_element.Hovered.Value)
            Leave();
    }

    private void Thicken(bool thick)
    {
        float half = (thick ? Thick : Thin) * 0.5f;
        SettingsUI.SetOffsets(_line, new float2(0f, -half), new float2(0f, half));
        foreach (var bar in _bars)
        {
            if (bar.CornerRadius.Value != half)
                bar.CornerRadius.Value = half;
        }
        float knob = (thick ? Knob + 3f : Knob) * 0.5f;
        SettingsUI.SetOffsets(_knob, new float2(-knob, -knob), new float2(knob, knob));
        if (_knobPlate.CornerRadius.Value != knob)
            _knobPlate.CornerRadius.Value = knob;
    }

    private void Bubble(float at)
    {
        double length = _clip()?.ClipLength ?? -1.0;
        bool show = at >= 0f && length > 0.0 && double.IsFinite(length);
        if (show)
        {
            string time = MediaLook.Time(length * at);
            if (_bubbleText.Content.Value != time)
                _bubbleText.Content.Value = time;
            float half = (_parts.Width(time, 12.5f, strong: true) + 18f) * 0.5f;
            float width = _element.RectTransform!.ArrangedRect.width;
            float x = System.Math.Clamp(width * at, half, MathF.Max(half, width - half));
            SettingsUI.SetOffsets(SettingsUI.Rect(_bubble), new float2(x - half, 2f), new float2(x + half, 26f));
        }
        if (_bubble.ActiveSelf.Value != show)
            _bubble.ActiveSelf.Value = show;
    }

    private static void Place(RectTransform bar, float to)
    {
        var anchor = new float2(to, 1f);
        if (!bar.AnchorMax.Value.Equals(anchor))
            bar.AnchorMax.Value = anchor;
    }

    private void Put(float at)
    {
        // less than half a unit isnt visible and would only rebuild the mesh
        float width = MathF.Max(1f, _element.RectTransform!.ArrangedRect.width);
        if (MathF.Abs(_fill.AnchorMax.Value.x - at) * width < 0.5f && at > 0f && at < 1f)
            return;
        Place(_fill, at);
        var anchor = new float2(at, 0.5f);
        SettingsUI.SetAnchors(_knob, anchor, anchor);
    }

    // loaded is 0 to 1, below 0 = unknown
    public void Refresh(bool may, float loaded)
    {
        if (may != _may)
        {
            _may = may;
            Paint();
        }
        Place(_loaded, System.Math.Clamp(loaded, 0f, 1f));
        if (_dragged < 0f)
            Put(System.Math.Clamp(_clip()?.NormalizedPosition ?? 0f, 0f, 1f));
    }

    private void Paint()
    {
        float can = _may ? 1f : 0.4f;
        _paint.Ink(_bars[2].Color, DashTheme.Accent.WithAlpha(can));
        _paint.Ink(_knobPlate.Color, color.White);
        _paint.Ink(_knobPlate.OutlineColor, DashTheme.Accent);
    }
}
