// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// export takes input lanes then continuation stack start, 0 from outside the module, and returns output lanes
// async export takes the calls word last and returns nothing, results reach that calls ticket on return
public sealed record ScriptFunctionEntry(string NodeId, string Name, string Export, FunctionSignature Signature, bool Pure, bool Async = false);
