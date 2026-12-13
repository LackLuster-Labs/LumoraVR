// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Desktop;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DesktopPointerSurface : PointerElement, IUIScrollHandler, IUISecondaryHandler
{
    // quarter detents so a gentle push still scrolls pages with fine wheel steps
    private const int WheelChunk = IDesktopInput.WheelStep / 4;

    private DesktopDisplay? _display;
    private int? _owner;
    private bool _leftDown;
    private bool _rightDown;
    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;
    private float _wheelX;
    private float _wheelY;

    public DesktopDisplay? Display
    {
        get => _display;
        set
        {
            if (value == _display)
                return;
            ReleaseButtons();
            _display = value;
            _lastX = _lastY = int.MinValue;
        }
    }

    private static IDesktopInput? Input => DesktopPlatform.Backend?.Input;

    private bool Live => IsExecutionAllowed && _display != null && Input != null && Lumora.Core.Engine.Current?.InputInterface?.IsVRActive == true;

    private static int Key(in UIInteractionContext context) => ((int)context.Source << 24) ^ context.PointerId;

    private static InteractionActions? Hand(in UIInteractionContext context)
    {
        if (context.Source is not (UIInteractionSource.VRLeft or UIInteractionSource.VRRight))
            return null;
        var side = context.Source == UIInteractionSource.VRLeft ? Chirality.Left : Chirality.Right;
        return Lumora.Core.Engine.Current?.InputInterface?.Actions?.Interaction(side);
    }

    protected override void OnHoverEnter(in UIInteractionContext context)
    {
        _owner ??= Key(context);
        if (_owner == Key(context))
            MoveTo(in context);
    }

    protected override void OnHoverMove(in UIInteractionContext context)
    {
        var hand = Hand(in context);
        int key = Key(context);
        if (hand != null && !_leftDown && !_rightDown &&
            (hand.DesktopLeftClick.Pressed || hand.DesktopRightClick.Pressed || hand.DesktopScroll.Value != float2.Zero))
            _owner = key;
        _owner ??= key;
        if (_owner != key)
            return;
        if (!MoveTo(in context))
        {
            ReleaseButtons();
            return;
        }
        if (hand == null)
            return;

        // The dash forwards hover even when the chosen button doesn't press a normal UI control.
        UpdateButton(hand.DesktopLeftClick, DesktopButton.Left, ref _leftDown);
        UpdateButton(hand.DesktopRightClick, DesktopButton.Right, ref _rightDown);
        var axis = hand.DesktopScroll.Value;
        if (axis != float2.Zero)
        {
            float delta = World?.Time.Delta ?? 0f;
            Scroll(new float2(InteractionBeam.StickNotches(axis.x, delta), InteractionBeam.StickNotches(axis.y, delta)));
        }
    }

    private static void UpdateButton(DigitalAction action, DesktopButton button, ref bool down)
    {
        if (down && !action.Held)
        {
            Input?.Button(button, false);
            down = false;
        }
        else if (!down && action.Pressed)
            down = Input?.Button(button, true) == true;
    }

    protected override void OnHoverExit(in UIInteractionContext context)
    {
        if (_owner != Key(context))
            return;
        _owner = null;
        ReleaseButtons();
    }

    protected override void OnPress(in UIInteractionContext context)
    {
        if (Hand(in context) != null || ((_leftDown || _rightDown) && _owner != Key(context)))
            return;
        _owner = Key(context);
        if (!MoveTo(in context) || _leftDown)
            return;
        _leftDown = Input!.Button(DesktopButton.Left, true);
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        if (_owner == Key(context))
            MoveTo(in context);
    }

    protected override void OnRelease(in UIInteractionContext context)
    {
        if (_owner != Key(context) || Hand(in context) != null)
            return;
        MoveTo(in context);
        ReleaseButtons();
    }

    public bool HandleSecondary(in UIInteractionContext context)
    {
        if (!Live)
            return false;
        if (Hand(in context) != null)
            return true;
        _owner = Key(context);
        MoveTo(in context);
        Input!.Button(DesktopButton.Right, true);
        Input!.Button(DesktopButton.Right, false);
        return true;
    }

    public bool HandleScroll(in UIInteractionContext context, in float2 axis)
    {
        if (!Live)
            return false;
        if (Hand(in context) == null)
            Scroll(axis);
        return true;
    }

    private void Scroll(float2 axis)
    {
        _wheelY += axis.y * IDesktopInput.WheelStep;
        _wheelX += axis.x * IDesktopInput.WheelStep;
        Spend(ref _wheelY, horizontal: false);
        Spend(ref _wheelX, horizontal: true);
    }

    public override void OnDisabled()
    {
        ReleaseButtons();
        base.OnDisabled();
    }

    public override void OnDestroy()
    {
        ReleaseButtons();
        base.OnDestroy();
    }

    // a button left down stays down on the desktop after the headset comes off, so every exit path releases it
    public void ReleaseButtons()
    {
        if (_leftDown)
            Input?.Button(DesktopButton.Left, false);
        if (_rightDown)
            Input?.Button(DesktopButton.Right, false);
        _owner = null;
        _leftDown = _rightDown = false;
        _wheelX = _wheelY = 0f;
    }

    // virtual desktop coordinates
    public bool TryMap(in UIInteractionContext context, out int x, out int y)
    {
        x = y = 0;
        var display = _display;
        var rect = RectTransform?.ArrangedRect;
        if (display == null || !rect.HasValue || rect.Value.width <= 0f || rect.Value.height <= 0f)
            return false;
        // canvas y is up, desktop y is down
        var point = context.PointIn(Slot);
        float u = System.Math.Clamp((point.x - rect.Value.xMin) / rect.Value.width, 0f, 1f);
        float v = System.Math.Clamp((rect.Value.yMax - point.y) / rect.Value.height, 0f, 1f);
        x = display.Left + (int)MathF.Round(u * (display.Width - 1));
        y = display.Top + (int)MathF.Round(v * (display.Height - 1));
        return true;
    }

    private bool MoveTo(in UIInteractionContext context)
    {
        if (!Live || !TryMap(in context, out int x, out int y))
            return false;
        if (x == _lastX && y == _lastY)
            return true;
        _lastX = x;
        _lastY = y;
        return Input!.MoveTo(x, y);
    }

    private static void Spend(ref float owed, bool horizontal)
    {
        if (MathF.Abs(owed) < WheelChunk)
            return;
        int delta = (int)owed;
        owed -= delta;
        Input?.Wheel(delta, horizontal);
    }
}
