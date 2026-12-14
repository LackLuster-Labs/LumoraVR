// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// a full release offers each object to the nearest accepting Component receiver
public interface IDropReceiver
{
    // smaller distance wins, null declines -xlinka
    float? GetReceiveDistance(IGrabbable grabbable, Grabber grabber);

    // receiver does its own reparenting and state changes -xlinka
    void Receive(IGrabbable grabbable, Grabber grabber);
}
