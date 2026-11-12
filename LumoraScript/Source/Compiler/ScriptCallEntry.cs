// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Wasm;

namespace Lumora.Script;

// Call Script Function node. Import starts the call and takes the await number, the flows word, then input lanes with
// target first
// Function and Signature name the called Function and its ports
public sealed record ScriptCallEntry(string NodeId, string Import, WasmFuncType ImportType, string Function, FunctionSignature Signature,
    NodeOverload Overload);
