// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// panel button fires on the pressers machine. physical control fires on the authority, run as its author -xlinka
public interface IPressReceiver
{
    void OnPressed(in PressEvent press);

    // only ever acts on the pressers own machine, a picker or a browser. a physical control hands it the press there
    // since the authority only hears a guests press as someone else -xlinka
    bool RunsOnPresser => false;
}
