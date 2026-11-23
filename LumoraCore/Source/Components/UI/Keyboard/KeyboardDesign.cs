// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.UI;

[ComponentCategory("UI")]
public sealed class KeyboardDesign : Component
{
    // shows the focused field's contents, without it the keyboard types blind
    public readonly SyncRef<Text> Preview;

    public KeyboardDesign()
    {
        Preview = new SyncRef<Text>(this);
    }
}
