// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// drawn from behind so left stays left. a dot per device, a ring where a tracker could go
internal sealed class BodyMap
{
    // the body picture's own units, dots and rings are placed in these
    private const float PictureWidth = 240f;
    private const float PictureHeight = 400f;
    private const float HeadSize = 50f;
    private const float DotSize = 22f;
    private const float DotEdge = 3f;
    private const float RingSize = 14f;

    public const float Ratio = PictureWidth / PictureHeight;

    private static readonly color Skin = BigPaint.Mix(DashTheme.Surface, DashTheme.SurfaceHover, 0.45f);
    private static readonly color HeadRim = BigPaint.Mix(DashTheme.Panel, color.White, 0.17f);
    private static readonly color RingRim = BigPaint.Mix(DashTheme.Panel, color.White, 0.27f);

    private sealed class Dot
    {
        public required Slot Slot;
        public required RectTransform Rect;
        public required RoundedPanel Edge;
        public required RectTransform FillRect;
        public required RoundedPanel Fill;
        public required Text Mark;
        public string Key = string.Empty;
        public float2 At;
    }

    private readonly Slot _area;
    private readonly SettingsFonts _fonts;
    private readonly float _scale;
    private readonly List<Dot> _dots = new();
    private readonly Dictionary<BodyNode, Slot> _rings = new();
    private string? _lit;

    // true as the pointer comes onto a dot, false as it leaves
    public Action<string, bool>? Pointed;
    public Action<string>? Pressed;

    public BodyMap(Slot host, SettingsFonts fonts, IAssetProvider<TextureAsset>? body, float height)
    {
        _area = host;
        _fonts = fonts;
        _scale = height / PictureHeight;
        var picture = SettingsUI.Fill(host, "Body").AttachComponent<Image>();
        picture.Texture.Target = body!;
        picture.Tint.Value = Skin;
        picture.HitTarget.Value = false;
        var head = Around("Head", new float2(120f, 42f), HeadSize);
        SettingsUI.Panel(head, Skin, HeadRim, HeadSize * 0.5f * _scale).OutlineThickness.Value = 1.5f;
        foreach (var node in TrackerRoles.Mappable)
        {
            var ring = Around("Free " + node, At(node), RingSize);
            var rim = ring.AttachComponent<DashedRim>();
            rim.Tint.Value = RingRim;
            rim.CornerRadius.Value = RingSize * 0.5f * _scale;
            rim.Thickness.Value = 1.5f;
            rim.Dash.Value = 3f;
            rim.Gap.Value = 2.6f;
            _rings[node] = ring;
        }
    }

    private static float2 At(BodyNode node) => node switch
    {
        BodyNode.Head => new float2(120f, 42f),
        BodyNode.LeftHand => new float2(48f, 262f),
        BodyNode.RightHand => new float2(192f, 262f),
        BodyNode.LeftFoot => new float2(94f, 374f),
        BodyNode.RightFoot => new float2(146f, 374f),
        BodyNode.LeftLowerLeg => new float2(98f, 298f),
        BodyNode.RightLowerLeg => new float2(142f, 298f),
        BodyNode.LeftLowerArm => new float2(62f, 196f),
        BodyNode.RightLowerArm => new float2(178f, 196f),
        _ => new float2(120f, 196f),
    };

    private static BodyNode SpotOf(WornDevice device) => device.Kind switch
    {
        WornKind.Headset => BodyNode.Head,
        WornKind.LeftController => BodyNode.LeftHand,
        WornKind.RightController => BodyNode.RightHand,
        WornKind.Tracker when !device.SwitchedOff => device.Place,
        _ => BodyNode.NONE,
    };

    public static bool Shows(WornDevice device) => SpotOf(device) != BodyNode.NONE;

    private Slot Around(string name, in float2 at, float size)
    {
        var slot = SettingsUI.Child(_area, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        Put(SettingsUI.Rect(slot), at, size);
        return slot;
    }

    private void Put(RectTransform rect, in float2 at, float size)
    {
        float half = size * 0.5f;
        SettingsUI.SetOffsets(rect, new float2((at.x - half) * _scale, -(at.y + half) * _scale), new float2((at.x + half) * _scale, -(at.y - half) * _scale));
    }

    public void Show(IReadOnlyList<WornDevice> devices, bool trackersOnly, bool rings)
    {
        foreach (var (node, ring) in _rings)
        {
            bool free = rings;
            for (int i = 0; i < devices.Count && free; i++)
                free = SpotOf(devices[i]) != node;
            ListingStyle.SetActive(ring, free);
        }
        int used = 0;
        for (int i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            var spot = SpotOf(device);
            if (spot == BodyNode.NONE || (trackersOnly && device.Kind != WornKind.Tracker))
                continue;
            if (used == _dots.Count)
                _dots.Add(Make());
            var dot = _dots[used++];
            dot.Key = device.Key;
            dot.At = At(spot);
            ListingStyle.SetActive(dot.Slot, true);
            ListingStyle.SetText(dot.Mark, WornWords.Mark(device));
            var hue = WornColours.Of(device);
            SettingsUI.SetFill(dot.Fill, device.State == WornState.Steady ? hue : BigPaint.Mix(Skin, hue, 0.45f));
        }
        for (int i = used; i < _dots.Count; i++)
        {
            _dots[i].Key = string.Empty;
            ListingStyle.SetActive(_dots[i].Slot, false);
        }
        Paint();
    }

    private Dot Make()
    {
        var slot = SettingsUI.Child(_area, "Dot " + _dots.Count, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var edge = SettingsUI.Panel(slot, BigPaint.Card, color.Transparent, DotSize);
        var inner = SettingsUI.Fill(slot, "Fill");
        var fill = SettingsUI.Panel(inner, WornColours.IdleDot, color.Transparent, DotSize);
        var mark = SettingsUI.FillLabel(slot, "Mark", _fonts.Strong, 11f, DashTheme.TextOnLight);
        mark.HitTarget.Value = false;
        var dot = new Dot { Slot = slot, Rect = SettingsUI.Rect(slot), Edge = edge, FillRect = SettingsUI.Rect(inner), Fill = fill, Mark = mark };
        var button = slot.AttachComponent<Button>();
        button.HoverEntered += _ => Pointed?.Invoke(dot.Key, true);
        button.HoverExited += _ => Pointed?.Invoke(dot.Key, false);
        button.Clicked += (_, _) => Pressed?.Invoke(dot.Key);
        return dot;
    }

    public void Light(string? key)
    {
        if (_lit == key)
            return;
        _lit = key;
        Paint();
    }

    private void Paint()
    {
        foreach (var dot in _dots)
        {
            if (dot.Key.Length == 0)
                continue;
            bool lit = dot.Key == _lit;
            float size = DotSize + (lit ? 5f : 0f), edge = DotEdge * _scale;
            Put(dot.Rect, dot.At, size + DotEdge * 2f);
            SettingsUI.SetOffsets(dot.FillRect, new float2(edge, edge), new float2(-edge, -edge));
            Round(dot.Edge, (size * 0.5f + DotEdge) * _scale);
            Round(dot.Fill, size * 0.5f * _scale);
            SettingsUI.SetFill(dot.Edge, lit ? DashTheme.Text : BigPaint.Card);
        }
    }

    private static void Round(RoundedPanel panel, float radius)
    {
        if (panel.CornerRadius.Value != radius)
            panel.CornerRadius.Value = radius;
    }
}
