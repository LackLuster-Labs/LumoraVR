// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// only for a Function whose body goes straight to one Return of flowless values
// no recursion, a value evaluates at once and has no If to stop it
[Node("Flow/Functions/Evaluate Function", Description = "A Function used as a value, with no flow: worked out wherever its outputs are read, a drive included. Pick the Function on the card. Drop a wire on this title to give the Function another input or output of that wire's type.")]
public sealed class EvaluateFunction : ScriptNode
{
}
