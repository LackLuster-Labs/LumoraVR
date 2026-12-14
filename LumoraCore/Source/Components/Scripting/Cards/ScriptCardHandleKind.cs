// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

public enum ScriptCardHandleKind : byte
{
    Header,
    DataInput,
    DataOutput,
    FlowInput,
    FlowOutput,

    // Write Value's "var" or a Return's/call's "fn", drop on a Stored Value card to pick what it writes or on a
    // Function card to pick the Function
    Variable,

    // Material Output's material well, drop it on anything in the world to paint it with the graphs material
    Material
}
