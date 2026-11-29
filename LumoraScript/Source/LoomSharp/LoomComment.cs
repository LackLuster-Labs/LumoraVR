// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// one // comment as the lexer met it. Next is the index of the first token after it, OwnLine when nothing but space
// sits before it on its line. Text is what follows the slashes, trailing space gone
internal readonly record struct LoomComment(int Offset, int Line, int Next, bool OwnLine, string Text);
