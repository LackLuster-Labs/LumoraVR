// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// for objects whose controls are local slots, a relayed press cant point at a synced button there
public interface IWornPressTaker
{
    // runs on the wearers machine. what is the objects own code for the control and comes from the presser, dont trust it
    void TakeWornPress(User presser, int what);
}
