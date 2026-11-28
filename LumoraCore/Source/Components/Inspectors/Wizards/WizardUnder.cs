// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components;

// Carried down the traversal to avoid repeated ancestor searches.
[Flags]
public enum WizardUnder : byte { None = 0, Canvas = 1, Marked = 2, Person = 4, Held = 8 }
