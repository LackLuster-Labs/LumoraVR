// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Wasm;

// import native code calls directly. Call is a Func of ulongs, one per param lane, one result lane
// FuelCost matches the linked host functions so both back ends burn the same fuel. a throw from it traps like a host function throw
public sealed record WasmDirectImport(Delegate Call, int FuelCost);
