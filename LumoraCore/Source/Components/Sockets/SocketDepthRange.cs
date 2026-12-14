// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Components.Sockets;

// 0..1 as the nearest plug tip goes from Start to End, distances from the entrance with + = still outside. what an
// avatar hangs its depth reactions off, a shape, a sound parameter, a clip - xlinka
[ComponentCategory("Interaction/Touch")]
public sealed class SocketDepthRange : Component
{
    public readonly SyncRef<Socket> Socket;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Start;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> End;
    // Start and End count in lengths of the plug thats in, not distance
    public readonly Sync<bool> InPlugLengths;
    public readonly Sync<bool> IncludeOwn;
    // seconds to ease toward a new amount, 0 = none
    public readonly Sync<float> Smoothing;

    [NonPersistent]
    public readonly Sync<float> Amount;
    [NonPersistent]
    public readonly Sync<bool> Reacting;

    private float _eased;

    public SocketDepthRange()
    {
        Socket = new SyncRef<Socket>(this);
        Start = new Sync<float>(this, 0f);
        End = new Sync<float>(this, -0.1f);
        InPlugLengths = new Sync<bool>(this, false);
        IncludeOwn = new Sync<bool>(this, true);
        Smoothing = new Sync<float>(this, 0f);
        Amount = new Sync<float>(this, 0f);
        Reacting = new Sync<bool>(this, false);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var socket = Socket.Target;
        float target = 0f;
        if (socket is { IsDestroyed: false })
        {
            float tip = socket.NearestTip(IncludeOwn.Value);
            if (tip < Sockets.Socket.Nothing)
            {
                float start = Start.Value, end = End.Value;
                if (InPlugLengths.Value)
                {
                    float plug = socket.PlugLength.Value;
                    start *= plug;
                    end *= plug;
                }
                float span = start - end;
                target = MathF.Abs(span) > 1e-6f ? System.Math.Clamp((start - tip) / span, 0f, 1f) : (tip <= end ? 1f : 0f);
            }
        }
        float ease = Smoothing.Value;
        _eased = ease > 1e-4f && delta > 0f ? _eased + (target - _eased) * (1f - MathF.Exp(-delta / ease)) : target;
        if (_eased < 1e-4f)
            _eased = 0f;
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        Amount.SetValueSilently(_eased);
        Reacting.SetValueSilently(_eased > 0f);
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        _eased = 0f;
        if (IsDestroyed || World == null)
            return;
        using var bypass = World.DataModelPermissions?.EnterSystemBypass();
        Amount.SetValueSilently(0f);
        Reacting.SetValueSilently(false);
    }
}
