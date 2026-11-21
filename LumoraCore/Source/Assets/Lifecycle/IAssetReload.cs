// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

// three steps, every provider takes each one before any takes the next
// so a shared asset is let go by all of them before it drops
internal interface IAssetReload
{
    Uri? Held { get; }

    Uri? LetGo();

    // drops the released shared instance unless something else still holds it, true when it went
    bool Drop();

    void AskAgain();
}
