// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Chat;

public static class ChatLocale
{
    public static readonly LocaleText Title = "Chat.Title".AsLocale("World Chat");
    public static readonly LocaleText OpenHint = "Chat.OpenHint".AsLocale("Talk to everyone in this world");
    public static readonly LocaleText Hint = "Chat.Hint".AsLocale("Enter sends, Shift+Enter adds a line, Esc closes");

    // sender label on lines the world posts, never a persons name
    public static readonly LocaleText World = "Chat.World".AsLocale("World");

    // pads have no Enter or Esc so click opens the Steam keyboard, its Enter sends, and back closes
    public static LocaleText HintPad(string keyboard, string close)
        => "Chat.HintPad".AsLocale("Say something. {0} for the keyboard, {1} closes", keyboard, close);
}
