// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Warden;
using Lumora.Script;

namespace Lumora.Core.Components;

// host is the authority, its accepted write stands and the losing grabber drops on its next check
// the authoritys in-batch claim check reads this member, same for props and bone chains
public interface IGrabHolderSurface
{
    RefID GrabHolderRefId { get; }
}
