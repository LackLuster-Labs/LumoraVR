// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// covers the whole dash, with the simple menu only the menu itself. nothing is drawn round that one so a dark box would
// just hang in the room - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DashScrim : UIComponent
{
    private RoundedPanel? _panel;
    private RectTransform? _rect;

    public static void Attach(Slot backdrop)
    {
        var scrim = backdrop.AttachComponent<DashScrim>();
        var dim = SettingsUI.Fill(backdrop, "Dim");
        scrim._rect = SettingsUI.Rect(dim);
        scrim._panel = SettingsUI.Panel(dim, DashTheme.ModalScrim, color.Transparent, 0f);
        scrim.Fit();
    }

    // only runs while the backdrop is up
    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        Fit();
    }

    private void Fit()
    {
        if (_panel == null || _rect == null || _panel.IsDestroyed)
            return;
        bool simple = false;
        Rect menu = default;
        if (Dashboard.Of(Slot) is { Simple: true, Quick: { } quick })
        {
            simple = true;
            menu = quick.Bounds;
        }
        SettingsUI.SetAnchors(_rect, simple ? new float2(0.5f, 0.5f) : float2.Zero, simple ? new float2(0.5f, 0.5f) : float2.One);
        SettingsUI.SetOffsets(_rect, simple ? new float2(menu.x, menu.y) : float2.Zero, simple ? new float2(menu.xMax, menu.yMax) : float2.Zero);
        float corner = simple ? QuickMenu.PanelRadius : 0f;
        if (_panel.CornerRadius.Value != corner)
            _panel.CornerRadius.Value = corner;
    }
}
