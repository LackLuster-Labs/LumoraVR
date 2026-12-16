// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.UI.Boards;

// goes on buttons that act on the line being typed in, pressing one keeps the text focus
[ComponentCategory("Hidden")]
public sealed class KeepsTyping : Component, IKeepsTextFocus
{
}
