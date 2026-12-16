// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a screen that is a question and not an app. its window never opens, closing puts the screen back in there - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DashDialog : UIComponent
{
    private const float CloseSize = 32f;
    private const float CloseInset = 14f;
    private const float OpenScale = 0.97f;
    private const float OpenSeconds = 0.12f;

    private static readonly float2 Middle = new(0.5f, 0.5f);

    private Dashboard? _dash;
    private StackLayer? _layer;
    private StackLayer? _sheetLayer;
    private Slot? _sheet;
    private Slot? _area;
    private DashWindow? _window;
    private float2 _laid;
    private double _opened = -1;

    public DashboardScreen? Screen => _window is { IsDestroyed: false, Screen: { IsDestroyed: false } screen } ? screen : null;
    public bool IsOpen => Screen != null;
    public Slot? SheetSlot => _sheet;
    public Slot? DimSlot => Slot.FindChild("Dim", recursive: false);
    public Slot? CloseSlot => _sheet?.FindChild("Close", recursive: false);

    internal void Bind(Dashboard dash)
    {
        _dash = dash;
        _layer = Slot.AttachComponent<StackLayer>();

        var dim = SettingsUI.Fill(Slot, "Dim");
        dim.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(dim, DashTheme.ModalScrim, color.Transparent, 0f);
        dim.AttachComponent<Button>().Clicked += (_, _) => Close();

        _sheet = SettingsUI.Child(Slot, "Sheet", Middle, Middle, float2.Zero, float2.Zero);
        _sheetLayer = _sheet.AttachComponent<StackLayer>();
        _sheetLayer.Lift.Value = DashWorkspace.LiftStep;
        _sheet.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(_sheet, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        plate.Material.Target = dash.BackingMaterial!;
        // empty parts of the dialog have to eat presses too, otherwise they hit the dark behind it and close the whole bloody
        // thing
        _sheet.AttachComponent<PointerElement>();
        _area = SettingsUI.Fill(_sheet, "Screen");
        _area.AttachComponent<Mask>();
        var close = SettingsUI.Child(_sheet, "Close", float2.One, float2.One, new float2(-(CloseInset + CloseSize), -(CloseInset + CloseSize)),
            new float2(-CloseInset, -CloseInset));
        BigTitleRow.IconButton(dash, close, "close", 13f, QuickLocale.Close, Close, plated: false);
        Slot.ActiveSelf.Value = false;
    }

    internal void Show(DashWindow window)
    {
        if (_dash == null || _area == null || ReferenceEquals(_window, window) || window.Screen is not { IsDestroyed: false } screen)
            return;
        Close();
        _window = window;
        _laid = float2.Zero;
        ListingStyle.SetActive(Slot, true);
        if (!ReferenceEquals(screen.Slot.Parent, _area))
            Canvas.Move(screen.Slot, _area);
        screen.ShowScreen();
        _opened = World?.Time.TotalTime ?? -1;
        Lay();
        Grow();
        _dash.DialogChanged();
    }

    public void Close()
    {
        if (_window == null)
            return;
        var window = _window;
        _window = null;
        _opened = -1;
        if (window.Screen is { IsDestroyed: false } screen)
        {
            screen.HideScreen();
            if (window is { IsDestroyed: false, Body: { IsDestroyed: false } body } && !ReferenceEquals(screen.Slot.Parent, body))
                Canvas.Move(screen.Slot, body);
        }
        ListingStyle.SetActive(Slot, false);
        _dash?.DialogChanged();
    }

    // canvas units over the windows and the shell
    internal void SetLift(float lift)
    {
        if (_layer != null && _layer.Lift.Value != lift)
            _layer.Lift.Value = lift;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_window == null)
            return;
        Lay();
        if (_opened >= 0)
            Grow();
    }

    private void Grow()
    {
        if (_sheetLayer == null || World == null)
            return;
        float t = System.Math.Clamp((float)((World.Time.TotalTime - _opened) / OpenSeconds), 0f, 1f);
        float left = 1f - t;
        _sheetLayer.Scale.Value = 1f - (1f - OpenScale) * left * left * left;
        if (t >= 1f)
            _opened = -1;
    }

    private void Lay()
    {
        if (_dash == null || _sheet == null || Screen is not { } screen)
            return;
        var canvas = _dash.Size.Value;
        var room = new float2(MathF.Max(1f, canvas.x - Dashboard.Outer * 2f), MathF.Max(1f, canvas.y - Dashboard.Outer * 2f));
        var want = screen.DialogSize(in room);
        var size = new float2(MathF.Min(want.x, room.x), MathF.Min(want.y, room.y));
        if (size == _laid)
            return;
        _laid = size;
        SettingsUI.SetOffsets(SettingsUI.Rect(_sheet), size * -0.5f, size * 0.5f);
    }
}
