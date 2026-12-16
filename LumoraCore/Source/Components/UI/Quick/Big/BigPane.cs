// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigPane
{
    public readonly Slot Slot;
    public readonly Slot Content;
    private readonly RectTransform _viewport;
    private readonly RectTransform _content;
    private readonly ScrollRect _scroll;
    private readonly DashScrollbar _bar;
    private float _height;

    private const float BarScale = 0.5f;
    private const float BarGap = 5f;

    public ScrollRect Scroll => _scroll;
    public float ContentHeight => _height;

    // foot = room left under the bar, for a window's resize corner
    public BigPane(Slot host, float foot = 0f)
    {
        Slot = host;
        var viewport = SettingsUI.Fill(host, "Viewport");
        _viewport = SettingsUI.Rect(viewport);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = viewport.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _scroll.RowsActOnRelease.Value = true;
        Content = SettingsUI.Child(viewport, "Content", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -100f), float2.Zero);
        _content = SettingsUI.Rect(Content);
        if (Canvas.ScrollRenderOffset)
            Content.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        _scroll.Content.Target = _content;
        _bar = SlimBar(host, BarGap, foot);
        _bar.Bind(_scroll, _viewport, _content);
    }

    // sits in the page margin beside the host so the content keeps its full width
    public static DashScrollbar SlimBar(Slot host, float gap = BarGap, float foot = 0f)
        => DashScrollbar.OnRightEdge(host, -(gap + DashScrollbar.Width * BarScale), 0f, foot, BarScale);

    public void SetHeight(float content, float height)
    {
        _height = content;
        float tall = MathF.Max(content, height);
        SettingsUI.SetOffsets(_content, new float2(0f, -tall), float2.Zero);
        _scroll.SetContentExtent(tall);
        if (content <= height + 0.5f)
            _scroll.NormalizedPosition = float2.Zero;
        _bar.RefreshAt(height, tall);
    }

    public void ToTop() => _scroll.NormalizedPosition = float2.Zero;
}
