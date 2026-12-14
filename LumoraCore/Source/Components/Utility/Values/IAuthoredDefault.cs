// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

// per-user value whose Default came with it from a package, the first field it drives mustnt replace it
internal interface IAuthoredDefault
{
    void KeepDefault();
}
