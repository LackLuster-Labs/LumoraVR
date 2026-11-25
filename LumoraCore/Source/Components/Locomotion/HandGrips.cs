// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;

namespace Lumora.Core.Components;

// Hand updates follow locomotion, so this is the prior frame state. Occupied grips never become climb/world-pull input.
internal sealed class HandGrips
{
    private UserRoot? _root;
    private HandTool? _left;
    private HandTool? _right;
    private double _nextLook = double.NegativeInfinity;

    public bool Held(UserRoot root, InputInterface? input, Chirality side)
    {
        var controller = side switch
        {
            Chirality.Left => input?.LeftController,
            Chirality.Right => input?.RightController,
            _ => null,
        };
        if (controller is not { IsTracked: true })
            return false;
        return Hand(root, side) is { LocomotionGripHeld: true };
    }

    // looked for once, then again only when one goes, and no more than once a second while one is missing
    private HandTool? Hand(UserRoot root, Chirality side)
    {
        if (!ReferenceEquals(root, _root))
        {
            _root = root;
            _left = _right = null;
            _nextLook = double.NegativeInfinity;
        }
        if (_left is { IsDestroyed: true })
            _left = null;
        if (_right is { IsDestroyed: true })
            _right = null;
        double now = root.World?.Time.TotalTime ?? 0.0;
        if ((_left == null || _right == null) && now >= _nextLook && root.Slot is { IsDestroyed: false } slot)
        {
            _nextLook = now + 1.0;
            foreach (var hand in OwnParts.Components<HandTool>(slot))
            {
                if (hand.IsDestroyed)
                    continue;
                if (hand.Side.Value == Chirality.Left)
                    _left ??= hand;
                else if (hand.Side.Value == Chirality.Right)
                    _right ??= hand;
            }
        }
        return side == Chirality.Left ? _left : side == Chirality.Right ? _right : null;
    }
}
