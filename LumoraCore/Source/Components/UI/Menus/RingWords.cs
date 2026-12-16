// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public static class RingWords
{
    // reads like Tip: Tube, the value on its own never says what the button is for - xlinka
    public static string Is(LocaleText what, LocaleText now) => "ContextMenu.Is".AsLocale("{0}: {1}", what.Resolve(), now.Resolve()).Resolve();
}
