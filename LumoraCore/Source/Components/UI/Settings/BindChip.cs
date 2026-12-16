// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Components.UI;

// one keycap on a keybind row. a key pair shares one and so does a chord that takes either ctrl
internal sealed record BindChip(string Words, IReadOnlyList<InputBinding> Bindings);
