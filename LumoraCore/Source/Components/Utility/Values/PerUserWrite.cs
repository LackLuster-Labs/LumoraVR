// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

public enum PerUserWrite
{
    // nothing that lasts, the next update puts the viewers value back. saves from before Writes existed load as this
    Dropped,
    // the writers own entry when they have one, else Default, so a write always lands. what a fresh one does
    SetsDefault,
    // becomes the writers own entry
    SetsOwn,
}
