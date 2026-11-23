// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

public interface IInteractionTarget
{
    int InteractionTargetPriority { get; }

    InteractionDescription GetInteractionDescription(InteractionLaser laser);
}
