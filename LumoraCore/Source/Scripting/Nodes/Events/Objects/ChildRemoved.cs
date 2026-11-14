// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Name is as of removal. a destroyed child reads null
public readonly record struct ChildRemoved(Slot? Child, string Name);
