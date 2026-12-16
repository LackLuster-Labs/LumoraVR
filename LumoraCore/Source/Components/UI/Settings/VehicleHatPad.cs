// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class VehicleHatPad
{
    private const float Dot = 8f;

    private readonly RoundedPanel _dot;
    private readonly RectTransform _at;
    private readonly float _reach;

    public Slot Slot { get; }

    private VehicleHatPad(Slot slot, RoundedPanel dot, float reach)
    {
        Slot = slot;
        _dot = dot;
        _at = SettingsUI.Rect(dot.Slot);
        _reach = reach;
    }

    public static VehicleHatPad Build(Slot host, float size)
    {
        SettingsUI.Panel(host, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusChip);
        var middle = new float2(0.5f, 0.5f);
        var dot = SettingsUI.Child(host, "Dot", middle, middle, new float2(-Dot * 0.5f, -Dot * 0.5f), new float2(Dot * 0.5f, Dot * 0.5f));
        return new VehicleHatPad(host, SettingsUI.Panel(dot, DashTheme.TextMuted, color.Transparent, Dot * 0.5f), (size - Dot) * 0.5f - 3f);
    }

    public void Show(float2 push)
    {
        float x = MathF.Round(System.Math.Clamp(push.x, -1f, 1f) * _reach * 2f) * 0.5f;
        float y = MathF.Round(System.Math.Clamp(push.y, -1f, 1f) * _reach * 2f) * 0.5f;
        SettingsUI.SetOffsets(_at, new float2(x - Dot * 0.5f, y - Dot * 0.5f), new float2(x + Dot * 0.5f, y + Dot * 0.5f));
        SettingsUI.SetFill(_dot, x != 0f || y != 0f ? DashTheme.Accent : DashTheme.TextMuted);
    }
}
