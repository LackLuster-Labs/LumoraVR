// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Wasm;

namespace Lumora.Script;

// one Call Method node = the import that calls it, typed for its ports. one that waits takes its await number and the
// flow's word first and returns nothing, its answer comes later
public sealed record ScriptMethodEntry(string NodeId, string Import, WasmFuncType ImportType, FunctionSignature Signature, NodeOverload Overload,
    bool Waits);
