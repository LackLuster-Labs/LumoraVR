// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a field that wants the keyboard somewhere of its own, handed to VrKeyboard.PlaceFor. every other field keeps the
// keyboard's own rule - xlinka
public interface IKeyboardPlacement
{
    // centre and turn for the panel, size = the panel in metres as it stands, reachable = where it is now is still in
    // reach. false leaves the panel to the keyboard's own rule
    bool TryPlaceKeyboard(TextInput field, Slot head, float2 size, bool reachable, out float3 centre, out floatQ rotation);

    // a hand moved the panel while this field had it
    void KeyboardMoved(TextInput field);
}
