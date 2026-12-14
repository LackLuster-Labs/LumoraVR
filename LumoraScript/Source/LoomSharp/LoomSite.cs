// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// one place in the text that makes one node. Function is the func a return or a call sits under, Statement is set
// for a call standing as a flow step rather than a value
public readonly record struct LoomSite(LoomSyntax Syntax, LoomFunctionItem? Function, bool Statement);
