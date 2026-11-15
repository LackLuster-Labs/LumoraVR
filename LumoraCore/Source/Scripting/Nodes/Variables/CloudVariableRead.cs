// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// preserve the requested path and owner so the result identifies the variable that was read - xlinka
public readonly record struct CloudVariableRead(string ReadPath, string ReadOwner, string Error);
