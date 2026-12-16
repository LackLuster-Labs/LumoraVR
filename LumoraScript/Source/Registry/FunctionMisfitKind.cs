// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// missing = the Function has a port the call is without, extra = the call has one the Function knows nothing of
public enum FunctionMisfitKind
{
    InputMissing,
    InputExtra,
    InputType,
    OutputMissing,
    OutputExtra,
    OutputType,
}
