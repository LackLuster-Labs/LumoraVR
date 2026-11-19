// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core;

// defer startups, changes and actions until the final staged record so callbacks see a complete batch - xlinka
internal sealed class HeldReactions
{
    internal readonly List<IUpdatable> Startups = new();
    internal readonly List<IUpdatable> Changes = new();
    internal readonly List<Action> Actions = new();
    // slots the batch made, for a batch cut short where one whose parent never came would stand alone
    internal readonly List<Slot> Slots = new();

    // sync cycles it has stayed open. a hold waiting on a part that never comes mustnt keep a world quiet for good
    internal int Cycles;
}
