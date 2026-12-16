// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// the first port that keeps a call and a Function apart. Wanted is the type the reading side takes, Given the one that
// would arrive there, either empty when that side has no such port
public sealed record FunctionMisfit(FunctionMisfitKind Kind, string Port, string Wanted, string Given);
