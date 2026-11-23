// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Touch;

public enum TouchPhase
{
    // not engaged this frame or last
    None,

    // first engaged frame
    Begin,

    // engaged last frame and this one
    Stay,

    // engaged last frame, released after this event
    End,
}

public enum TouchProbeKind
{
    // physical hand tip, has to reach the surface
    Fingertip,

    // pointer beam in place of a fingertip, lets desktop users reach every control
    Remote,
}

// one frame of touch state for an ITouchTarget, both channels in one event
// Hover = probe aimed at the target, Contact = actually pressing
public readonly struct TouchContact
{
    public readonly TouchPhase Hover;

    public readonly TouchPhase Contact;

    // world space, on the target surface
    public readonly float3 Point;

    // world space
    public readonly float3 Normal;

    // world space tip position, can be past the surface
    public readonly float3 Tip;

    // world space
    public readonly float3 Direction;

    // metres past the surface along Direction, 0 while short of contact
    // depressible controls turn it into travel, plain switches ignore it
    public readonly float Penetration;

    // null on a contact the authority rebuilt from a relayed touch, the probe only exists on the toucher's machine
    // that's why Kind and Hand are carried as values
    public readonly TouchProbe? Probe;

    public readonly TouchProbeKind Kind;

    // for haptics and per-hand filtering
    public readonly Input.Chirality Hand;

    // null only if the probe outlived its owner
    public readonly User? User;

    public TouchContact(
        TouchPhase hover,
        TouchPhase contact,
        in float3 point,
        in float3 normal,
        in float3 tip,
        in float3 direction,
        float penetration,
        TouchProbe probe,
        User? user)
    {
        Hover = hover;
        Contact = contact;
        Point = point;
        Normal = normal;
        Tip = tip;
        Direction = direction;
        Penetration = penetration;
        Probe = probe;
        Kind = probe?.Kind ?? TouchProbeKind.Fingertip;
        Hand = probe?.Hand.Value ?? Input.Chirality.None;
        User = user;
    }

    // authority rebuild of a relayed touch. surface normal and push direction arent relayed since no control reads those -xlinka
    public TouchContact(
        TouchPhase hover,
        TouchPhase contact,
        in float3 point,
        in float3 tip,
        float penetration,
        TouchProbeKind kind,
        Input.Chirality hand,
        User? user)
    {
        Hover = hover;
        Contact = contact;
        Point = point;
        Normal = float3.Zero;
        Tip = tip;
        Direction = float3.Zero;
        Penetration = penetration;
        Probe = null;
        Kind = kind;
        Hand = hand;
        User = user;
    }

    public bool IsContacting => Contact == TouchPhase.Begin || Contact == TouchPhase.Stay;

    public bool IsHovering => Hover == TouchPhase.Begin || Hover == TouchPhase.Stay;

    public override string ToString()
        => $"{Kind} hover:{Hover} contact:{Contact} pen:{Penetration:0.###}m at {Point}";
}
