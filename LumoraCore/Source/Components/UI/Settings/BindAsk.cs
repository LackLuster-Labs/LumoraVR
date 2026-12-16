// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// what a keybind row shows while it waits for a key, Hint includes the keys held so far
internal readonly record struct BindAsk(bool Asking, string Title, string Hint, bool CanPick);

internal enum AskButton
{
    None,
    Cancel,
    Pick,
}
