// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

public interface IInitializable
{
    // drive guards and similar restrictions are relaxed during init
    bool IsInInitPhase { get; }

    void EndInitPhase();
}
