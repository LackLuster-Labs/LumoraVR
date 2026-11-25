// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public interface IUndoBatch
{
    string Description { get; }
    LocaleText LocalizedDescription => Description;
    bool Undo();
    bool Redo();
    void OnEvicted();
}
