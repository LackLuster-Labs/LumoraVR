// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Helio.UI;

// for a TextInput showing one line of a longer text, keys that run over its ends come here
// true when the key was taken and the field has nothing left to do
public interface ILineHolder
{
    bool Leave(TextInput field, LineExit exit);

    bool Paste(TextInput field, string text);
}
