// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// waits on a picture, QuickFaces steps it until Step says its done
internal interface IQuickWaiting
{
    bool Step(float delta);
}
