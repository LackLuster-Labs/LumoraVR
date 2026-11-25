// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

public enum BoolCombineMode
{
    // true when every input is true. an empty list is true
    All,
    // true when at least one input is true. an empty list is false
    Any,
}
