// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Touch;

// called on the touching user's client only. targets react by writing synced state, through the normal gate -xlinka
public interface ITouchTarget
{
    bool AcceptsFingertip { get; }

    bool AcceptsRemote { get; }

    // contact outside the user's view cone still counts. off by default, reaching blindly behind you shouldn't fire a
    // control you can't see
    bool AcceptsOutOfSight { get; }

    // final gate before a probe adopts this target. checked every frame, so a control can go dead mid-touch
    bool CanTouch(TouchProbe probe);

    // at most once per probe per frame, always closed with an End phase when the probe leaves, is destroyed or disabled
    void OnTouch(in TouchContact contact);
}
