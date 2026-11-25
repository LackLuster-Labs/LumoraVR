// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics.CodeAnalysis;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Touch;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class SelfScaleGesture : Component
{
    // hands closer than this at start give a ratio that jumps every millimetre
    private const float MinStartSpread = 0.05f;
    private const float MinSpread = 0.01f;
    // changes under this aren't written, still hands send nothing on the wire
    private const float ScaleStep = 1e-4f;

    private UserRoot? _root;
    private HandTool? _left;
    private HandTool? _right;
    private ContextMenuSystem? _menu;

    private bool _leftHeld;
    private bool _rightHeld;
    private ToolItem? _leftTool;
    private ToolItem? _rightTool;
    private bool _leftToolOnGrip;
    private bool _rightToolOnGrip;
    private bool _pending;
    private bool _active;
    private float _startScale;
    private float _startSpread;
    private float _scale;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (_root == null || _root.IsDestroyed)
            _root = Slot.GetComponent<UserRoot>();
        var root = _root;
        var input = Engine.Current?.InputInterface;
        var actions = input?.Actions;
        if (root == null || !root.IsLocalUserRoot || World?.IsFocused != true || input == null || actions == null || !input.IsVRActive)
        {
            End();
            _pending = false;
            return;
        }

        bool left = actions.Interaction(Chirality.Left).Grab.Held;
        bool right = actions.Interaction(Chirality.Right).Grab.Held;
        bool landed = left && right && (!_leftHeld || !_rightHeld);
        _leftHeld = left;
        _rightHeld = right;
        ResolveParts(root);
        TrackTool(_left, left, ref _leftTool, ref _leftToolOnGrip);
        TrackTool(_right, right, ref _rightTool, ref _rightToolOnGrip);

        if (_active)
        {
            if (!left || !right || !Free(root, out var locomotion))
                End();
            else
                Step(root, locomotion);
            return;
        }

        // start a frame after the second grip lands however long the first was down, a grip that grabbed something
        // shows by then and a grab cancels the gesture
        if (_pending)
        {
            _pending = false;
            if (left && right && Free(root, out _))
                Begin(root);
            return;
        }

        if (landed)
            _pending = true;
    }

    // a tool that came into the hand on a grip still down is held by that grip, the way a grab is -xlinka
    private static void TrackTool(HandTool? hand, bool grip, ref ToolItem? seen, ref bool onGrip)
    {
        var tool = hand is { IsDestroyed: false } && hand.ActiveToolItem.Target is { IsDestroyed: false } item ? item : null;
        if (!grip || tool == null)
            onGrip = false;
        else if (!ReferenceEquals(tool, seen))
            onGrip = true;
        seen = tool;
    }

    public override void OnDestroy()
    {
        End();
        base.OnDestroy();
    }

    private void ResolveParts(UserRoot root)
    {
        var rootSlot = root.Slot;
        if (rootSlot == null)
            return;
        if (_left == null || _left.IsDestroyed || _right == null || _right.IsDestroyed)
        {
            _left = _right = null;
            foreach (var hand in OwnParts.Components<HandTool>(rootSlot))
            {
                if (hand.Side.Value == Chirality.Left)
                    _left ??= hand;
                else if (hand.Side.Value == Chirality.Right)
                    _right ??= hand;
            }
        }
        if (_menu == null || _menu.IsDestroyed)
            _menu = OwnParts.Component<ContextMenuSystem>(rootSlot);
    }

    // both hands empty and the user's own, no ring up, scaling allowed. an equipped tool only counts while the grip
    // it came in on stays down. the active locomotion module can block scaling, climbing does -xlinka
    private bool Free(UserRoot root, [NotNullWhen(true)] out LocomotionController? locomotion)
    {
        locomotion = root.GetRegisteredComponent<LocomotionController>() ?? root.Slot?.GetComponent<LocomotionController>();
        if (locomotion == null || locomotion.IsDestroyed || !locomotion.ScalingEnabled.Value)
            return false;
        if (_left == null || _left.IsDestroyed || _right == null || _right.IsDestroyed)
            return false;
        if (_left.IsHoldingObjects || _left.IsScalingObjects || _right.IsHoldingObjects || _right.IsScalingObjects)
            return false;
        if (_leftToolOnGrip || _rightToolOnGrip || locomotion.ActiveModule is { AllowsSelfScale: false })
            return false;
        if (ContextMenuSystem.IsHandOwnedByUserspace(Chirality.Left) || ContextMenuSystem.IsHandOwnedByUserspace(Chirality.Right))
            return false;
        return _menu == null || _menu.IsDestroyed || !_menu.IsShown;
    }

    private float Spread(UserRoot root)
    {
        var a = root.Slot.GlobalPointToLocal(_left!.Slot.GlobalPosition);
        var b = root.Slot.GlobalPointToLocal(_right!.Slot.GlobalPosition);
        return (a - b).Length;
    }

    private void Begin(UserRoot root)
    {
        float spread = Spread(root);
        if (!float.IsFinite(spread) || spread < MinStartSpread)
            return;
        _startSpread = spread;
        _startScale = root.GlobalScale;
        _scale = _startScale;
        _active = true;
        Haptics.Pulse(Chirality.Left, TouchHaptics.Light);
        Haptics.Pulse(Chirality.Right, TouchHaptics.Light);
    }

    private void Step(UserRoot root, LocomotionController locomotion)
    {
        float spread = MathF.Max(Spread(root), MinSpread);
        float scale = locomotion.ClampUserScale(_startScale * (_startSpread / spread));
        if (!float.IsFinite(scale) || MathF.Abs(scale - _scale) <= _scale * ScaleStep)
            return;
        // own body, same bypass as walking, the roots ownership link can lag behind a join
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        var feet = root.FeetPosition;
        root.GlobalScale = scale;
        root.ShiftBy(feet - root.FeetPosition);
        _scale = scale;
    }

    private void End()
    {
        if (!_active)
            return;
        _active = false;
        var root = _root;
        if (root == null || root.IsDestroyed || MathF.Abs(_scale - _startScale) <= _startScale * ScaleStep)
            return;
        var undo = OwnParts.Component<UndoManager>(root.Slot);
        undo?.Record(new UserScaleUndoBatch(root, _startScale, _scale));
    }
}
